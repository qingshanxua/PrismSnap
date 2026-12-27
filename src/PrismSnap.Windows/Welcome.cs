using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static PrismSnap.Kit;

namespace PrismSnap;
internal sealed partial class Desk
{
    internal static BitmapSource Vista() => Images.Draw(800, 410, d =>
    {
        void Path(string path, string color) => d.DrawGeometry(B(color), null, Geometry.Parse(path));
        void LineArt(string path, string color, double weight) => d.DrawGeometry(null, new Pen(B(color), weight) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Geometry.Parse(path));
        void Dot(int x, int y, int r, string color) => d.DrawEllipse(B(color), null, new Point(x, y), r, r);
        Dot(451, 234, 204, "#CBDCD5"); Dot(451, 234, 202, "#E1EFEA"); Dot(451, 234, 165, "#CBDFD7");
        for (int i = 0; i < 6; i++) for (int j = 0; j < 7; j++) Dot(58 + i * 17, 226 + j * 17, 3, "#AED1C3");
        d.PushTransform(new RotateTransform(9, 450, 213));
        d.DrawRoundedRectangle(B("#90BDAF"), null, new Rect(244, 87, 440, 278), 20, 20);
        d.Pop();
        d.PushTransform(new RotateTransform(-6, 400, 214));
        d.DrawRoundedRectangle(B("#688F87"), null, new Rect(157, 74, 465, 286), 18, 18);
        d.DrawRoundedRectangle(Brushes.White, null, new Rect(157, 66, 465, 286), 18, 18);
        d.PushClip(new RectangleGeometry(new Rect(172, 81, 435, 256), 9, 9));
        d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(122, 198, 199), Color.FromRgb(233, 239, 211), 90), null, new Rect(172, 81, 435, 256));
        Dot(461, 159, 47, "#FFDB8E"); Dot(461, 159, 34, "#FFE9B5");
        Path("M160 220 L230 172 287 197 343 137 410 211 446 186 541 244 632 194 V360 H160Z", "#85B8A2");
        Path("M160 258 L236 206 300 246 352 207 394 228 490 190 522 210 625 149 V360 H160Z", "#418D80");
        Path("M160 240 Q247 211 354 275 Q440 313 635 215 V355 H160Z", "#195E5C");
        Path("M160 306 Q287 243 417 302 Q550 331 656 261 V358 H160Z", "#123F47");
        Path("M514 229 L473 242 496 250 434 269 477 280 422 292 480 293 522 278 469 269 520 250 492 242Z", "#C8EAD8");
        d.Pop();
        LineArt("M222,130 V108 H247 M536,108 H558 V130 M558,288 V310 H536 M247,310 H222 V288", "#FFFFFF", 5);
        d.Pop();
        d.PushTransform(new RotateTransform(35, 607, 237));
        d.DrawRoundedRectangle(B("#F8BA64"), null, new Rect(581, 82, 48, 215), 9, 9);
        Path("M581,130 H629 V296 H581Z", "#F5AB54"); Path("M588,130 H600 V295 H588Z", "#FFD68C");
        Path("M581,297 L605,350 629,297Z", "#FFE4C4"); Path("M595,328 L605,350 615,328Z", "#1E3543");
        Path("M581,113 H629 V132 H581Z", "#FCF9ED"); d.Pop();
        Path("M663,35 L670,57 692,64 670,71 663,93 656,71 634,64 656,57Z", "#207D6D");
        Dot(99, 100, 11, "#FFB35F"); Dot(713, 258, 7, "#459987");
    });
    UIElement Home()
    {
        var frame = new StackPanel { MaxWidth = 940, Margin = new Thickness(36, 27, 36, 30) };
        var hero = new Grid { Height = 209, ClipToBounds = true };
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.12, GridUnitType.Star) });
        hero.ColumnDefinitions.Add(new ColumnDefinition());
        var art = new Image { Source = Vista(), Stretch = Stretch.Uniform, Margin = new Thickness(0, 6, 10, 0), VerticalAlignment = VerticalAlignment.Bottom };
        Grid.SetColumn(art, 1); hero.Children.Add(art);
        var start = Btn(Label("rect", "区域截图", "White", 20), () => app.EditorCapture(), "primary");
        var hk = "Q";start.Name="WelcomeCapture";
        var key = T(hk.Replace("+", " + "), 12, Teal, true);
        var panel = Col(T("截取屏幕，标注重点", 27, "#133D39", true), T("拖入图片或工程文件，随时继续编辑。", 14, "#496D68").Space(0, 9),
            Row(start, key.Space(16)).Space(0, 23));
        panel.VerticalAlignment = VerticalAlignment.Center;
        hero.Children.Add(panel.Space(32));
        frame.Children.Add(Box(hero, "#E1EFEA", 17, 0, false));
        var cards = new UniformGrid { Rows = 1, Columns = 4, Margin = new Thickness(-6, 15, -6, 0) };
        void Card(string icon, string text, string hint, Action go, string fg = Teal, string bg = "#E2F3EE")
        {
            var face = Row(Box(Glyph(icon, 21, fg), bg, 10, 10, false), Col(T(text, 14, Ink, true), T(hint, 12, Muted).Space(0, 4)).Space(11));
            var item = Btn(new Viewbox { Child = face, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left }, go, "card");
            item.Margin = new Thickness(6, 0, 6, 0); item.Padding = new Thickness(15, 16, 12, 16); item.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            cards.Children.Add(item);
        }
        Card("folder", "打开图片", "Ctrl + O", OpenFiles);
        Card("paste", "从剪贴板新建", "Ctrl + V", () => Paste(), "#3C6CA5", "#E4EFFB");
        Card("new", "新建画布", "Ctrl + N", New, "#8B642B", "#FCF0D9");
        Card("rec", "录制屏幕", "录屏与声音", () => app.Start("rec"), "#B84B45", "#FCE9E6");
        frame.Children.Add(cards);
        var recent = P.Recent.Where(File.Exists).Take(5).ToList();
        var heading = new DockPanel();
        var open = Btn("打开保存目录  ↗", app.OpenFolder); DockPanel.SetDock(open, Dock.Right); heading.Children.Add(open);
        heading.Children.Add(T("最近打开", 16, Ink, true));
        frame.Children.Add(heading.Space(1, 25, 0, 10));
        var list = Col();
        if (recent.Count == 0)
        {
            var msg = Col(Glyph("folder", 31, "#7C979B"), T("这里会显示最近打开和保存的图片", 13, Muted).Space(0, 8));
            msg.HorizontalAlignment = HorizontalAlignment.Center;
            list.Children.Add(msg.Space(0, 28, 0, 28));
        }
        foreach (string path in recent)
        {
            var line = new DockPanel();
            var info = new FileInfo(path);
            var time = T(info.LastWriteTime.ToString("yyyy-MM-dd   HH:mm"), 12, Muted);
            DockPanel.SetDock(time, Dock.Right); line.Children.Add(time);
            line.Children.Add(Glyph("edit", 19, Teal).Space(0, 0, 14));
            var name = UiLanguage.Preserve(T(info.Name, 13, Ink, true)); name.TextTrimming = TextTrimming.CharacterEllipsis;
            var file = UiLanguage.Preserve(T(info.DirectoryName ?? "", 11.5, Muted)); file.TextTrimming = TextTrimming.CharacterEllipsis;
            line.Children.Add(Col(name, file.Space(0, 2)));
            var b = Btn(line, () => OpenPaths(new[] { path }), "flat", path); b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            list.Children.Add(b);
        }
        frame.Children.Add(Box(list, "White", 11, 7));
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = frame };
        return scroll;
    }
    internal void Batch(int initial = 0)
    {
        var inputs=initial==6?Array.Empty<PageSource>():Group.Select(x=>new PageSource(x.Title,x.Editor.Duplicate())).ToArray();
        new PageStudio(this,app,inputs,initial).ShowDialog();
    }
}

