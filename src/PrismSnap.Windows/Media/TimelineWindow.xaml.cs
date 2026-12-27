using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.IO.Path;
using static PrismSnap.MovieTools;

namespace PrismSnap;

public partial class TimelineWindow : Window
{
    readonly string folder;
    string file = "";
    MediaInfo media = new(0, 0, 0, false);
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly DispatcherTimer seek = new() { Interval = TimeSpan.FromMilliseconds(160) };
    readonly List<(FrameworkElement Item, double Start, double End)> layers = new();
    bool playing, quiet, fallback, loading;
    CancellationTokenSource? rendering, preview;
    Point from;
    double cx = .5, cy = .5;
    FrameworkElement? shape;

    internal TimelineWindow(string outputFolder, string? open = null)
    {
        InitializeComponent();
        UserContent.Keep(Ink);UserContent.Keep(TitlesList);
        folder = outputFolder;
        TitlesList.MouseDoubleClick+=EditTitle;
        DimensionsPreset.SelectionChanged+=(_,_)=>{
            SizeRow.Visibility=DimensionsPreset.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;
            WidthBox.IsEnabled=DimensionsPreset.SelectedIndex==0&&Format.SelectedIndex<3;
        };
        PreviewKeyDown+=MovieKeys;
        InstallTracks();InstallViewer();
        Closing += (_, e) => { if (!AllowDiscard()) e.Cancel = true; };
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Loaded += async (_, _) => { if (!string.IsNullOrEmpty(open)) await LoadFile(open); };
        Closed += (_, _) => { tick.Stop(); seek.Stop(); frameLife.Cancel();preview?.Cancel(); rendering?.Cancel(); Player.Close(); };
        Player.MediaEnded += (_, _) => { Pause(); Position.Value = Position.Maximum; };
        Player.MediaFailed += (_, _) =>
        {
            if (string.IsNullOrEmpty(file)) return;
            Pause(); fallback = true; PlayButton.IsEnabled = false;
            Info.Text = "系统缺少该格式的播放组件，可拖动时间轴查看单帧并导出。";
            if (media.Width > 0) seek.Start();
        };
        Player.MediaOpened += (_, _) => { if (!playing) Player.Position = TimeSpan.FromSeconds(Position.Value); };
        tick.Tick += (_, _) => { quiet = true; Position.Value = Player.Position.TotalSeconds; quiet = false; };
        seek.Tick += async (_, _) => { seek.Stop(); await ShowStill(); };
        Position.ValueChanged += (_, _) =>
        {
            if (!quiet)
            {
                if (!fallback)Player.Position = TimeSpan.FromSeconds(Position.Value);
                if (fallback||exactStill&&!playing) { preview?.Cancel();seek.Stop(); seek.Start(); }
            }
            UpdateTime();
        };
        Tool.SelectionChanged += (_, _) => Label.Visibility = Tool.SelectedIndex == 3 ? Visibility.Visible : Visibility.Collapsed;
        UseCard.Checked += (_, _) => UpdateTracks(); UseCard.Unchecked += (_, _) => UpdateTracks(); CardAt.TextChanged += (_, _) => UpdateTracks();
        Zoom.ValueChanged += (_, _) => UpdateFrame();
        Format.SelectionChanged += (_, _) =>
        {
            if (Format.SelectedIndex == 2 && WidthBox.SelectedIndex == 0) WidthBox.SelectedIndex = 4;
            Mute.IsEnabled = Format.SelectedIndex < 2;
            WidthBox.IsEnabled = Format.SelectedIndex < 3&&DimensionsPreset.SelectedIndex==0;
            if(Format.SelectedIndex==2){Advanced.IsExpanded=true;Advanced.BringIntoView();}
            Quality.IsEnabled = Format.SelectedIndex < 2;
        };
    }

    async Task ShowStill()
    {
        if ((!fallback&&!exactStill)||playing||media.Width < 1 || string.IsNullOrEmpty(file)||frameLife.IsCancellationRequested) return;
        preview?.Cancel(); using var token = new CancellationTokenSource(); preview = token;
        double at=Position.Value;
        try
        {
            var b=await SourceFrame(at,token.Token);
            if(token.IsCancellationRequested||playing||at!=Position.Value||frameLife.IsCancellationRequested)return;
            Still.Source = b.Frame; Still.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Info.Text = ex.Message; }
        finally { if (preview == token) preview = null; }
    }
    Func<OpenFileDialog,string?>? PickMediaOpen {get;set;}
    Func<SaveFileDialog,string?>? PickRender {get;set;}
    async void OpenFile(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Filter = "媒体与剪辑工程|*.psvideo;*.mp4;*.wmv;*.mkv;*.mov;*.avi;*.webm;*.gif;*.mp3;*.m4a;*.wav;*.flac|棱镜剪辑工程|*.psvideo|所有文件|*.*" };
        if (Directory.Exists(folder)) d.InitialDirectory = folder;
        var name=PickMediaOpen!=null?PickMediaOpen(d):d.ShowDialog(this)==true?d.FileName:null;
        if(!string.IsNullOrWhiteSpace(name))await LoadFile(name);
    }
    async void Dropped(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0) await LoadFile(paths[0]);
    }
    async Task LoadFile(string path)
    {
        if (rendering != null || loading || editingOverlay || !AllowDiscard()) return;
        loading = true; OpenButton.IsEnabled = false;
        try
        {
            MovieProject? project = null;
            if (Path.GetExtension(path).Equals(".psvideo", StringComparison.OrdinalIgnoreCase))
            {
                project = MovieProject.Read(path);
                var original = FindOriginal(path, project);
                if (original == null) return;
                path = original;
            }
            var info = await Inspect(path,frameLife.Token);
            double reported=info.Duration;
            var page=info.Width>0?await FrameTimes.Read(path,0,info.Fps,frameLife.Token):null;
            if(page!=null)info=page.Measure(info);
            if (project != null && (project.Width != info.Width || project.Height != info.Height || Math.Min(Math.Abs(project.Duration-reported),Math.Abs(project.Duration-info.Duration))>.2))
                throw new IOException("源文件分辨率或时长与工程不符。");
            if (!IsLoaded) return;
            if (!double.IsFinite(info.Duration) || info.Duration <= 0) throw new IOException("未能读取媒体时长。");
            if(project?.Version==3)info=info.WithCanvas(project.CanvasWidth,project.CanvasHeight);
            else if(project==null&&info.Width>=4&&info.Height>=4&&Studio.ChooseCanvas is {} picker){
                var selected=picker(this,info);
                if(selected==null||!IsLoaded)return;
                info=selected;
            }
            Pause(); Player.Close(); seek.Stop(); preview?.Cancel(); Still.Visibility = Visibility.Collapsed;
            viewScale=1;viewFrom=0;trackHistory.Clear();trackDrag=null;candidate=null;
            file = path; media = info;imagesAt=page;pendingMove=0;exactStill=false;Still.Source=null; SetViewScale(0); fallback = false; PlayButton.IsEnabled = true;
            NameBox.Text = Path.GetFileName(path) + (media.Width > 0 ? $"    ·    {media.Width} × {media.Height}" : "    ·    音频");
            ((ComboBoxItem)WidthBox.Items[0]).Content=media.Reduced?"编辑宽度":"原始宽度";
            NameBox.ToolTip = media.Reduced?$"{media.OriginalWidth} × {media.OriginalHeight}  →  {media.Width} × {media.Height}":NameBox.Text;
            cx = cy = .5; Zoom.Value = 1; Ink.Children.Clear(); layers.Clear();
            Stage.Width = media.Width; Stage.Height = media.Height;
            Stage.Visibility = media.Width > 0 ? Visibility.Visible : Visibility.Collapsed;
            Empty.Text = media.Width > 0 ? "" : "当前文件仅有音轨";
            Position.Maximum = media.Duration; Position.Value = 0;
            In.Text = First.Text = Second.Text = "0"; Out.Text = N(media.Duration);
            DeletePart.IsExpanded = false; cuts.Clear(); zooms.Clear(); Edits.Items.Clear(); UseCard.IsChecked = false;
            CardAt.Text = "0"; CardLength.Text = "3"; Heading.Text = "标题"; Subheading.Text = "";
            Format.SelectedIndex = media.Width > 0 ? 0 : 3;
            if (project != null) Restore(project);else { WidthBox.SelectedIndex=0; ApplyExtras(null); }
            UpdateTime(); UpdateFrame(); RefreshMarks(); RememberState();
            Info.Text = "时间轴对应原片。可拖动定位、绘制标注，点“预览成片”查看全部效果。";
            Player.Source = new Uri(path); Player.Play(); Player.Pause();
        }
        catch (Exception ex) { Info.Text = ex.Message; }
        finally { loading = false; OpenButton.IsEnabled = true; }
    }
    void Play(object sender, RoutedEventArgs e)
    {
        if (file == "" || fallback) return;
        if (playing) { Pause(); return; }
        exactStill=false;seek.Stop();preview?.Cancel();Still.Visibility=Visibility.Collapsed;
        if (Position.Value >= media.Duration - .000001) Position.Value = 0;
        playing = true; Player.Play(); PlayButton.Content = "暂停"; tick.Start();
    }
    void Pause()
    {
        if (playing) Player.Pause(); tick.Stop(); playing = false; PlayButton.Content = "播放";
    }
    void UpdateTime()
    {
        MoveNeedle();
        Clock.Text = FrameClock(Position.Value) + " / " + FrameClock(media.Duration);
        foreach (var obj in layers) obj.Item.Visibility = Position.Value >= obj.Start && Position.Value < obj.End ? Visibility.Visible : Visibility.Hidden;
    }
    void Mark(object sender, RoutedEventArgs e)
    {
        var box = new[] { In, Out, First, Second, CardAt, MarkStart, MarkEnd }[int.Parse((string)((Button)sender).Tag)];
        box.Text = N(Position.Value);
    }
    void UpdateFrame()
    {
        double zoom = Zoom.Value;
        Factor.Text = $"{zoom:0.0} ×";
        Frame.Width = media.Width / zoom; Frame.Height = media.Height / zoom;
        Frame.StrokeThickness = Math.Max(1, media.Width / 500d);
        Frame.Visibility = zoom > 1 ? Visibility.Visible : Visibility.Collapsed;
        Frame.Margin = new Thickness(Math.Clamp(cx * media.Width - Frame.Width / 2, 0, Math.Max(0, media.Width - Frame.Width)),
            Math.Clamp(cy * media.Height - Frame.Height / 2, 0, Math.Max(0, media.Height - Frame.Height)), 0, 0);
    }
    Brush CurrentBrush() => new SolidColorBrush(new[] { Color.FromRgb(255, 75, 60), Colors.Gold, Color.FromRgb(25, 230, 174), Colors.White }[ColorBox.SelectedIndex]);
    FrameworkElement? moving;
    Point viewerStart;
    bool clickWasPlaying;
    void Begin(object sender, MouseButtonEventArgs e)
    {
        if (rendering != null || media.Width == 0) return;
        clickWasPlaying=playing;viewerStart=e.GetPosition(this);
        Pause(); from = e.GetPosition(Ink);
        if (Tool.SelectedIndex == 6)
        {
            int index = layers.FindLastIndex(m => m.Item.IsMouseOver);
            if (index < 0) return;
            moving = layers[index].Item;
            Objects.SelectedIndex = index; MarkPanel.IsExpanded = true;
            Ink.CaptureMouse(); return;
        }
        if (Tool.SelectedIndex == 5) { beforeZoom=(cx,cy,Zoom.Value);zoomDrag=true; Ink.CaptureMouse();cx=from.X/media.Width;cy=from.Y/media.Height;if(Zoom.Value==1)Zoom.Value=1.5;UpdateFrame();return; }
        Brush brush = CurrentBrush();
        double size = Math.Max(2, media.Width / 280d);
        shape = Tool.SelectedIndex switch
        {
            0 => new Polyline { Stroke = brush, StrokeThickness = size, StrokeLineJoin = PenLineJoin.Round },
            1 => new Rectangle { Stroke = brush, StrokeThickness = size },
            2 => new Rectangle { Fill = brush, Opacity = .4 },
            3 => new TextBlock
            {
                Text = Label.Text,
                Foreground = brush,
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = Math.Max(11, media.Width / 32d),
                Padding = new Thickness(size),
                Background = new SolidColorBrush(Color.FromArgb(155, 5, 18, 30)),
                FontWeight = FontWeights.Bold
            },
            _ => new Polyline { Stroke = brush, StrokeThickness = size, StrokeLineJoin = PenLineJoin.Round, Points = new PointCollection { from } }
        };
        if (shape is TextBlock) { Canvas.SetLeft(shape, from.X); Canvas.SetTop(shape, from.Y); }
        Ink.Children.Add(shape); Ink.CaptureMouse();
    }
    void Draw(object sender, MouseEventArgs e)
    {
        if(zoomDrag&&Ink.IsMouseCaptured){
            var pt=e.GetPosition(Ink);
            if((pt-from).Length>4)DragZoom(pt);
            return;
        }
        if (moving != null && Ink.IsMouseCaptured)
        {
            Point next = e.GetPosition(Ink);
            double x = Canvas.GetLeft(moving), y = Canvas.GetTop(moving);
            Canvas.SetLeft(moving, (double.IsNaN(x) ? 0 : x) + next.X - from.X);
            Canvas.SetTop(moving, (double.IsNaN(y) ? 0 : y) + next.Y - from.Y);
            from = next; return;
        }
        if (shape == null || !Ink.IsMouseCaptured) return;
        var to = e.GetPosition(Ink);
        if (shape is Rectangle rect)
        {
            Canvas.SetLeft(rect, Math.Min(from.X, to.X)); Canvas.SetTop(rect, Math.Min(from.Y, to.Y));
            rect.Width = Math.Abs(from.X - to.X); rect.Height = Math.Abs(from.Y - to.Y);
        }
        else if (shape is Polyline line)
        {
            if (Tool.SelectedIndex == 4) line.Points.Add(to);
            else
            {
                Vector dir = to - from; if (dir.Length < .01) return;
                dir.Normalize(); dir *= line.StrokeThickness * 4;
                Vector side = new Vector(dir.Y, -dir.X) * .54;
                line.Points = new PointCollection { from, to, to - dir + side, to, to - dir - side };
            }
        }
    }
    void End(object sender, MouseButtonEventArgs e)
    {
        if(zoomDrag){zoomDrag=false;Ink.ReleaseMouseCapture();return;}
        if (moving != null) { moving = null; Ink.ReleaseMouseCapture(); return; }
        if (shape == null) return;
        Ink.ReleaseMouseCapture();
        if(shape is not TextBlock&&(e.GetPosition(this)-viewerStart).Length<3){Ink.Children.Remove(shape);shape=null;if(!clickWasPlaying)Play(this,e);return;}
        if ((shape is Rectangle && double.IsNaN(shape.Width)) || (shape is Polyline p && p.Points.Count < 2))
        { Ink.Children.Remove(shape); shape = null; return; }
        double start = Life.SelectedIndex == 0 ? 0 : Math.Min(Position.Value,Math.Max(0,media.Duration-Unit));
        double end = Life.SelectedIndex switch { 1 => start + 3, 2 => start + 5, _ => media.Duration };
        layers.Add((shape, start, Math.Min(end, media.Duration))); shape = null; UpdateTime(); RefreshMarks();
    }
    void Undo(object sender, RoutedEventArgs e)
    {
        if (layers.Count == 0 || rendering != null) return;
        Ink.Children.Remove(layers[^1].Item); layers.RemoveAt(layers.Count - 1); RefreshMarks();
    }

    List<TimedLayer> Rasterize(string dir)
    {
        var files = new List<TimedLayer>();
        if (Format.SelectedIndex >= 3 || layers.Count == 0) return files;
        try
        {
            foreach (var group in layers.GroupBy(x => (x.Start, x.End)))
            {
                foreach (var layer in layers) layer.Item.Visibility = (layer.Start, layer.End) == group.Key ? Visibility.Visible : Visibility.Hidden;
                Ink.UpdateLayout();
                var bmp = new RenderTargetBitmap(media.Width, media.Height, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(Ink);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bmp));
                string path = Path.Combine(dir, files.Count + ".png");
                using (var stream = File.Create(path)) encoder.Save(stream);
                var masks=new List<MovieMask>();
                foreach(var l in group.Where(l=>l.Item is Image{Tag:MovieOverlay})){
                    var o=(MovieOverlay)l.Item.Tag;
                    int x=(int)Canvas.GetLeft(l.Item),y=(int)Canvas.GetTop(l.Item);
                    foreach(var m in o.Masks)masks.Add(m with{X=m.X+x,Y=m.Y+y});
                }
                files.Add(new TimedLayer(path, group.Key.Start, group.Key.End,masks));
            }
            return files;
        }
        finally { UpdateTime(); }
    }
    static double Seconds(TextBox box)
    {
        if (double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) && v >= 0) return v;
        throw new ArgumentException("时间请填写非负秒数。");
    }
    async void Export(object sender, RoutedEventArgs e)
    {
        if (rendering != null) { rendering.Cancel(); return; }
        if (file == "" || loading) { Info.Text = "请先打开媒体文件。"; return; }
        Pause();
        var ext = new[] { "mp4", "wmv", "gif", "mp3", "m4a" }[Format.SelectedIndex];
        var d = new SaveFileDialog
        {
            Filter = $"{ext.ToUpperInvariant()}|*.{ext}",
            DefaultExt = "." + ext,
            FileName = Path.GetFileNameWithoutExtension(file) + "_剪辑." + ext,
            InitialDirectory = Directory.Exists(folder) ? folder : Path.GetDirectoryName(file)
        };
        var target=PickRender!=null?PickRender(d):d.ShowDialog(this)==true?d.FileName:null;
        if(string.IsNullOrWhiteSpace(target))return;
        d.FileName=Path.GetFullPath(target);
        if(!Path.GetExtension(d.FileName).Equals("."+ext,StringComparison.OrdinalIgnoreCase)){Info.Text="请使用所选的文件扩展名。";return;}
        if (string.Equals(d.FileName, file, StringComparison.OrdinalIgnoreCase)) { Info.Text = "请使用新文件名，保留原片。"; return; }
        string? kept=null;
        string dir = Path.Combine(Path.GetTempPath(), "PrismSnap-" + Guid.NewGuid().ToString("N"));
        try
        {
            var start = Seconds(In); var end = Seconds(Out);
            Directory.CreateDirectory(dir);
            PreviewButton.IsEnabled=false;rendering = new(); ExportButton.Content = "取消导出"; Settings.IsEnabled = OpenButton.IsEnabled = SaveButton.IsEnabled = false;
            var edit=MakeEdit(dir,d.FileName);
            double duration=Parts(edit,media,Format.SelectedIndex<3).Sum(x=>x.Length);
            Info.Text = "准备导出…";
            var clock=System.Diagnostics.Stopwatch.StartNew();
            await Render(edit,media,t=>Info.Text="导出中    "+ProgressText(t,duration,clock.Elapsed),rendering.Token,
                (target,meta)=>kept=AskPartial(this,target,meta));
            Info.Text = $"已导出   {new FileInfo(file).Length/1048576d:0.##} → {new FileInfo(d.FileName).Length/1048576d:0.##} MB    "+d.FileName;
        }
        catch (OperationCanceledException) { Info.Text=kept==null?"已取消导出。":"已另存完成的部分    "+kept; }
        catch (Exception ex) { Info.Text = ex.Message; if (IsLoaded) MessageBox.Show(this, ex.Message, "导出失败", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally
        {
            PreviewButton.IsEnabled=true;Settings.IsEnabled = OpenButton.IsEnabled = SaveButton.IsEnabled = true; ExportButton.Content = "导出";
            rendering?.Dispose(); rendering = null;
            try { if (Directory.Exists(dir)) { foreach (var png in Directory.GetFiles(dir, "*.png")) File.Delete(png); Directory.Delete(dir, false); } } catch { }
        }
    }
}
