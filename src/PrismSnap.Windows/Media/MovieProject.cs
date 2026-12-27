using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using static PrismSnap.MovieTools;
using Path = System.IO.Path;

namespace PrismSnap;

// Explicit value types keep an editable drawing without deserializing arbitrary XAML.
internal record MovieMark(string Kind, double Start, double End, double X, double Y, double W, double H,
    uint Ink, double Size, string Text, double[] Points,MovieOverlay? Drawing=null)
{
    static uint Packed(Brush b)
    {
        Color c = ((SolidColorBrush)b).Color;
        return ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
    }
    static double Coordinate(double p) => double.IsNaN(p) ? 0 : p;
    internal static MovieMark From(FrameworkElement obj, double start, double end)
    {
        double x = Coordinate(Canvas.GetLeft(obj)), y = Coordinate(Canvas.GetTop(obj));
        return obj switch
        {
            Image {Tag:MovieOverlay drawing} =>new MovieMark("drawing",start,end,x,y,obj.Width,obj.Height,0,1,"",Array.Empty<double>(),drawing),
            TextBlock text => new MovieMark("text", start, end, x, y, 0, 0, Packed(text.Foreground), text.FontSize, text.Text, new[] { text.Padding.Left }),
            Rectangle box => new MovieMark(box.Fill == null ? "rect" : "high", start, end, x, y, Coordinate(box.Width), Coordinate(box.Height),
                Packed(box.Fill ?? box.Stroke), box.StrokeThickness, "", Array.Empty<double>()),
            Polyline path => new MovieMark("line", start, end, x, y, 0, 0, Packed(path.Stroke), path.StrokeThickness, "", path.Points.SelectMany(p => new[] { p.X, p.Y }).ToArray()),
            _ => throw new InvalidDataException("工程包含未支持的图形。")
        };
    }
    internal FrameworkElement Element()
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)(Ink >> 24), (byte)(Ink >> 16), (byte)(Ink >> 8), (byte)Ink));
        if (Points.Length > 500000 || Points.Any(p => Math.Abs(p) > 1000000) || W < 0 || H < 0 || W > 1000000 || H > 1000000 ||
           Math.Abs(X) > 1000000 || Math.Abs(Y) > 1000000 || Size < 0 || Size > 8192 || Text.Length > 20000)
            throw new InvalidDataException("工程标注尺寸或长度超出范围。");
        FrameworkElement elt = Kind switch
        {
            "drawing" when Drawing!=null=>Drawing.Display(W,H),
            "text" => new TextBlock
            {
                Text = Text,
                Foreground = brush,
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = Size,
                Padding = new Thickness(Math.Clamp(Points.FirstOrDefault(), 0, 500)),
                Background = new SolidColorBrush(Color.FromArgb(155, 5, 18, 30)),
                FontWeight = FontWeights.Bold
            },
            "rect" => new Rectangle { Stroke = brush, StrokeThickness = Size, Width = W, Height = H },
            "high" => new Rectangle { Fill = brush, Opacity = .4, Width = W, Height = H },
            "line" => new Polyline
            {
                Stroke = brush,
                StrokeThickness = Size,
                StrokeLineJoin = PenLineJoin.Round,
                Points = new PointCollection(Enumerable.Range(0, Points.Length / 2).Select(i => new Point(Points[2 * i], Points[2 * i + 1])))
            },
            _ => throw new InvalidDataException("未知的工程标注类型。")
        };
        Canvas.SetLeft(elt, X); Canvas.SetTop(elt, Y);
        return elt;
    }
}

internal record MovieProject(int Version, string Source, int Width, int Height, double Duration, double Start, double End,
    int Format, int Resolution, int Quality, bool Mute, double Zoom, double X, double Y, List<MovieMark> Marks,
    List<CutSpan> Cuts, List<ZoomSpan> Zooms, bool TitleEnabled, string Title, string Subtitle, double At, double Length,MovieExtras? Extra=null,
    int CanvasWidth=0,int CanvasHeight=0)
{
    internal static MovieProject Read(string file)
    {
        if (new FileInfo(file).Length > 32 * 1024 * 1024) throw new InvalidDataException("工程大于 32 MB。");
        var value = JsonSerializer.Deserialize<MovieProject>(File.ReadAllBytes(file));
        if (value == null || value.Version is not (1 or 2 or 3) ||
            (value.Version==3?(value.Width<1||value.Height<1||value.CanvasWidth<2||value.CanvasHeight<2||value.CanvasWidth>value.Width||value.CanvasHeight>value.Height||
                value.CanvasWidth%2!=0||value.CanvasHeight%2!=0):value.CanvasWidth!=0||value.CanvasHeight!=0) || value.Format is < 0 or > 4 || value.Resolution is < 0 or > 7 ||
            value.Quality is < 0 or > 4 || value.Extra?.Pages?.Count>64 || value.Marks.Count > 2000 || value.Zooms.Count > MaxZooms || value.Cuts.Count > 512 ||
            value.Zoom is < 1 or > 20 || value.X is < 0 or > 1 || value.Y is < 0 or > 1 ||
            string.IsNullOrEmpty(value.Source) || Path.GetFileName(value.Source) != value.Source)
            throw new InvalidDataException("无效的剪辑工程，或版本不受支持。");
        return value;
    }
    internal void Write(string file)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(this);
        if (bytes.Length > 32 * 1024 * 1024) throw new InvalidDataException("工程大于 32 MB，请减少标注。");
        var tmp = TemporaryOutput(file);
        try { File.WriteAllBytes(tmp, bytes); File.Move(tmp, file, true); }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}

public partial class TimelineWindow
{
    readonly List<CutSpan> cuts = new();
    readonly List<ZoomSpan> zooms = new();
    void RefreshMarks()
    {
        Objects.Items.Clear();
        for (int i = 0; i < layers.Count; i++)
        {
            var m = layers[i];
            string label = m.Item switch { Image=>"绘图层",TextBlock => "文字", Rectangle b => b.Fill != null ? "荧光笔" : "矩形", _ => "线条" };
            Objects.Items.Add($"{i + 1}   {label}    {m.Start:0.##} – {m.End:0.##} s");
        }
        UpdateTracks();
    }
    void SelectMark(object sender, SelectionChangedEventArgs e)
    {
        int i = Objects.SelectedIndex;
        EditLabel.Visibility = Visibility.Collapsed;
        if (i < 0 || i >= layers.Count) return;
        Pause();
        var m = layers[i]; MarkStart.Text = N(m.Start); MarkEnd.Text = N(m.End);
        if (moving == null) Position.Value = m.Start;
        if (m.Item is TextBlock t) { EditLabel.Visibility = Visibility.Visible; EditLabel.Text = t.Text; }
        EditDrawing.IsEnabled=m.Item is Image;
        var packed = MovieMark.From(m.Item, m.Start, m.End).Ink;
        ColorBox.SelectedIndex = packed switch { 0xFFFFD700 => 1, 0xFF19E6AE => 2, 0xFFFFFFFF => 3, _ => 0 };
    }
    void DeleteMark(object sender, RoutedEventArgs e)
    {
        int i = Objects.SelectedIndex;
        if (i < 0 || i >= layers.Count) return;
        Ink.Children.Remove(layers[i].Item); layers.RemoveAt(i); RefreshMarks();
    }
    void ApplyMark(object sender, RoutedEventArgs e)
    {
        int i = Objects.SelectedIndex;
        if (i < 0 || i >= layers.Count) return;
        try
        {
            double a = Seconds(MarkStart), b = Seconds(MarkEnd);
            if (a >= b || b > media.Duration + .001) throw new ArgumentException("请检查标注的显示区间。");
            var obj = layers[i].Item;
            if (obj is TextBlock t) { t.Text = EditLabel.Text; t.Foreground = CurrentBrush(); }
            else if (obj is Rectangle r && r.Fill != null) r.Fill = CurrentBrush();
            else if (obj is Shape s) s.Stroke = CurrentBrush();
            layers[i] = (obj, a, b); RefreshMarks(); Objects.SelectedIndex = i; UpdateTime();
        }
        catch (Exception ex) { Info.Text = ex.Message; }
    }
    void RedrawTracks(object sender, SizeChangedEventArgs e) => UpdateTracks();
    void AddSpan(object sender, RoutedEventArgs e)
    {
        try
        {
            double a = Seconds(First), b = Seconds(Second);
            if (a >= b || b > media.Duration + .001) throw new ArgumentException("请先设定有效的区间起点与终点。");
            if ((string)((Button)sender).Tag == "cut")
            {
                if (a < Seconds(In) || b > Seconds(Out)) throw new ArgumentException("删除段须在剪辑范围内。");
                if (cuts.Any(c => a < c.End && b > c.Start)) throw new ArgumentException("删除段请勿重叠。");
                if (cuts.Count >= 512) throw new ArgumentException("已达到 512 段删除区间。");
                cuts.Add(new CutSpan(a, b));
            }
            else
            {
                if (media.Width == 0 || Zoom.Value <= 1) throw new ArgumentException("选择视频，将放大倍数调至 1 倍以上再添加。");
                if (zooms.Any(c => a < c.End && b > c.Start)) throw new ArgumentException("缩放段请勿重叠。");
                if (zooms.Count >= MaxZooms) throw new ArgumentException(ZoomLimit);
                zooms.Add(new ZoomSpan(a, b, Zoom.Value, cx, cy,EaseBox.SelectedIndex*.5));
            }
            RefreshSpans();
            Info.Text = "已添加区间，导出时应用。选择列表项可跳转到对应时间。";
        }
        catch (Exception ex) { Info.Text = ex.Message; }
    }
    void RefreshSpans()
    {
        UpdateTracks();
        Edits.Items.Clear();
        foreach (var c in cuts.OrderBy(c => c.Start))
            Edits.Items.Add(new ListBoxItem { Content = $"删除   {N(c.Start)} – {N(c.End)} s", Tag = c });
        foreach (var z in zooms.OrderBy(z => z.Start))
            Edits.Items.Add(new ListBoxItem { Content = $"放大   {N(z.Start)} – {N(z.End)} s  ·  {z.Factor:0.0}×  /  {z.Ease:0.#}s", Tag = z });
    }
    void SeekSpan(object sender, SelectionChangedEventArgs e)
    {
        if (Edits.SelectedItem is not ListBoxItem item) return;
        Pause();
        if (item.Tag is CutSpan cut) { First.Text = N(cut.Start); Second.Text = N(cut.End); Position.Value = cut.Start; }
        else if (item.Tag is ZoomSpan z)
        {
            First.Text = N(z.Start); Second.Text = N(z.End); Position.Value = z.Start;
            EaseBox.SelectedIndex=Math.Clamp((int)Math.Round(2*z.Ease),0,3);Zoom.Value = z.Factor; cx = z.X; cy = z.Y; UpdateFrame();
        }
    }
    void RemoveSpan(object sender, RoutedEventArgs e)
    {
        if (Edits.SelectedItem is not ListBoxItem item) return;
        if (item.Tag is CutSpan cut) cuts.Remove(cut);
        if (item.Tag is ZoomSpan z) { zooms.Remove(z); if (zooms.Count == 0) Zoom.Value = 1; }
        RefreshSpans();
    }

    string? lastSaved;
    string SnapshotText() => JsonSerializer.Serialize(Collect());
    internal void RememberState() => lastSaved = SnapshotText();
    internal bool HasChanges
    {
        get
        {
            if (file.Length == 0 || lastSaved == null) return false;
            try { return lastSaved != SnapshotText(); } catch { return true; }
        }
    }
    bool AllowDiscard()
    {
        if(rendering!=null&&ConfirmLeaving(true)!=MessageBoxResult.OK)return false;
        return DiscardEdits();
    }
    bool DiscardEdits()
    {
        if (!HasChanges) return true;
        Pause();
        var result=ConfirmLeaving(false);
        if (result == MessageBoxResult.No) return true;
        if(result!=MessageBoxResult.Yes)return false;
        SaveProject(this, new RoutedEventArgs()); return !HasChanges;
    }
    void SaveProject(object sender, RoutedEventArgs e)
    {
        if (file == "" || loading) { Info.Text = "请先打开媒体文件。"; return; }
        var picker = new SaveFileDialog
        {
            Title = "保存剪辑工程，与源文件放在同一目录可自动关联",
            Filter = "棱镜剪辑工程|*.psvideo",
            InitialDirectory = Path.GetDirectoryName(file),
            FileName = Path.GetFileNameWithoutExtension(file) + ".psvideo",
            DefaultExt = ".psvideo"
        };
        string? target=ProjectPicker!=null?ProjectPicker(picker):picker.ShowDialog(this)==true?picker.FileName:null;
        if(string.IsNullOrWhiteSpace(target))return;
        try
        {
            target=Path.GetFullPath(target);
            if (Path.GetFullPath(file).Equals(target,StringComparison.OrdinalIgnoreCase))throw new IOException("请勿覆盖源文件。");
            if(!Path.GetExtension(target).Equals(".psvideo",StringComparison.OrdinalIgnoreCase))throw new IOException("工程文件请使用 .psvideo 扩展名。");
            Collect().Write(target);RememberState();
            Info.Text = "已保存工程，保留原始媒体文件可继续编辑    " + target;
        }
        catch (Exception ex) { Info.Text = ex.Message; }
    }
    internal MovieProject Collect()
    {
        var extras=ExtraSettings();
        return new MovieProject(media.Reduced?3:extras==null&&WidthBox.SelectedIndex<=5&&!layers.Any(l=>l.Item is Image)&&Zoom.Value<=4&&Quality.SelectedIndex<=2&&zooms.All(z=>z.Factor<=4&&z.Ease==0)?1:2, Path.GetFileName(file), media.OriginalWidth, media.OriginalHeight, media.Duration, Seconds(In), Seconds(Out), Format.SelectedIndex,
            WidthBox.SelectedIndex, Quality.SelectedIndex, Mute.IsChecked == true, Zoom.Value, cx, cy,
            layers.Select(l => MovieMark.From(l.Item, l.Start, l.End)).ToList(), cuts.ToList(), zooms.ToList(),
            UseCard.IsChecked == true, Heading.Text, Subheading.Text, Seconds(CardAt), Seconds(CardLength),extras,
            media.Reduced?media.Width:0,media.Reduced?media.Height:0);
    }
    string? FindOriginal(string path, MovieProject project)
    {
        string source = Path.Combine(Path.GetDirectoryName(path)!, project.Source);
        if (File.Exists(source) && Path.GetExtension(source).ToLowerInvariant() is ".mp4" or ".wmv" or ".mkv" or ".mov" or ".avi" or ".webm"
            or ".gif" or ".mp3" or ".m4a" or ".wav" or ".flac") return source;
        var picker = new OpenFileDialog { Title = "请选择工程的原始文件    " + project.Source, CheckFileExists = true };
        return picker.ShowDialog(this) == true ? picker.FileName : null;
    }
    internal void Restore(MovieProject project)
    {
        In.Text = N(project.Start); Out.Text = N(project.End);
        Format.SelectedIndex = project.Format; WidthBox.SelectedIndex = project.Resolution; Quality.SelectedIndex = project.Quality;
        Mute.IsChecked = project.Mute; cx = project.X; cy = project.Y; Zoom.Value = project.Zoom;
        cuts.Clear(); zooms.Clear(); layers.Clear(); Ink.Children.Clear();
        cuts.AddRange(project.Cuts); zooms.AddRange(project.Zooms); RefreshSpans();
        DeletePart.IsExpanded = Edits.Items.Count > 0;
        foreach (var mark in project.Marks)
        {
            var element = mark.Element();
            Ink.Children.Add(element); layers.Add((element, mark.Start, mark.End));
        }
        UseCard.IsChecked = project.TitleEnabled; Heading.Text = project.Title; Subheading.Text = project.Subtitle;
        CardAt.Text = N(project.At); CardLength.Text = N(project.Length);
        ApplyExtras(project.Extra);
        UpdateTime(); UpdateFrame(); RefreshMarks();
    }
    internal static BitmapSource CardBitmap(int w,int h,string heading,string subtitle)=>DesignCard(w,h,new(heading,subtitle,0,1,new()));
    void ShowCard(object sender, RoutedEventArgs e)
    {
        try
        {
            var image = DesignCard(media.Width,media.Height,Draft());
            new Window
            {
                Owner = this,
                Title = "预览标题页",
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = 680,
                Height = 450,
                Background = Brushes.Black,
                Content = new Image { Source = image, Stretch = Stretch.Uniform }
            }.ShowDialog();
        }
        catch (Exception ex) { Info.Text = ex.Message; }
    }
    TitlePage? CreateTitle(string dir)
    {
        if (UseCard.IsChecked != true || Format.SelectedIndex >= 3) return null;
        return ExportCard(dir,0,media.Width,media.Height,Draft());
    }
}
