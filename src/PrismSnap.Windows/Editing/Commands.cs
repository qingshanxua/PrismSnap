using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace PrismSnap;

public partial class Artboard
{
    public void Run(string command)
    {
        Guard(() =>
        {
            switch (command)
            {
                case "undo":
                    if ((tool is "polygon" or "selectpoly" or "polyline") && draft?.Path is { Count: > 0 } path)
                    {
                        path.RemoveAt(path.Count - 1);
                        if (path.Count == 0) draft = null;
                        view.InvalidateVisual(); break;
                    }
                    Undo(past, future); break;
                case "redo": Undo(future, past); break;
                case "100": SetZoom(1/ScreenScale); break;
                case "fit": auto = true; Fit(); break;
                case "+": SetZoom(zoom * 1.25); break;
                case "-": SetZoom(zoom * .8); break;
                case "select": PickTool("move"); area = Page; SelectionTools(); break;
                case "delete": if (HasSelection) ClearArea(false); else Remove(); break;
                case "cut": if(HasSelection){CopyPixelsToClipboard(); ClearArea(false);} else if(Active!=null){CopyMark();Remove();} break;
                case "eraseink": ClearArea(true); break;
                case "inverse": InvertArea(); break;
                case "numbers": AreaDialog(); break;
                case "fitwidth": SetZoom(Math.Max(1,scroll.ActualWidth - 66)/W);break;
                case "zoomarea": ZoomArea(); break;
                case "selectrect": case "selectoval": case "selectround": case "selectpoly": PickTool(command); break;
                case "insertrow": case "insertcol": case "removerow": case "removecol": StripDialog(command);break;
                case "reduce": PaletteDialog();break;
                case "sepia": case "sketch": case "oil": case "enhance": case "mono": FilterSelection(b=>Stylize(b,command));break;
                case "details": case "soften": case "illumination": case "spotsettings": TuneDialog(command);break;
                case "alphaoptions": TransparencyDialog();break;
                case "clonesettings":CloneSettings();break;
                case "extend": ExtendDialog();break;
                case "style":StylePanel();break;
                case "swatches":PresetInk();break;
                case "copy":
                    if(Active!=null) CopyMark(); else CopyPixelsToClipboard(); break;
                case "paste":
                    if(PasteMark())break;
                    if (Images.Paste() is { } b) PasteImage(b);
                    else if (Images.HasText())
                    {
                        PickTool("move");
                        var mark = Relayout(StartMark(new Point(10, 10)) with { Kind = "text", Text = Images.TextData() });
                        Add(mark); SelectMark(marks.Count - 1);
                    }
                    else status.Text = "剪贴板内没有图片或文字";
                    break;
                case "image": ImageLayer(false); break;
                case "crop":
                    if (HasSelection)
                    {
                        var cut = SelectionOrAll();
                        Replace(cut); PickTool("move");
                    }
                    else PickTool("crop");
                    break;
                case "resize": case "canvas": SizeDialog(command == "canvas"); break;
                case "rotate": case "rotateleft": case "flip": case "flipv": Replace(Transform(Render(), command)); break;
                case "sharpen": FilterSelection(Sharpen); break;
                case "color": ColorsDialog(); break;
                case "gray": FilterSelection(b=>Correct(b, 0, 0, -100, 1)); break;
                case "invert": FilterSelection(b=>Correct(b, 0, 0, 0, 1, true)); break;
                case "shadow": case "frame": case "tear": case "fade": EdgeEffect(command); break;
                case "angle": case "reflection": case "edge": FinishDialog(command); break;
                case "caption": Caption(); break;
                case "stamp": Stamp(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")); break;
                case "watermark": Watermark(); break;
                case "blur":
                case "spotlight":
                case "mosaic":
                    if (HasSelection) LocalFilter(command, Selected);
                    else PickTool(command);
                    break;
                case "stats": Statistics(); break;
                case "flatten": if (marks.Count > 0) Replace(Render()); break;
                default:
                    if(command.StartsWith("zoom.",StringComparison.Ordinal)&&int.TryParse(command[5..],out int percent)){SetZoom(percent/100d/ScreenScale);break;}
                    if (rail.ContainsKey(command) || overflow.Any(o => o.id == command)) PickTool(command);
                    else throw new ArgumentException("未知编辑命令 " + command);
                    break;
            }
        });
    }
    private static Window Sheet(string title, Panel contents, Window? owner, double width = 416)
    {
        contents.Margin = new Thickness(22, 16, 22, 20);
        var heading = Label(title, 18, Dark); heading.FontWeight = FontWeights.SemiBold;
        heading.Margin = new Thickness(0, 0, 0, 14); contents.Children.Insert(0, heading);
        var w = new Window
        {
            Title = title + "   ·   棱镜截图",
            Width = width,
            SizeToContent = SizeToContent.Height,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
            Background = Brushes.White,
            Foreground = Dark,
            Content = contents,
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        };
        if(App.Testing){w.Opacity=0;w.ShowActivated=false;}
        if (owner?.IsVisible==true) w.Owner = owner;
        return w;
    }
    private static void Buttons(Window sheet, Panel contents, string confirm = "确定", Func<bool>? valid = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var cancel = Btn("取消", () => sheet.DialogResult = false);
        cancel.IsCancel = true; cancel.MinWidth = 78; cancel.Height = 34;
        var ok = Btn(confirm, () => { if (valid?.Invoke() != false) sheet.DialogResult = true; });
        ok.IsDefault = true; ok.Tag = "primary"; ok.MinWidth = 87; ok.Height = 34;
        row.Children.Add(cancel); row.Children.Add(ok); contents.Children.Add(row);
        sheet.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { e.Handled = true; if (valid?.Invoke() != false) sheet.DialogResult = true; } };
    }
    private string? Input(string title, string hint, string initial, bool multiline = false)
    {
        var p = new StackPanel();
        var sheet = Sheet(title, p, Window.GetWindow(this));
        p.Children.Add(Label(hint));
        var edit = new TextBox
        {
            Text = initial,
            AcceptsReturn = multiline,
            Margin = new Thickness(0, 8, 0, 0),
            MinHeight = multiline ? 118 : 34,
            MaxLength = multiline ? 16384 : 512,
            TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center,
            MaxHeight = 210,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        p.Children.Add(edit);
        Buttons(sheet, p);
        sheet.Loaded += (_, _) => { edit.Focus(); edit.SelectAll(); };
        return sheet.ShowDialog() == true ? edit.Text : null;
    }
    private string? Emoji()
    {
        var p = new StackPanel();
        var sheet = Sheet("表情与符号", p, Window.GetWindow(this), 420);
        var grid = new UniformGrid { Columns = 7 };
        string? result = null;
        foreach (string t in "😀 🙂 😂 😍 😅 🤔 😮 😭 😎 😡 😊 😴 🤩 🤗 👍 👎 👆 👇 👏 👌 🙌 ✅ ❌ ⚠ ❗ 💡 🔥 🎯 ❤ ★ ➜ ➤ ✎ ✓ ✕".Split(' '))
        {
            var item = Btn(t, () => { result = t; sheet.DialogResult = true; });
            item.FontSize = 24; item.Height = 42; item.FontFamily = new FontFamily("Segoe UI Emoji"); item.Padding = new Thickness(1); grid.Children.Add(item);
        }
        p.Children.Add(grid);
        var own = new TextBox { Margin = new Thickness(0, 10, 0, 0), ToolTip = "也可键入任意符号", MaxLength = 64 };
        p.Children.Add(own);
        Buttons(sheet, p, "插入");
        return sheet.ShowDialog() == true ? result ?? own.Text : null;
    }
    private void ChooseFont()
    {
        var panel = new StackPanel();
        var window = Sheet("设置字体", panel, Window.GetWindow(this));
        var type = new ComboBox
        {
            ItemsSource = Fonts.SystemFontFamilies.Select(f => f.Source).Where(n => n.IndexOfAny(new[] { ':', '/', '\\', '#', ',' }) < 0).OrderBy(n => n).ToList(),
            SelectedItem = family,
            Height = 35,
            MaxDropDownHeight = 240
        };
        var weight = new CheckBox { Content = "加粗", IsChecked = bold };
        var size = new TextBox { Text = font.ToString("0"), Width = 82 };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 8), Children = { Label("字号   "), size, Label("  px         "), weight } };
        var preview = Label("棱镜截图   PrismSnap   0123", 20, Dark);
        void Refresh()
        {
            if (type.SelectedItem is string face) preview.FontFamily = new FontFamily(face);
            preview.FontWeight = weight.IsChecked == true ? FontWeights.SemiBold : FontWeights.Normal;
        }
        type.SelectionChanged += (_, _) => Refresh(); weight.Click += (_, _) => Refresh(); Refresh();
        panel.Children.Add(type); panel.Children.Add(row); panel.Children.Add(preview);
        Buttons(window, panel);
        if (window.ShowDialog() != true) return;
        bold = weight.IsChecked == true; family = type.SelectedItem as string ?? family;
        if (int.TryParse(size.Text, out int px)) font = Math.Clamp(px, 1, 500);
        syncing = true;
        SetFontField();
        syncing = false;
        if (Active is { } m) Edit(Relayout(m with { Size = font, Font = family, Bold = bold }));
    }
    private void SetFontField()
    {
        int size = (int)font;
        var options = (int[])fontBox.ItemsSource;
        if (Array.IndexOf(options, size) < 0) fontBox.ItemsSource = options.Append(size).OrderBy(i => i).ToArray();
        fontBox.SelectedItem = size;
    }
    private void SizeDialog(bool canvas)
    {
        if(Dimensions.Show(Window.GetWindow(this),Render(),canvas) is {} output) Replace(output,true);
    }
    private void ColorsDialog()=>TuneDialog("color");
    private void Caption()
    {
        var text = Input("图片说明", "在图片底部添加说明文字", "", true);
        if (string.IsNullOrWhiteSpace(text)) return;
        var t = Type(new Mark { Text = text, Font = family, Size = font, Bold = bold }, Dark);
        int width = Math.Max(W, 80);
        t.MaxTextWidth = width - 24;
        t.TextAlignment = TextAlignment.Center;
        int height = H + (int)Math.Ceiling(t.Height) + 26;
        var b = Render();
        Replace(Raster(width, height, dc =>
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            dc.DrawImage(b, new Rect((width - W) / 2, 0, W, H));
            dc.DrawText(t, new Point(12, H + 12));
        }));
    }
    private void Stamp(string text, bool watermark = false)
    {
        var m = Relayout(new Mark { Kind = "text", Ink = watermark ? ink : "#1D2A39", Text = text, Alpha = watermark ? .42 : .86, Solid = !watermark, Size = font, Font = family, Bold = bold });
        if (m.Box.Width > W) m = Relayout(m with { Size = Math.Clamp(font * W / (m.Box.Width + 18), 1, font) });
        PickTool("move");
        Add(m.Translate(new Vector(Math.Max(0, W - m.Box.Width - 12), Math.Max(0, H - m.Box.Height - 12))));
        SelectMark(marks.Count - 1);
    }
    private void Watermark()
    {
        var panel = new StackPanel();
        var window = Sheet("添加水印", panel, Window.GetWindow(this));
        panel.Children.Add(Label("文字水印"));
        var text = new TextBox { Margin = new Thickness(0, 7, 0, 10), MaxLength = 256 };
        panel.Children.Add(text);
        bool picture = false;
        var pick = Btn("选择图片作为水印…", () => { picture = true; window.DialogResult = true; });
        pick.HorizontalAlignment = HorizontalAlignment.Left; panel.Children.Add(pick);
        var tip = Label("插入后可拖动、调整大小和透明度", 12); tip.Margin = new Thickness(0, 10, 0, 0); panel.Children.Add(tip);
        Buttons(window, panel, "插入文字");
        window.Loaded += (_, _) => text.Focus();
        if (window.ShowDialog() != true) return;
        if (picture) ImageLayer(true);
        else if (!string.IsNullOrWhiteSpace(text.Text)) Stamp(text.Text, true);
    }
    private void ImageLayer(bool watermark)
    {
        var dialog = new OpenFileDialog { Title = watermark ? "选择水印" : "插入图片", Filter = "图像文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp|所有文件|*.*" };
        if (dialog.ShowDialog() != true) return;
        using var stream = File.OpenRead(dialog.FileName);
        var image = ReadImage(stream);
        if (!watermark) { PasteImage(image); return; }
        double f = Math.Min(1, Math.Min(.26 * W / image.PixelWidth, .26 * H / image.PixelHeight));
        var size = new Vector(image.PixelWidth * f, image.PixelHeight * f);
        Point bottomRight = new(W * .97, H * .97);
        PickTool("move");
        Add(new Mark { Kind = "image", A = bottomRight - size, B = bottomRight, Picture = image, Alpha = .48 });
        SelectMark(marks.Count - 1);
    }
}
