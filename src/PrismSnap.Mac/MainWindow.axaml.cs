using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using SkiaSharp;

namespace PrismSnap.Mac;

public partial class MainWindow : Window
{
    private readonly AnnotationEngine _engine = new();
    private ToolKind _activeTool = ToolKind.Rect;
    private SKColor _activeColor = new(239, 68, 68);
    private AnnotationItem? _draft;
    private bool _drawing;
    private RecordingHandle? _recording;

    public MainWindow()
    {
        InitializeComponent();
        _engine.CreateBlankCanvas();
        RefreshCanvas();
        ApplyLocalization();
        Closed += async (_, _) =>
        {
            if (_recording is not null)
            {
                await _recording.StopAsync();
                _recording.Dispose();
                _recording = null;
            }
            _engine.Dispose();
        };
    }

    private void ApplyLocalization()
    {
        Title = Lang.T("棱镜截图 PrismSnap for macOS", "PrismSnap for macOS");
        BtnRegion.Content = Lang.T("区域截图", "Region");
        BtnWindow.Content = Lang.T("窗口截图", "Window");
        BtnFull.Content = Lang.T("全屏截图", "Full Screen");
        BtnDelay.Content = Lang.T("延时 3s", "Delay 3s");
        BtnOpen.Content = Lang.T("打开图片", "Open");
        BtnPin.Content = Lang.T("置顶贴图", "Pin");
        BtnRecordMp4.Content = _recording is not null ? Lang.T("停止录屏", "Stop Rec") : Lang.T("录屏 MP4", "Rec MP4");
        BtnRecordGif.Content = _recording is not null ? Lang.T("停止录屏", "Stop Rec") : Lang.T("录屏 GIF", "Rec GIF");
        BtnTheme.Content = Lang.T("深/浅主题", "Theme");
        ToolRect.Content = Lang.T("矩形", "Rect");
        ToolArrow.Content = Lang.T("箭头", "Arrow");
        ToolBrush.Content = Lang.T("画笔", "Brush");
        ToolMosaic.Content = Lang.T("马赛克", "Mosaic");
        ToolBlur.Content = Lang.T("模糊", "Blur");
        ToolText.Content = Lang.T("文字", "Text");
        BtnUndo.Content = Lang.T("撤销", "Undo");
        BtnRedo.Content = Lang.T("重做", "Redo");
        BtnClear.Content = Lang.T("清空标注", "Clear");
        BtnCopy.Content = Lang.T("复制图像", "Copy");
        BtnSavePng.Content = Lang.T("导出 PNG", "Save PNG");
        BtnSaveJpg.Content = Lang.T("导出 JPG", "Save JPG");
        UpdateMeta();
    }

    private void SetStatus(string zh, string en) => StatusLabel.Text = Lang.T(zh, en);

    private void UpdateMeta()
    {
        MetaLabel.Text = $"{_engine.Width} × {_engine.Height} px  |  " +
                         Lang.T($"标注: {_engine.AnnotationCount}", $"Marks: {_engine.AnnotationCount}");
        BtnUndo.IsEnabled = _engine.CanUndo;
        BtnRedo.IsEnabled = _engine.CanRedo;
    }

    private void RefreshCanvas(AnnotationItem? preview = null)
    {
        using var composite = _engine.RenderComposite(preview);
        if (composite is null) return;
        using var img = SKImage.FromBitmap(composite);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        using var ms = new MemoryStream(data.ToArray());
        var old = CanvasImage.Source as IDisposable;
        CanvasImage.Source = new Bitmap(ms);
        old?.Dispose();
        UpdateMeta();
    }

    private async Task DoCaptureAsync(CaptureMode mode)
    {
        try
        {
            SetStatus("正在调用 macOS screencapture 截屏...", "Invoking macOS screencapture...");
            WindowState = WindowState.Minimized;
            await Task.Delay(250);
            var file = await MacServices.CaptureScreenAsync(mode, 3);
            WindowState = WindowState.Normal;
            Activate();
            if (file is null)
            {
                SetStatus("已取消截屏", "Capture cancelled");
                return;
            }
            _engine.LoadFromFile(file);
            RefreshCanvas();
            SetStatus($"截屏完成: {Path.GetFileName(file)}", $"Captured: {Path.GetFileName(file)}");
        }
        catch (Exception ex)
        {
            WindowState = WindowState.Normal;
            SetStatus($"截屏失败: {ex.Message}", $"Capture failed: {ex.Message}");
        }
    }

    private async void OnCaptureRegion(object? sender, RoutedEventArgs e) => await DoCaptureAsync(CaptureMode.Region);
    private async void OnCaptureWindow(object? sender, RoutedEventArgs e) => await DoCaptureAsync(CaptureMode.Window);
    private async void OnCaptureFull(object? sender, RoutedEventArgs e) => await DoCaptureAsync(CaptureMode.FullScreen);
    private async void OnCaptureDelay(object? sender, RoutedEventArgs e) => await DoCaptureAsync(CaptureMode.DelayedFullScreen);

    private async void OnOpenImage(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Lang.T("打开图片", "Open Image"),
            AllowMultiple = false,
            FileTypeFilter = new[] { FilePickerFileTypes.ImageAll }
        });
        if (files.Count == 0) return;
        var path = files[0].TryGetLocalPath();
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            _engine.LoadFromFile(path);
            RefreshCanvas();
            SetStatus($"已打开: {Path.GetFileName(path)}", $"Opened: {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            SetStatus($"打开失败: {ex.Message}", $"Open failed: {ex.Message}");
        }
    }

    private void OnPinImage(object? sender, RoutedEventArgs e)
    {
        if (!_engine.HasImage) return;
        var png = _engine.Encode(SKEncodedImageFormat.Png, 95);
        var pin = new PinWindow(png, _engine.Width, _engine.Height);
        pin.Show();
        SetStatus("已创建置顶贴图窗口", "Pinned image to floating window");
    }

    private async Task ToggleRecordAsync(bool asGif)
    {
        if (_recording is not null)
        {
            var output = _recording.OutputPath;
            await _recording.StopAsync();
            _recording.Dispose();
            _recording = null;
            ApplyLocalization();
            SetStatus($"录屏已保存: {output}", $"Recording saved: {output}");
            return;
        }

        var ext = asGif ? "gif" : "mp4";
        var dir = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (string.IsNullOrWhiteSpace(dir)) dir = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        var outPath = Path.Combine(dir, $"PrismSnap_{DateTime.Now:yyyyMMdd_HHmmss}.{ext}");
        try
        {
            _recording = MacServices.StartScreenRecording(outPath, asGif);
            ApplyLocalization();
            SetStatus($"正在录屏 -> {outPath}（再次点击停止）", $"Recording -> {outPath} (click again to stop)");
        }
        catch (Exception ex)
        {
            SetStatus($"录屏启动失败: {ex.Message}", $"Recording failed: {ex.Message}");
        }
    }

    private async void OnToggleRecordMp4(object? sender, RoutedEventArgs e) => await ToggleRecordAsync(false);
    private async void OnToggleRecordGif(object? sender, RoutedEventArgs e) => await ToggleRecordAsync(true);

    private void OnToggleTheme(object? sender, RoutedEventArgs e)
    {
        if (Application.Current is null) return;
        Application.Current.RequestedThemeVariant =
            Application.Current.ActualThemeVariant == ThemeVariant.Dark ? ThemeVariant.Light : ThemeVariant.Dark;
    }

    private void OnToggleLang(object? sender, RoutedEventArgs e)
    {
        Lang.IsChinese = !Lang.IsChinese;
        ApplyLocalization();
    }

    private void OnToolChanged(object? sender, RoutedEventArgs e)
    {
        if (ToolRect.IsChecked == true) _activeTool = ToolKind.Rect;
        else if (ToolArrow.IsChecked == true) _activeTool = ToolKind.Arrow;
        else if (ToolBrush.IsChecked == true) _activeTool = ToolKind.Brush;
        else if (ToolMosaic.IsChecked == true) _activeTool = ToolKind.Mosaic;
        else if (ToolBlur.IsChecked == true) _activeTool = ToolKind.Blur;
        else if (ToolText.IsChecked == true) _activeTool = ToolKind.Text;
    }

    private void OnColorChanged(object? sender, SelectionChangedEventArgs e)
    {
        _activeColor = ColorBox.SelectedIndex switch
        {
            0 => new SKColor(239, 68, 68),
            1 => new SKColor(59, 130, 246),
            2 => new SKColor(34, 197, 94),
            3 => new SKColor(250, 204, 21),
            4 => SKColors.White,
            _ => SKColors.Black
        };
    }

    private float CurrentStroke => (float)(StrokeBox.Value ?? 4m);

    private void OnCanvasPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_engine.HasImage) return;
        var pos = e.GetPosition(CanvasImage);
        var pt = new SKPoint((float)pos.X, (float)pos.Y);

        if (_activeTool == ToolKind.Text)
        {
            var text = string.IsNullOrWhiteSpace(AnnotationTextBox.Text)
                ? Lang.T("PrismSnap 标注", "PrismSnap Note")
                : AnnotationTextBox.Text;
            _engine.AddItem(new AnnotationItem
            {
                Kind = ToolKind.Text,
                Start = pt,
                End = pt,
                Color = _activeColor,
                StrokeWidth = CurrentStroke,
                Text = text
            });
            RefreshCanvas();
            return;
        }

        _drawing = true;
        _draft = new AnnotationItem
        {
            Kind = _activeTool,
            Start = pt,
            End = pt,
            Color = _activeColor,
            StrokeWidth = CurrentStroke
        };
        if (_activeTool == ToolKind.Brush) _draft.Points.Add(pt);
    }

    private void OnCanvasMoved(object? sender, PointerEventArgs e)
    {
        if (!_drawing || _draft is null) return;
        var pos = e.GetPosition(CanvasImage);
        var pt = new SKPoint((float)pos.X, (float)pos.Y);
        _draft.End = pt;
        if (_draft.Kind == ToolKind.Brush) _draft.Points.Add(pt);
        RefreshCanvas(_draft);
    }

    private void OnCanvasReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_drawing || _draft is null) return;
        var pos = e.GetPosition(CanvasImage);
        _draft.End = new SKPoint((float)pos.X, (float)pos.Y);
        _engine.AddItem(_draft);
        _draft = null;
        _drawing = false;
        RefreshCanvas();
    }

    private void OnUndo(object? sender, RoutedEventArgs e) { if (_engine.Undo()) RefreshCanvas(); }
    private void OnRedo(object? sender, RoutedEventArgs e) { if (_engine.Redo()) RefreshCanvas(); }
    private void OnClear(object? sender, RoutedEventArgs e) { _engine.ClearAnnotations(); RefreshCanvas(); }

    private async void OnCopyClipboard(object? sender, RoutedEventArgs e)
    {
        if (!_engine.HasImage) return;
        var bytes = _engine.Encode(SKEncodedImageFormat.Png, 95);
        var ok = await MacServices.CopyPngToClipboardAsync(bytes);
        if (ok)
        {
            SetStatus("已复制图像到 macOS 剪贴板", "Image copied to macOS clipboard");
        }
        else
        {
            SetStatus("非 macOS 环境或复制失败，请使用导出 PNG", "Clipboard image copy requires macOS; use Save PNG");
        }
    }

    private async Task SaveAsAsync(SKEncodedImageFormat fmt, string ext)
    {
        if (!_engine.HasImage) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Lang.T($"导出 {ext.ToUpperInvariant()}", $"Save {ext.ToUpperInvariant()}"),
            SuggestedFileName = $"PrismSnap_{DateTime.Now:yyyyMMdd_HHmmss}.{ext}",
            DefaultExtension = ext
        });
        if (file is null) return;
        await using var stream = await file.OpenWriteAsync();
        var bytes = _engine.Encode(fmt, fmt == SKEncodedImageFormat.Jpeg ? 92 : 95);
        await stream.WriteAsync(bytes);
        SetStatus($"已导出: {file.Name}", $"Saved: {file.Name}");
    }

    private async void OnSavePng(object? sender, RoutedEventArgs e) => await SaveAsAsync(SKEncodedImageFormat.Png, "png");
    private async void OnSaveJpg(object? sender, RoutedEventArgs e) => await SaveAsAsync(SKEncodedImageFormat.Jpeg, "jpg");
}
