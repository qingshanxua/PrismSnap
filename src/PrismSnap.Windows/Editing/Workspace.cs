using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shapes;

namespace PrismSnap;

public partial class Artboard
{
    private static SolidColorBrush Brush(string color)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); b.Freeze(); return b;
    }
    private static readonly Brush Dark = Brush("#182638"), Muted = Brush("#596A7D"), Accent = Brush("#136F63"), Tint = Brush("#DDF3ED"), Edge = Brush("#DFE6EB");
    private static DrawingBrush Checker()
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 16, 16));
            dc.DrawRectangle(Brush("#ECEFF2"), null, new Rect(0, 0, 8, 8));
            dc.DrawRectangle(Brush("#ECEFF2"), null, new Rect(8, 8, 8, 8));
        }
        var pattern = new DrawingBrush(group) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute };
        pattern.Freeze(); return pattern;
    }
    private static TextBlock Label(string text, double size = 13, Brush? color = null) => new()
    {
        Text = text,
        Foreground = color ?? Muted,
        FontSize = size,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    private static Border Divider() => new() { Background = Edge, Width = 1, Height = 19, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 9, 0) };
    private static Button Btn(object face, Action invoke, string? tip = null)
    {
        var b = new Button { Content = face, ToolTip = tip, Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(2, 1, 2, 1), Cursor = Cursors.Hand, MinWidth = 0, MinHeight = 0, VerticalAlignment = VerticalAlignment.Center };
        b.Click += (_, _) => invoke(); return b;
    }
    private static Path Icon(string data, Brush color, double sz = 18)
        => new() { Data = Geometry.Parse(data), Stroke = color, StrokeThickness = 1.55, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = sz, Height = sz, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
    private static void Item(ContextMenu m, string header, Action invoke)
    {
        var item = new MenuItem { Header = header, Padding = new Thickness(8, 5, 12, 5) };
        item.Click += (_, _) => invoke();
        m.Items.Add(item);
    }

    private readonly Dictionary<string, (Button button, Path icon, TextBlock label)> rail = new();
    private readonly Dictionary<string, Border> chips = new();
    private readonly ComboBox strokeBox = new() { Width = 65, Height = 29, VerticalAlignment = VerticalAlignment.Center, ToolTip = "线宽（像素）" };
    private readonly ComboBox fontBox = new() { Width = 66, Height = 29, VerticalAlignment = VerticalAlignment.Center, ToolTip = "字号（像素）" };
    private readonly CheckBox solidBox = new() { Content = "填充", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 6, 0), ToolTip = "填充矩形、椭圆、文字框和多边形" };
    private readonly Slider alphaBar = new() { Minimum = .05, Maximum = 1, Value = 1, Width = 70, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 6, 0), ToolTip = "标注不透明度", SmallChange = .05 };
    private readonly Border inkChip = new() { Width = 19, Height = 19, CornerRadius = new CornerRadius(5) };
    private readonly TextBlock modeLabel = Label("选择", 13, Dark);
    private readonly StackPanel extra = new() { Orientation = Orientation.Horizontal };
    private readonly (string id, string title, string icon, string tip)[] tools =
    {
        ("move","选择","M3 2L19 12 11 13 6 20Z M11 13L18 21","拖动标注，双击编辑文字，拖右下角缩放。空白处拖动可框选 (V)"),
        ("crop","裁切","M5 1V17H21 M1 5H17V21 M9 13L21 1","拖动选择区域并确认裁切 (C)"),
        ("arrow","箭头","M2 20L20 2 M8 2H20V14","拖动绘制箭头，按 Shift 锁定角度 (A)"),
        ("line","直线","M3 19L19 3 M3 17V19H5 M17 3H19V5","直线 (L)"),
        ("rect","矩形","M2 4H20V18H2Z","按 Shift 绘制正方形 (R)"),
        ("ellipse","椭圆","M11 3A9 8 0 1 1 10.99 3Z","按 Shift 绘制圆形 (O)"),
        ("pen","画笔","M2 20L3 15 16 2Q17 1 18 2L20 4Q21 5 20 6L7 19Z M13 5L17 9","按住并拖动画线 (P)"),
        ("highlight","高亮","M3 14L15 2 21 8 9 20Z M6 11L12 17 M5 17L1 21H7","荧光色带，拖出强调区域 (H)"),
        ("text","文字","M2 6V2H20V6 M11 2V20 M6 20H16","单击放置文字 (T)"),
        ("callout","气泡","M5 3H17Q21 3 21 7V13Q21 17 17 17H10L5 21V17Q1 17 1 13V7Q1 3 5 3Z M6 8H16 M6 12H12","添加对话气泡"),
        ("step","序号","M11 2A9 9 0 1 1 10.99 2Z M8 8L11 6V16 M8 16H14","单击放置连续编号 (S)"),
        ("blur","模糊","M11 1C9 5 3 10 3 14A8 8 0 0 0 19 14C19 10 13 5 11 1Z M7 14Q7 18 11 18","框选局部模糊，线宽控制强度 (B)"),
        ("mosaic","马赛克","M2 2H20V20H2Z M2 8H20 M2 14H20 M8 2V20 M14 2V20 M3 3L7 7 M9 9L13 13 M15 15L19 19","框选像素化，线宽控制强度 (M)"),
        ("eraser","橡皮","M3 15L14 2 21 9 12 19H7Z M8 9L15 16 M12 19H21","单击删除标注，拖动擦去底图像素 (E)"),
        ("magnify","放大","M9.5 2A7.5 7.5 0 1 1 9.49 2Z M15 15L21 21 M6 9H13 M9.5 5.5V12.5","拖动圈出要放大的细节"),
        ("more","更多","M3 10A1 1 0 1 1 2.99 10Z M11 10A1 1 0 1 1 10.99 10Z M19 10A1 1 0 1 1 18.99 10Z","插入图片、弧形文字、聚光、套索等")
    };
    private readonly (string id, string title)[] overflow ={
        ("curved","弧形文字"),("emoji","表情符号"),("pointer","鼠标指针"),("image","插入图片…"),("bracket","方括号"),("elbow","折线箭头"),
        ("pan","平移与滚动"),("style","标注样式…"),("boxtext","矩形文本框"),("ovaltext","椭圆文本框"),("wave","波浪线"),("marker","手绘荧光笔"),("polyline","折线"),("polygon","多边形"),("selectrect","矩形选区"),("selectoval","椭圆选区"),("selectround","圆角选区"),("selectpoly","多边形选区"),("lasso","自由选区"),("spotlight","聚光灯"),("picker","吸管取色"),("clone","仿制图章"),("fill","油漆桶"),("transparent","设为透明色")
    };
    private void Build()
    {
        Foreground = Dark; Background = Brushes.White; UseLayoutRounding = true;
        var layout = new DockPanel { LastChildFill = true };
        Content = layout;
        void Attach(UIElement child, Dock where) { DockPanel.SetDock(child, where); layout.Children.Add(child); }
        var bottom = new DockPanel { LastChildFill = true, Height = 34, Margin = new Thickness(16, 0, 10, 0) };
        void Bottom(UIElement e, Dock dock) { DockPanel.SetDock(e, dock); bottom.Children.Add(e); }
        Bottom(sizeInfo, Dock.Left); Bottom(Divider(), Dock.Left);
        Bottom(Btn("适合窗口", () => Run("fit")), Dock.Right);
        Bottom(Btn("＋", () => Run("+"), "放大"), Dock.Right);
        zoomInfo.Width = 57; zoomInfo.TextAlignment = TextAlignment.Center; zoomInfo.Foreground = Dark;
        Bottom(zoomInfo, Dock.Right); Bottom(Btn("－", () => Run("-"), "缩小"), Dock.Right);
        extra.Margin = new Thickness(0, 0, 10, 0);
        Bottom(extra, Dock.Right);
        status.Margin = new Thickness(0, 0, 10, 0); bottom.Children.Add(status);
        Attach(new Border { Child = bottom, BorderBrush = Edge, BorderThickness = new Thickness(0, 1, 0, 0) }, Dock.Bottom);

        var tray = new UniformGrid { Columns = 2, Margin = new Thickness(7, 9, 7, 9), VerticalAlignment = VerticalAlignment.Top, MaxHeight = 552 };
        foreach (var t in tools)
        {
            var icon = Icon(t.icon, Muted);
            var label = Label(t.title, 11.5, Muted);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new Thickness(0, 4, 0, 0);
            var stack = new StackPanel { Children = { icon, new Viewbox{Child=label, StretchDirection=StretchDirection.DownOnly, MaxWidth=45, HorizontalAlignment=HorizontalAlignment.Center} } };
            var b = Btn(stack, () => PickTool(t.id), t.tip);
            b.Width = 47; b.Height = 53; b.Padding = new Thickness(0); b.BorderThickness = new Thickness(0);
            b.Margin = new Thickness(1.5); b.Background = Brushes.Transparent;
            tray.Children.Add(b);
            rail[t.id] = (b, icon, label);
        }
        var left = railHost = new ScrollViewer { Content = tray, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = HorizontalAlignment.Center, Width = 132 };
        Attach(new Border { Child = left, BorderBrush = Edge, BorderThickness = new Thickness(0, 0, 1, 0) }, Dock.Left);
        var top = new WrapPanel { Margin = new Thickness(12, 6, 6, 6) };
        void Top(params UIElement[] items) { foreach (var i in items) top.Children.Add(i); }
        modeLabel.FontWeight = FontWeights.SemiBold; modeLabel.MinWidth = 42;
        Top(modeLabel, Divider());
        Top(colorsRow);RefreshSwatches();
        Loaded+=(_,_)=>RefreshSwatches();
        var custom = Btn(inkChip, ChooseColor, "自选颜色"); custom.Padding = new Thickness(4);
        Top(custom, Divider());
        strokeBox.ItemsSource = new[] { 1, 2, 3, 4, 5, 6, 8, 10, 12, 16, 20, 24, 32, 48, 64 };
        strokeBox.SelectedItem = (int)line;
        strokeBox.SelectionChanged += (_, _) => { if (!syncing && strokeBox.SelectedItem is int n) { line = n; if (Active is { } m) Edit(m with { Line = n }); } };
        fontBox.ItemsSource = new[] { 8, 10, 12, 14, 16, 18, 20, 22, 24, 26, 28, 32, 36, 40, 48, 56, 64, 72, 96, 120, 160, 200 };
        fontBox.SelectedItem = (int)font;
        fontBox.SelectionChanged += (_, _) => { if (!syncing && fontBox.SelectedItem is int n) { font = n; if (Active is { } m) Edit(Relayout(m with { Size = n })); } };
        solidBox.Click += (_, _) => { if (!syncing) { filled = solidBox.IsChecked == true; if (Active is { } m) Edit(m with { Solid = filled }); } };
        alphaBar.ValueChanged += (_, _) => { if (!syncing) { alpha = alphaBar.Value; if (Active is { } m) { if (!alphaBar.IsMouseCaptureWithin || !alphaSaved) SavePoint(); alphaSaved = true; marks[picked] = m with { Alpha = alpha }; Notify(); } } };
        alphaBar.LostMouseCapture += (_, _) => alphaSaved = false;
        Top(Label("线宽  ", 12), strokeBox, Label("   字号  ", 12), fontBox, solidBox, Divider(), Label("不透明度  ", 12), alphaBar,Btn("样式…",StylePanel,"线条、文字、编号和阴影"));
        Attach(new Border { Child = new Viewbox{Child=top,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Left}, BorderBrush = Edge, BorderThickness = new Thickness(0, 0, 0, 1) }, Dock.Top);
        SetInk(ink);
        scroll.Background = Brush("#E8EDF2");
        var paper = new Border { Child = WithGrips(), Margin = new Thickness(32), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0), BorderBrush = Brush("#CCD4DD") };
        scroll.Content = paper;
        layout.Children.Add(scroll);
    }
    private bool alphaSaved;
    private void SetInk(string hex)
    {
        ink = hex;
        foreach (var pair in chips) pair.Value.BorderBrush = pair.Key == ink ? Brush(ink == "#FFFFFF" ? "#647186" : ink) : Brushes.Transparent;
        inkChip.Background = Brush(ink);
        if (!syncing && Active is { } m) {
            var next=m with{Ink=ink};
            if(m.Style.SeparateColors){
                // Change the visible swatch. Primary ink alone is unused by some
                // objects with independently selected stroke, fill and text colors.
                next.Style=m.Kind switch{
                    "rect" or "ellipse" or "polygon"=>m.Style with{Border=ink},
                    "step"=>m.Style with{Background=ink},
                    "text" or "curved" or "callout" or "boxtext" or "ovaltext"=>m.Style with{Fore=ink},
                    _=>m.Style
                };
                look=next.Style;
            }
            Edit(next);
        }
    }
    private void ChooseColor()
    {
        var c = ((SolidColorBrush)Brush(ink)).Color;
        using var dialog = new System.Windows.Forms.ColorDialog { Color = System.Drawing.Color.FromArgb(c.R, c.G, c.B), FullOpen = true };
        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK) SetInk($"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
    }
    private string normalInk = "#EA4946", highlighterInk = "#F6D339";
    private void PickTool(string name)
    {
        if (name == "more")
        {
            var m = new ContextMenu();
            foreach (var t in overflow) Item(m, t.title, () => Run(t.id));
            m.PlacementTarget = rail["more"].button; m.Placement = PlacementMode.Right; m.IsOpen = true;
            return;
        }
        Cancel();
        ClearPick();
        if (name != tool)
        {
            if (tool == "highlight") { highlighterInk = ink; SetInk(normalInk); }
            else if (name == "highlight") { normalInk = ink; SetInk(highlighterInk); }
        }
        tool = name;
        scroll.IsManipulationEnabled=name is not ("move" or "pan");
        clonePoint = null;
        string key = rail.ContainsKey(name) ? name : "more";
        foreach (var row in rail)
        {
            bool current = key == row.Key;
            row.Value.label.Foreground = row.Value.icon.Stroke = current ? Accent : Muted;
            row.Value.button.Background = current ? Tint : Brushes.Transparent;
            row.Value.label.FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal;
        }
        view.Cursor = name switch { "pan"=>Cursors.Hand,"move" => Cursors.Arrow, "text" or "callout" or "curved" => Cursors.IBeam, _ => Cursors.Cross };
        foreach (var t in tools) if (t.id == name) { modeLabel.Text = t.title; status.Text = HintText(t.tip); break; }
        foreach (var t in overflow) if (t.id == name) { modeLabel.Text = t.title; status.Text = t.title + "  ·  在画布上操作，Esc 返回选择"; break; }
        if(name is "blur" or "mosaic"){
            foreach(int amount in new[]{25,50,75}){
                extra.Children.Add(Btn(amount+"%",()=>MaskAmount(amount)));
            }
        }
        if (name == "clone") {cloneImage=null;status.Text = "先单击采样，再拖动仿制。Ctrl + 单击重新采样";extra.Children.Add(Btn("源图与笔刷…",CloneSettings));}
        if (name == "polygon"||name=="selectpoly") status.Text = "逐点单击绘制，双击完成，Esc 取消";
        if(name.StartsWith("select",StringComparison.Ordinal)){
            modeLabel.Text=name switch {"selectoval"=>"椭圆选区","selectround"=>"圆角选区","selectpoly"=>"多边形选区",_=>"矩形选区"};
            if(name!="selectpoly")status.Text="拖动框选，按 Shift 保持正方形，拖动手柄调整选区";
        }
        if (name == "step") extra.Children.Add(Btn($"从 {serial} 开始", () => { var s = Input("起始编号", "0 – 999", serial.ToString()); if (int.TryParse(s, out var n)) { serial = Math.Clamp(n, 0, 999); PickTool("step"); } }));
        if (name == "fill") status.Text = "单击目标颜色，线宽决定颜色容差";
        if (name == "transparent"){ status.Text = $"单击要移除的颜色，容差 {alphaThreshold}";extra.Children.Add(Btn("透明选项…",TransparencyDialog)); }
        if (name is "text" or "curved" or "callout" or "boxtext" or "ovaltext") extra.Children.Add(Btn("字体…", ChooseFont));
        view.Focus();
    }
    private void ClearPick()
    {
        area = Rect.Empty; mask = null; picked = -1;groupSelection.Clear(); extra.Children.Clear(); view.InvalidateVisual();
    }
    private void SelectMark(int index)
    {
        ClearPick();
        picked = index;
        if (Active is not { } m) return;
        syncing = true;
        SetInk(!m.Style.SeparateColors?m.Ink:m.Kind switch{
            "rect" or "ellipse" or "polygon"=>m.Style.Border,
            "step"=>m.Style.Background,
            "text" or "curved" or "callout" or "boxtext" or "ovaltext"=>m.Style.Fore,
            _=>m.Ink
        });
        line = m.Line; font = m.Size; filled = m.Solid; alpha = m.Alpha; family = m.Font; bold = m.Bold;look=m.Style;
        strokeBox.SelectedItem = (int)line; SetFontField();
        solidBox.IsChecked = filled; alphaBar.Value = alpha;
        syncing = false;
        if (m.Text.Length > 0) extra.Children.Add(Btn("编辑…", EditText));
        extra.Children.Add(Btn("删除", Remove));
        status.Text = "拖动移动，拖右下角缩放，方向键微调，右键查看更多";
    }
    private void SelectionTools()
    {
        extra.Children.Clear();
        if (!HasSelection) return;
        extra.Children.Add(Btn("裁切", () => Run("crop")));
        extra.Children.Add(Btn("复制", () => Run("copy")));
        extra.Children.Add(Btn("反选", () => Run("inverse")));
        status.Text = $"已选 {Math.Ceiling(area.Width):N0} × {Math.Ceiling(area.Height):N0} px   ·   Enter 裁切   /   右键查看更多";
        view.InvalidateVisual();
    }
}


