using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PrismSnap;

/// <summary>Floating reference image. Marks are kept in source coordinates independently of display zoom.</summary>
public sealed partial class Pinned : Window
{
    private enum Tool { Drag, Pen, Rect, Arrow, Number, Text, Select,Ellipse,Highlight,Marker,Mosaic,Blur,Object }
    private sealed record Mark(Tool Kind, Brush Ink, double Weight, List<Point> Points, string Label = "")
    {
        public bool Dashed{get;init;}=Defaults.Dashed;
        public bool Flat{get;init;}=Defaults.FlatTip;
        public bool Shadow{get;init;}=Defaults.Shadow;
        public string Face{get;init;}=Defaults.Family;
        public int Size{get;init;}=Defaults.Size;
        public bool Italic{get;init;}=Defaults.Italic;
        public bool Bold{get;init;}=Defaults.Bold;
        public BitmapSource? Patch{get;set;}
        public Rect Painted{get;set;}=Rect.Empty;
    }

    private readonly Action<BitmapSource> edit, save, copy;
    private BitmapSource image;
    private readonly Canvas panel = new() { Background = Brushes.Transparent, ClipToBounds = true };
    private readonly Image preview = new() { Stretch = Stretch.Fill };
    private readonly List<Mark> marks = new();
    private readonly Stack<Mark> undone = new();
    private readonly Dictionary<Tool, Button> buttons = new();
    private readonly Border bar = new();
    private readonly TextBlock feedback = new() { Foreground = Brushes.White, FontSize = 12, Margin = new Thickness(9, 5, 9, 5) };
    private readonly Border status = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(1300) };
    private static readonly Brush Night = ColorBrush("#F21A2D3C"), Teal = ColorBrush("#136F63");
    private Brush ink = ColorBrush("#E73951");
    private double zoom, thickness = 3;
    private Tool tool;
    private Mark? drawing;
    private Rect frame;
    private Rect canvas;
    private int resizeEdges;
    private Point resizeStart;
    private Rect resizeSource;
    private Point windowStart;
    private Point mid => new(Width / 2, Height / 2);
    private double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;

    private static Brush ColorBrush(string s)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(s)!);
        b.Freeze();
        return b;
    }

    public Pinned(BitmapSource image, Action<BitmapSource> toEditor, Action<BitmapSource> save, Action<BitmapSource> copy)
    {
        this.image = image;
        edit = toEditor;
        this.save = save;
        this.copy = copy;
        canvas = frame = new Rect(0, 0, image.PixelWidth, image.PixelHeight);
        Title = $"棱镜贴图  ·  {image.PixelWidth} × {image.PixelHeight}";
        Topmost = true;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        ShowInTaskbar = false;
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        var root = new Grid { Background = ColorBrush("#01FFFFFF"), ClipToBounds = true };
        Content = new Border { Child = root, BorderThickness = new Thickness(1), BorderBrush = Teal };
        root.Children.Add(panel);
        panel.Children.Add(preview);
        preview.Source = image;
        RenderOptions.SetBitmapScalingMode(preview, BitmapScalingMode.HighQuality);
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        bar.Child = tools;
        bar.Padding = new Thickness(4);
        bar.Background = Night;
        bar.CornerRadius = new CornerRadius(8);
        bar.HorizontalAlignment = HorizontalAlignment.Right;
        bar.VerticalAlignment = VerticalAlignment.Top;
        bar.Margin = new Thickness(6);
        bar.Visibility = Visibility.Collapsed;
        root.Children.Add(bar);
        status.Child = feedback;
        status.Background = Night;
        status.CornerRadius = new CornerRadius(6);
        status.HorizontalAlignment = HorizontalAlignment.Center;
        status.VerticalAlignment = VerticalAlignment.Bottom;
        status.Margin = new Thickness(6);
        status.Visibility = Visibility.Collapsed;
        status.IsHitTestVisible = false;
        root.Children.Add(status);
        timer.Tick += (_, _) => { timer.Stop(); status.Visibility = Visibility.Collapsed; };
        Closed += (_, _) => timer.Stop();

        Button Add(string glyph, string tooltip, Action run)
        {
            var b = new Button
            {
                ToolTip = tooltip,
                Content = glyph,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 15,
                Width = 29,
                Height = 28,
                Padding = new Thickness(0),
                Margin = new Thickness(1, 0, 1, 0),
                Background = Brushes.Transparent,
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Focusable = false
            };
            b.Click += (_, _) => run();
            tools.Children.Add(b);
            return b;
        }
        buttons[Tool.Drag] = Add("\uE7C2", "移动  ·  M", () => Choose(Tool.Drag));
        buttons[Tool.Pen] = Add("\uE70F", "画笔  ·  P", () => Choose(Tool.Pen));
        buttons[Tool.Arrow] = Add("\uE72A", "箭头  ·  A", () => Choose(Tool.Arrow));
        buttons[Tool.Number] = Add("①", "步骤  ·  N", () => Choose(Tool.Number));
        buttons[Tool.Number].FontFamily = FontFamily;
        Add("\uE7A7", "撤销  ·  Ctrl + Z", Undo);
        Add("\uE8C8", "复制  ·  Ctrl + C", () => Send(copy));
        Add("\uE712", "更多操作  ·  右键", () => MenuAt(root));
        SetupPin(Add("\uE711", "关闭  ·  Esc", Close));
        panel.MouseLeftButtonDown += Down;
        panel.MouseMove += Move;
        panel.MouseLeftButtonUp += (_, _) => EndStroke();
        panel.LostMouseCapture += (_, _) => EndStroke();
        panel.MouseRightButtonUp += (_, e) => { e.Handled = true; MenuAt(panel); };
        MouseEnter += (_, _) => ShowBar();
        MouseLeave += (_, _) => bar.Visibility = Visibility.Collapsed;
        PreviewMouseWheel += (_, e) =>
        {
            e.Handled = WheelStep(e.Delta, Keyboard.Modifiers, e.GetPosition(this));
        };
        PreviewKeyDown += (_, e) =>
        {
            if (DispatchPin(e.Key, Keyboard.Modifiers, e.IsRepeat)) e.Handled = true;
        };
        PreviewKeyUp += (_, e) => { if (e.Key == Key.Space && EndSpace()) e.Handled = true; };
        Deactivated += (_, _) => CancelSpace();
        Choose(Tool.Drag);
        Fit(true);
        Loaded += (_, _) => Flash("滚轮缩放   ·   右键更多");
    }

    private void ShowBar() => bar.Visibility = Width >= 276 && Height >= 90 && drawing == null && tool == Tool.Drag
        ? Visibility.Visible : Visibility.Collapsed;

    private void Flash(string message)
    {
        feedback.Text = message;
        status.Visibility = Width < 108 || Height < 48 ? Visibility.Collapsed : Visibility.Visible;
        timer.Stop(); timer.Start();
    }
    private void SetAlpha(double opacity) { Opacity = Math.Clamp(opacity, .15, 1); Flash($"不透明度   {Opacity:P0}"); }

    private void Fit(bool first = false)
    {
        var work = DisplayArea.For(this);
        var fit = Math.Min(work.Width * .75 / canvas.Width, work.Height * .75 / canvas.Height);
        var target = Math.Min(fit, Math.Max(1.0 / Dpi, 60 / Math.Min(canvas.Width, canvas.Height)));
        Zoom(target, first ? default : mid, first);
    }

    private void Zoom(double value, Point anchor, bool first = false)
    {
        // Source pixels are retained at all display scales, including 1 x 1 color samples.
        double longest = Math.Max(canvas.Width, canvas.Height);
        double valueClamped = Math.Clamp(value, Math.Min(32, 28 / longest), Math.Min(100, 13500 / longest));
        if (!first && zoom > 0)
        {
            double k = valueClamped / zoom;
            Left -= (anchor.X - 1) * (k - 1);
            Top -= (anchor.Y - 1) * (k - 1);
        }
        zoom = valueClamped;
        Width = Math.Max(8, Math.Round(canvas.Width * zoom)) + 2;
        Height = Math.Max(8, Math.Round(canvas.Height * zoom)) + 2;
        preview.Width = Width - 2; preview.Height = Height - 2;
        if (!first)
        {
            if (IsMouseOver) ShowBar();
            if(Defaults.ShowZoom)Flash($"{zoom * Dpi:P0}    ·    {canvas.Width} × {canvas.Height}");
            if(!selectedArea.IsEmpty){var a=selectedArea;selectStart=a.TopLeft;SelectRegion(a.BottomRight);selectStart=null;}
        }
    }

    private void Choose(Tool next)
    {
        EndStroke();
        if(next!=Tool.Select)ClearSelection();
        activeMark=-1;
        tool = next;
        panel.Cursor = next == Tool.Drag ? Cursors.SizeAll : next == Tool.Text ? Cursors.IBeam : Cursors.Cross;
        foreach (var (kind, button) in buttons) button.Background = kind == next ? Teal : Brushes.Transparent;
        if (IsMouseOver) ShowBar();
        if(next==Tool.Object)Flash("点击选择   ·   拖动调整   ·   F2 编辑文字");
        else if (next != Tool.Drag) Flash("绘图中   ·   Esc 返回移动");
    }

    private Point ToSource(MouseEventArgs e)
    {
        var p = e.GetPosition(panel);
        return new Point(canvas.X + Math.Clamp(p.X / preview.Width * canvas.Width, 0, canvas.Width),
            canvas.Y + Math.Clamp(p.Y / preview.Height * canvas.Height, 0, canvas.Height));
    }

    // Ctrl-dragging a border changes the exported canvas, without resampling or discarding hidden content.
    private int Edges(Point p)
    {
        if (tool != Tool.Drag || !Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return 0;
        return (p.X < 7 ? 1 : p.X >= panel.ActualWidth - 7 ? 2 : 0) |
            (p.Y < 7 ? 4 : p.Y >= panel.ActualHeight - 7 ? 8 : 0);
    }

    private void ResizeCanvas(Point screen)
    {
        var d = (screen - resizeStart) / (Dpi * zoom);
        double x = Math.Round(d.X), y = Math.Round(d.Y);
        double l = resizeSource.Left, t = resizeSource.Top, r = resizeSource.Right, b = resizeSource.Bottom;
        if ((resizeEdges & 1) != 0) l = Math.Min(l + x, r - 1);
        if ((resizeEdges & 2) != 0) r = Math.Max(r + x, l + 1);
        if ((resizeEdges & 4) != 0) t = Math.Min(t + y, b - 1);
        if ((resizeEdges & 8) != 0) b = Math.Max(b + y, t + 1);
        var next = new Rect(l, t, r - l, b - t);
        if (next.Width * next.Height > 58_000_000 || Math.Max(next.Width, next.Height) * zoom > 13500) return;
        canvas = next;
        Left = windowStart.X + (l - resizeSource.Left) * zoom;
        Top = windowStart.Y + (t - resizeSource.Top) * zoom;
        Zoom(zoom, default, true);
        Flash($"{canvas.Width} × {canvas.Height} px");
        UpdateDrawing();
    }
    private void Down(object sender, MouseButtonEventArgs e)
    {
        var pt = e.GetPosition(panel);
        if (TakePan()) { DragMove(); return; }
        if(tool==Tool.Object){StartObject(ToSource(e),e.ClickCount>=2);return;}
        resizeEdges = Edges(pt);
        if (resizeEdges != 0)
        {
            PushEdit();resizeSource = canvas;
            resizeStart = panel.PointToScreen(pt);
            windowStart = new Point(Left, Top);
            bar.Visibility = Visibility.Collapsed;
            panel.CaptureMouse();
            return;
        }
        if(tool==Tool.Select){selectStart=ToSource(e);ClearSelection();panel.CaptureMouse();return;}
        PrepareDrawing(Keyboard.Modifiers);
        if (tool == Tool.Drag)
        {
            if (e.ClickCount >= 2) { ActionFor(Defaults.DoubleClick);return; }
            DragMove();
            return;
        }
        BeginAnnotation(ToSource(e), true);
    }

    private void BeginAnnotation(Point p, bool capture)
    {
        var label = tool == Tool.Number ? (1 + marks.Count(m => m.Kind == Tool.Number)).ToString() : "";
        if (tool == Tool.Text)
        {
            label = AskText();
            if (label.Length == 0) return;
        }
        var mark = new Mark(tool, ink, thickness / zoom, new List<Point> { p }, label);
        PushEdit();marks.Add(mark);dirty=true;saved=false;
        undone.Clear();
        if (tool is Tool.Arrow or Tool.Rect or Tool.Pen or Tool.Highlight or Tool.Ellipse or Tool.Marker or Tool.Mosaic or Tool.Blur)
        {
            drawing = mark;
            if(capture) panel.CaptureMouse();
        }
        status.Visibility = Visibility.Collapsed;
        UpdateDrawing();
    }

    private string AskText(string old="")
    {
        if(AskLabel!=null)return AskLabel(old);
        return new PinTextDialog(this,old).Read();
    }

    private void Move(object sender, MouseEventArgs e)
    {
        if(movingMark!=null&&e.LeftButton==MouseButtonState.Pressed){TrackObject(ToSource(e));return;}
        if(selectStart!=null&&tool==Tool.Select&&e.LeftButton==MouseButtonState.Pressed){SelectRegion(ToSource(e));return;}
        if (resizeEdges != 0) { ResizeCanvas(panel.PointToScreen(e.GetPosition(panel))); return; }
        if (tool == Tool.Drag)
        {
            panel.Cursor = Edges(e.GetPosition(panel)) switch
            {
                1 or 2 => Cursors.SizeWE,
                4 or 8 => Cursors.SizeNS,
                5 or 10 => Cursors.SizeNWSE,
                6 or 9 => Cursors.SizeNESW,
                _ => Cursors.SizeAll
            };
        }
        if (drawing == null || e.LeftButton != MouseButtonState.Pressed) return;
        var pt = ToSource(e);
        if (tool is not (Tool.Pen or Tool.Marker) && drawing.Points.Count > 1) drawing.Points[1] = pt;
        else if ((pt - drawing.Points[^1]).Length * zoom >= .75) drawing.Points.Add(pt);
        UpdateDrawing();
    }
    private void EndStroke()
    {
        if(movingMark!=null){FinishObject();return;}
        if(selectStart!=null){selectStart=null;panel.ReleaseMouseCapture();}
        if (resizeEdges != 0)
        {
            resizeEdges = 0;
            panel.ReleaseMouseCapture();
            if (IsMouseOver) ShowBar();
        }
        if (drawing == null) return;
        if (drawing.Points.Count == 1 && drawing.Kind != Tool.Pen) marks.Remove(drawing);
        else if(drawing.Kind is Tool.Blur or Tool.Mosaic)BakePatch(drawing);
        drawing = null;
        panel.ReleaseMouseCapture();
        if(ctrlPen){ctrlPen=false;Choose(Tool.Drag);}
        UpdateDrawing();
    }
    private void Undo()
    {
        EndStroke();
        if(Rewind(false))return;
        if (marks.Count == 0) return;
        undone.Push(marks[^1]); marks.RemoveAt(marks.Count - 1);dirty=true;saved=false;UpdateDrawing();
    }
    private void Redo()
    {
        if(Rewind(true))return;
        if (!undone.TryPop(out var mark)) return;
        marks.Add(mark); dirty=true;saved=false;UpdateDrawing();
    }
    private void UpdateDrawing()
    {
        if (marks.Count == 0 && canvas == frame) { preview.Source = image; return; }
        var group = new DrawingGroup { ClipGeometry = new RectangleGeometry(canvas) };
        using (var dc = group.Open()) Paint(dc);
        preview.Source = new DrawingImage(group);
    }
    private void Paint(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, canvas);
        dc.DrawImage(image, frame);
        foreach (var mark in marks)
        {
            var a = mark.Points[0]; var b = mark.Points[^1];
            double w = mark.Weight;
            var pen = new Pen(mark.Ink, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            if(mark.Dashed)pen.DashStyle=DashStyles.Dash;
            if(mark.Kind==Tool.Ellipse)dc.DrawGeometry(null,pen,new EllipseGeometry(new Rect(a,b)));
            if(mark.Kind==Tool.Highlight){dc.PushOpacity(.4);dc.DrawRectangle(mark.Ink,null,new Rect(a,b));dc.Pop();}
            if(mark.Kind is Tool.Mosaic or Tool.Blur){
                if(mark.Patch!=null)dc.DrawImage(mark.Patch,mark.Painted.IsEmpty?new Rect(a,b):mark.Painted);else dc.DrawRectangle(ColorBrush("#33192D42"),pen,new Rect(a,b));
            }
            if (mark.Kind == Tool.Rect) dc.DrawRectangle(null, pen, new Rect(a, b));
            if (mark.Kind is Tool.Pen or Tool.Marker)
            {
                if(mark.Kind==Tool.Marker){dc.PushOpacity(.42);pen.Thickness*=5;if(mark.Flat)pen.StartLineCap=pen.EndLineCap=PenLineCap.Flat;}
                if (mark.Points.Count == 1) dc.DrawEllipse(mark.Ink, null, a, w / 2, w / 2);
                var path = new StreamGeometry();
                using (var c = path.Open())
                {
                    c.BeginFigure(a, false, false);
                    for (int i = 1; i < mark.Points.Count; i++) c.LineTo(mark.Points[i], true, true);
                }
                dc.DrawGeometry(null, pen, path);
                if(mark.Kind==Tool.Marker)dc.Pop();
            }
            if (mark.Kind == Tool.Arrow && a != b)
            {
                var v = b - a;
                double size = Math.Min(v.Length * .65, w * 5.5);
                v.Normalize();
                var n = new Vector(-v.Y, v.X) * size * .45;
                var head = b - v * size;
                dc.DrawLine(pen, a, head + v * size * .25);
                var path = new StreamGeometry();
                using (var c = path.Open())
                {
                    c.BeginFigure(b, true, true);
                    c.LineTo(head + n, true, false); c.LineTo(head - n, true, false);
                }
                dc.DrawGeometry(mark.Ink, null, path);
            }
            if (mark.Kind is Tool.Number or Tool.Text)
            {
                bool number = mark.Kind == Tool.Number;
                var txt = new FormattedText(mark.Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily(mark.Face), mark.Italic?FontStyles.Italic:FontStyles.Normal, mark.Bold?FontWeights.SemiBold:FontWeights.Normal, FontStretches.Normal),
                    Math.Min(1000, number?w*5.1:w*mark.Size/3d), Brushes.White, 1);
                if(mark.Shadow){var box=new Rect(a+new Vector(w,w),new Size(txt.Width+4*w,txt.Height+2*w));dc.DrawRoundedRectangle(ColorBrush("#50000000"),null,box,w,w);}
                if (number)
                {
                    double r = Math.Max(w * 5.2, txt.Width / 2 + w * 1.3);
                    dc.DrawEllipse(mark.Ink, new Pen(Brushes.White, w * .6), a, r, r);
                    dc.DrawText(txt, new Point(a.X - txt.Width / 2, a.Y - txt.Height / 2));
                }
                else
                {
                    dc.DrawRoundedRectangle(mark.Ink, null, new Rect(a, new Size(txt.Width + 4 * w, txt.Height + 2 * w)), w, w);
                    dc.DrawText(txt, new Point(a.X + 2 * w, a.Y + w));
                }
            }
        }
    }
    internal BitmapSource Snapshot()
    {
        if (marks.Count == 0 && canvas == frame) return image;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-canvas.X, -canvas.Y));
            Paint(dc);
            dc.Pop();
        }
        var result = new RenderTargetBitmap((int)canvas.Width, (int)canvas.Height, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual); result.Freeze();
        return result;
    }
    private void Send(Action<BitmapSource> action)
    {
        try { action(Snapshot()); if (action == copy) Flash("已复制图像"); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "贴图", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private bool DispatchPin(Key key, ModifierKeys mod, bool repeated = false)
    {
        if ((mod & (ModifierKeys.Alt | ModifierKeys.Windows)) != 0) return false;
        if (key == Key.Space && mod == ModifierKeys.None) return StartSpace(repeated);
        if (spaceDown) spaceConsumed = true;
        if (repeated && key is not (Key.Left or Key.Right or Key.Up or Key.Down or Key.OemPlus or Key.OemMinus or Key.Add or Key.Subtract)) return false;
        if (ObjectKeys(key, mod)) return true;
        if(mod==(ModifierKeys.Control|ModifierKeys.Shift)&&key is Key.Z or Key.Y){RestoreCrop(key==Key.Y);return true;}
        if (mod == ModifierKeys.Control)
        {
            switch (key)
            {
                case Key.C: if(selectedArea.IsEmpty)Send(copy);else copy(SelectionImage());break;
                case Key.S: if(selectedArea.IsEmpty)TrySave();else save(SelectionImage());break;
                case Key.V: PasteNew?.Invoke();break;
                case Key.Enter:Close();break;
                case Key.E: Send(edit); break;
                case Key.Z: Undo(); break;
                case Key.Y: Redo(); break;
                case Key.D0: Zoom(1 / Dpi, mid); break;
                default: return false;
            }
        }
        else if (mod == ModifierKeys.None) switch (key)
            {
                case Key.Escape: if (tool != Tool.Drag) Choose(Tool.Drag); else ActionFor(Defaults.Escape); break;
                case Key.C:Choose(Tool.Select);break;
                case Key.Q:NewCapture?.Invoke();break;
                case Key.O:Choose(Tool.Ellipse);break;
                case Key.H:Choose(Tool.Highlight);break;
                case Key.B:Choose(Tool.Mosaic);break;
                case Key.U:Choose(Tool.Blur);break;
                case Key.F:Choose(Tool.Marker);break;
                case Key.F4:RecognizeImage?.Invoke(SelectionImage());break;
                case Key.L:lockZoom=!lockZoom;Flash(lockZoom?"缩放已锁定":"缩放已解锁");break;
                case Key.PageUp:CyclePin(-1);break;
                case Key.PageDown:CyclePin(1);break;
                case Key.M: Choose(Tool.Drag); break;
                case Key.P: Choose(Tool.Pen); break;
                case Key.R: Choose(Tool.Rect); break;
                case Key.A: Choose(Tool.Arrow); break;
                case Key.N: Choose(Tool.Number); break;
                case Key.T: Choose(Tool.Text); break;
                case Key.Enter: if(!selectedArea.IsEmpty)CropPin();else ActionFor(Defaults.Enter);break;
                case Key.Left: Left--; break;
                case Key.Right: Left++; break;
                case Key.Up: Top--; break;
                case Key.Down: Top++; break;
                default: return false;
            }
        else return false;
        return true;
    }
    private void MenuAt(FrameworkElement target)=>BuildPinMenu(target).IsOpen=true;
    private ContextMenu BuildPinMenu(FrameworkElement target)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.MousePoint };
        MenuItem Item(ItemsControl group, string text, Action? action, string key = "", bool check = false)
        {
            var item = new MenuItem { Header = text, InputGestureText = key, IsChecked = check };
            if (action != null) item.Click += (_, _) => action();
            group.Items.Add(item);
            return item;
        }
        ObjectMenu(menu);PinMenu(menu);
        Item(menu, "发送到编辑器", () => Send(edit), "Ctrl+E");
        if (Application.Current != null && Application.Current.Windows.OfType<Pinned>().Count() > 1)
            Item(menu, "全部发送到编辑器", () => { foreach (var p in Application.Current.Windows.OfType<Pinned>().ToArray()) p.Send(edit); });
        Item(menu, "复制图像", () => Send(copy), "Ctrl+C");
        Item(menu,"保存",()=>TrySave(),"Ctrl+S");
        Item(menu, "另存为…", () => TrySave(true), "Ctrl+Shift+S");
        menu.Items.Add(new Separator());
        var modes = Item(menu, "贴图标注", null);
        foreach (var (name, kind, shortcut) in new[] { ("移动", Tool.Drag, "M"), ("画笔", Tool.Pen, "P"), ("矩形", Tool.Rect, "R"),
            ("箭头", Tool.Arrow, "A"), ("步骤编号", Tool.Number, "N"), ("文字框", Tool.Text, "T") })
            Item(modes, name, () => Choose(kind), shortcut, kind == tool);
        var colors = Item(menu, "笔触样式", null);
        foreach (var (name, code) in new[] { ("朱红", "#E73951"), ("松绿", "#0B9C79"), ("琥珀", "#ED9218"), ("靛蓝", "#2D64DD"), ("墨黑", "#152636") })
        {
            var b = ColorBrush(code);
            var row = Item(colors, name, () => ink = b, "", b.ToString() == ink.ToString());
            row.Icon = new Border { Width = 13, Height = 13, CornerRadius = new CornerRadius(7), Background = b };
        }
        colors.Items.Add(new Separator());
        foreach (int width in new[] { 2, 3, 5, 8 }) Item(colors, $"{width} px", () => thickness = width, "", width == thickness);
        Item(menu, "撤销", Undo, "Ctrl+Z").IsEnabled = marks.Count > 0||earlier.Count>0;
        Item(menu, "重做", Redo, "Ctrl+Y").IsEnabled = undone.Count > 0||later.Count>0;
        menu.Items.Add(new Separator());
        Item(menu, "保持置顶", () => Topmost = !Topmost, "", Topmost);
        Item(menu, "实际像素", () => Zoom(1 / Dpi, mid), "Ctrl+0");
        Item(menu, "适合屏幕", () => Fit());
        Item(menu, "重置画布", () => { canvas = frame; UpdateDrawing(); Fit(); }, "Ctrl+拖动边缘调整").IsEnabled = canvas != frame;
        var alpha = Item(menu, "不透明度", null, "Ctrl+滚轮");
        foreach (int n in new[] { 100, 80, 60, 40, 20 }) Item(alpha, n + "%", () => SetAlpha(n / 100d), "", Math.Abs(n / 100d - Opacity) < .005);
        Item(menu, "关闭贴图", Close, "Esc");
        return menu;
    }
}
