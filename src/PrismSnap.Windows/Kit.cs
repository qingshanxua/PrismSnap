using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace PrismSnap;
internal static class Kit
{
    public const string Teal = "#136F63", Ink = "#182B38", Muted = "#647987", Line = "#DFE7EB";
    public static Brush B(string color) => (SolidColorBrush)new BrushConverter().ConvertFromString(color)!;
    public static TextBlock T(string text, double size = 13, string color = Ink, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = B(color),
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
        VerticalAlignment = VerticalAlignment.Center
    };
    public static StackPanel Row(params UIElement[] children) => Stack(Orientation.Horizontal, children);
    public static StackPanel Col(params UIElement[] children) => Stack(Orientation.Vertical, children);
    static StackPanel Stack(Orientation d, UIElement[] children)
    {
        var s = new StackPanel { Orientation = d }; foreach (var child in children) s.Children.Add(child); return s;
    }
    public static A Space<A>(this A c, double left, double top = 0, double right = 0, double bottom = 0) where A : FrameworkElement
    {
        c.Margin = new Thickness(left, top, right, bottom); return c;
    }
    public static Border Box(UIElement child, string color = "White", double radius = 10, double pad = 12, bool border = true) => new()
    {
        Background = B(color),
        CornerRadius = new CornerRadius(radius),
        Padding = new Thickness(pad),
        Child = child,
        BorderBrush = B(Line),
        BorderThickness = new Thickness(border ? 1 : 0)
    };
    public static Button Btn(object label, Action hit, string tag = "flat", string? tip = null)
    {
        var b = new Button { Content = label, Tag = tag, ToolTip = tip };
        if (tag == "flat") b.Padding = new Thickness(9, 6, 9, 6);
        b.Click += (_, _) => hit();
        if (tip != null) { ToolTipService.SetInitialShowDelay(b, 350); System.Windows.Automation.AutomationProperties.SetName(b, tip); }
        return b;
    }
    public static Border Rule(double high = 24) => new() { Width = 1, Height = high, Background = B(Line), Margin = new Thickness(6, 0, 6, 0) };
    public static MenuItem Item(string name, Action hit, string key = "", bool active = false)
    {
        var m = new MenuItem { Header = name, InputGestureText = key, IsChecked = active };
        m.Click += (_, _) => hit(); return m;
    }
    internal static Action<FrameworkElement,object[]>? ObserveMenu {get;set;}
    public static void Popup(FrameworkElement b, params object[] entries)
    {
        if(ObserveMenu is {} observe){observe(b,entries);return;}
        var menu = new ContextMenu { PlacementTarget = b, Placement = PlacementMode.Bottom, VerticalOffset = 4 };
        foreach (var it in entries) menu.Items.Add(it is string ? new Separator() : it);
        menu.IsOpen = true;
    }
    public static Button Dropdown(object title, Func<object[]> entries, string tag = "flat", string? tip = null)
    {
        Button? b = null; b = Btn(title, () => Popup(b!, entries()), tag, tip); return b;
    }
    public static Window Dialog(Window? owner, string title, double width, UIElement content)
    {
        Window w = new()
        {
            Title = title + "   ·   棱镜截图",
            Width = width,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = owner?.IsVisible == true ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            Background = B("#F6F9FA"),
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
            FontSize = 14,
            Content = content,
            ShowInTaskbar = owner?.IsVisible != true
        };
        if (App.Testing) { w.ShowActivated = false; w.Opacity = 0; }
        if (owner?.IsVisible == true) w.Owner = owner;
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };
        return w;
    }
    public static string? Input(Window? parent, string caption, string desc, string seed)
    {
        var tb = new TextBox { Text = seed, MinWidth = 240 };
        var stack = Col(T(desc, 14, Ink, true).Space(0, 0, 0, 13), tb).Space(24, 22, 24, 22);
        var w = Dialog(parent, caption, 406, stack);
        var ok = Btn("确定", () => w.DialogResult = true, "primary"); ok.IsDefault = true;
        var r = Row(Btn("取消", w.Close).Space(0, 0, 10), ok); r.HorizontalAlignment = HorizontalAlignment.Right;
        stack.Children.Add(r.Space(0, 20)); w.Loaded += (_, _) => { tb.Focus(); tb.SelectAll(); };
        return w.ShowDialog() == true ? tb.Text.Trim() : null;
    }
    public static void Warn(string s) { if(App.Testing)throw new InvalidOperationException(s);MessageBox.Show(s, "棱镜截图", MessageBoxButton.OK, MessageBoxImage.Information); }
    public static FrameworkElement Glyph(string name, double size = 19, string color = Ink)
    {
        string path = name switch
        {
            "rect" => "M3,8 V4 H8 M16,4 H21 V8 M21,16 V20 H16 M8,20 H3 V16 M3,11.5 V12.5 M21,11.5 V12.5 M11.5,4 H12.5 M11.5,20 H12.5",
            "full" => "M3,5 Q3,4 4,4 H20 Q21,4 21,5 V16 Q21,17 20,17 H4 Q3,17 3,16Z M12,17 V21 M8,21 H16",
            "workarea" => "M3,5 H21 V19 H3Z M3,15 H21 M6,17 H8 M11,17 H13 M16,17 H18",
            "monitor" => "M3,8 V4 H8 M16,4 H21 V8 M21,16 V20 H16 M8,20 H3 V16 M9,12 H15 M12,9 V15",
            "window" => "M3,6 Q3,4 5,4 H19 Q21,4 21,6 V18 Q21,20 19,20 H5 Q3,20 3,18 Z M3,9 H21 M7,6.5 H7.3",
            "active" => "M4,4 H20 V20 H4 Z M4,8 H20 M7,6 H7.2 M10,11 V18 L12,15 H16 Z",
            "last" => "M4,12 A8,8 0 1 1 6,18 M4,6 V12 H9 M12,8 V12 L15,14",
            "interval" => "M5,13 A7,7 0 1 1 19,13 A7,7 0 1 1 5,13 M12,2 V5 M9,2 H15 M12,9 V13 L15,15 M19,5 L21,7",
            "video" => "M3,4 H21 V20 H3 Z M7,4 V20 M17,4 V20 M3,9 H7 M3,15 H7 M17,9 H21 M17,15 H21 M10,9 V15 L14,12 Z",
            "open" => "M3,18 V5 H10 L13,8 H20 V10 M3,20 L6,11 H22 L19,20 Z",
            "lastfolder" => "M11,19 H3 V5 H10 L13,8 H21 V10 M3,10 H10 M13,17 A4.5,4.5 0 1 1 22,17 A4.5,4.5 0 1 1 13,17 M17.5,14.8 V17 L19,18",
            "picker" => "M8,7 L17,16 M12,11 L18,5 Q21,2 22,5 Q23,6 21,8 L15,14 M10,10 L4,16 V18 L2,21 L5,20 H7 L13,14",
            "ruler" => "M2,15 L15,2 L22,9 L9,22 Z M6,11 L9,14 M9,8 L11,10 M12,5 L15,8",
            "angle" => "M20,19 H2 L15,4 M9,11 A11,10 0 0 1 13,19 M6,15 L9,16 M16,13 L18,12 M16,8 L18,6",
            "magnifier" => "M3,10 A7,7 0 1 1 17,10 A7,7 0 1 1 3,10 M15,15 L21,21 M7,10 H13 M10,7 V13",
            "crosshair" => "M4,12 A8,8 0 1 1 20,12 A8,8 0 1 1 4,12 M2,12 H8 M16,12 H22 M12,2 V8 M12,16 V22 M11.8,12 H12.2",
            "focus" => "M2,12 Q12,-1 22,12 Q12,25 2,12Z M8.7,12 A3.3,3.3 0 1 0 15.3,12 A3.3,3.3 0 1 0 8.7,12",
            "scan" => "M5,12 L8,3 H18 L20,9 M5,13 H19 Q21,13 21,15 V19 Q21,20 19,20 H5 Q3,20 3,18 V15 Q3,13 5,13 Z M7,17 H12 M17,17 H17.3",
            "stitch" => "M2,6 H9 V18 H2 Z M15,6 H22 V18 H15 Z M12,4 V7 M12,11 V13 M12,17 V20",
            "pdf" => "M5,10 V3 H14 L19,8 V10 M14,3 V8 H19 M3,20 V13 H6 Q8,13 8,15 Q8,17 6,17 H3 M11,13 V20 H12 Q15,20 15,16.5 Q15,13 12,13 Z M18,20 V13 H22 M18,16 H21",
            "multi" => "M3,15 V5 Q3,3 5,3 H16 V7 M10,8 H20 Q21,8 21,9 V20 Q21,21 20,21 H9 Q8,21 8,20 V9 Q8,8 10,8 Z M9,12 H20",
            "scroll" => "M8,3 H4 V21 H8 M16,3 H20 V21 H16 M12,4 V20 M9,7 L12,4 15,7 M9,17 L12,20 15,17",
            "free" => "M9,18 C-2,15 2,5 12,4 C23,2 25,17 14,18 C10,18 8,16 8,14 C8,11 13,12 12,16 Q11,21 5,21",
            "fixed" => "M3,8 V3 H8 M16,3 H21 V8 M21,16 V21 H16 M8,21 H3 V16 M8,9 H16 V15 H8Z",
            "rec" => "M4,5 H14 Q16,5 16,7 V17 Q16,19 14,19 H4 Q2,19 2,17 V7 Q2,5 4,5 Z M16,10 L22,6 V18 L16,14",
            "ocr" => "M3,8 V4 H8 M16,4 H21 V8 M21,16 V20 H16 M8,20 H3 V16 M8,9 H16 M12,9 V16 M10,16 H14",
            "pin" => "M7,4 H17 M9,4 V10 L5,14 V15 H19 V14 L15,10 V4 M12,15 V21",
            "tools" => "M3,4 H10 V11 H3Z M15,4 H21 V11 H15 Z M3,15 H10 V21 H3 Z M15,18 H21 M18,15 V21",
            "editor" or "edit" => "M14,4 H5 Q3,4 3,6 V19 Q3,21 5,21 H18 Q20,21 20,19 V12 M10,14 L11,11 19,3 22,6 14,14 10,15Z",
            "folder" => "M2,9 V6 Q2,4 4,4 H9 L12,7 H20 Q22,7 22,9 V18 Q22,20 20,20 H4 Q2,20 2,18 Z M3,10 H21",
            "paste" => "M8,5 H5 V21 H19 V5 H16 M9,3 H15 V7 H9 Z M9,12 H15 M9,16 H13",
            "copy" => "M8,7 H19 Q21,7 21,9 V19 Q21,21 19,21 H10 Q8,21 8,19 Z M4,16 H3 V3 H16 V4",
            "save" => "M3,4 H16 L21,9 V20 H3Z M8,4 V10 H15 V4 M8,20 V15 H16 V20",
            "down" => "M6,10 L12,16 18,10",
            "close" => "M6,6 L18,18 M18,6 L6,18",
            "min" => "M5,12 H19",
            "undo" => "M4,11 H15 C23,11 23,20 15,20 H12 M9,6 L4,11 9,16",
            "redo" => "M20,11 H9 C1,11 1,20 9,20 H12 M15,6 L20,11 15,16",
            "new" => "M12,4 V20 M4,12 H20",
            "crop" => "M6 3 V17 Q6 18 7 18 H21 M3 6 H17 Q18 6 18 7 V21 M10 14 L21 3",
            "resize"=>"M3 8 V3 H8 M21 16 V21 H16 M3 3 L10 10 M14 14 L21 21 M17 3 H21 V7 M3 17 V21 H7",
            "rotate"=>"M3 10 A9 9 0 1 1 4 17 M3 4 V10 H9 M10 8 H16 V16 H10Z",
            "color"=>"M12 3A9 9 0 1 1 11.99 3 M12 3 V21 M15 6 V18 M18 8 V16",
            "watermark"=>"M12 3 C9 8 5 11 5 15 A7 7 0 1 0 19 15 C19 11 15 8 12 3Z M9 15 Q9 18 12 18",
            "trim"=>"M3 6 L5 3 7 5 9 3 H20 V16 L17 20 14 17 11 20 8 17 5 20 3 17 Z M7 9 H16 M7 13 H13",
            "timer" => "M12,3 A9,9 0 1 1 11.99,3 M12,7 V12 L16,14",
            "settings" => "M3,7 H7 M11,7 H21 M3,17 H13 M17,17 H21 M7,7 A2,2 0 1 1 7,7.1 Z M13,17 A2,2 0 1 1 13,17.1 Z",
            _ => "M4,12 H4.4 M11.8,12 H12.2 M19.6,12 H20"
        };
        var p = new System.Windows.Shapes.Path { Data = Geometry.Parse(path), Stroke = B(color), StrokeThickness = name == "more" ? 3.1 : 1.75, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        var g = new Grid { Width = 24, Height = 24 }; g.Children.Add(p);
        return new Viewbox { Width = size, Height = size, Child = g, VerticalAlignment = VerticalAlignment.Center };
    }
    public static StackPanel Label(string icon, string caption, string color = Ink, double sz = 17) => Row(Glyph(icon, sz, color), T(caption, 13, color).Space(6));
    public static Image Logo(double h = 23) => new() { Width = h, Height = h, Source = App.Mark };
}

