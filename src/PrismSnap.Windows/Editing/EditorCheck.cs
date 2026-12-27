using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Collections.Generic;

namespace PrismSnap;

public static class EditorCheck
{
    /// <summary>Run on the WPF UI thread. Uses generated pixels only.</summary>
    public static string Run(string tempDir)
    {
        Directory.CreateDirectory(tempDir);
        Artboard.VerifyRegions(tempDir);
        return Artboard.RunDiagnostics(System.IO.Path.GetFullPath(tempDir) + System.IO.Path.DirectorySeparatorChar);
    }
}

public partial class Artboard
{
    static void SavePreview(BitmapSource image, string file)
    {
        using var stream = File.Create(file);
        var writer = new PngBitmapEncoder(); writer.Frames.Add(BitmapFrame.Create(PngSource.Exact(image))); writer.Save(stream);
    }
    static void AssertImage(bool test, string name)
    {
        if (!test) throw new Exception("FAIL " + name);

    }
    static BitmapSource SampleImage()
    {
        return Raster(960, 540, dc =>
        {
            dc.DrawRectangle(Brush("#EBF3F6"), null, new Rect(0, 0, 960, 540));
            dc.DrawRoundedRectangle(Brushes.White, null, new Rect(30, 30, 900, 480), 16, 16);
            dc.DrawText(Type(new Mark { Text = "访问量趋势  ·  示例", Size = 30 }, Dark), new Point(70, 65));
            dc.DrawText(Type(new Mark { Text = "最近 12 个月", Size = 20 }, Muted), new Point(740, 70));
            dc.DrawText(Type(new Mark { Text = "386,921", Size = 46 }, Accent), new Point(70, 135));
            for (int y = 230; y <= 440; y += 50) dc.DrawLine(new Pen(Edge, 1), new Point(70, y), new Point(880, y));
            var rnd = new Random(2026);
            for (int i = 0; i < 12; i++)
            {
                int h = 60 + rnd.Next(100) + 7 * i;
                dc.DrawRoundedRectangle(i == 8 ? Accent : Tint, null, new Rect(80 + 68 * i, 430 - h, 32, h), 5, 5);
                var label = Type(new Mark { Text = $"{i + 1}月", Size = 18, Bold = false }, Muted);
                dc.DrawText(label,new Point(96 + 68*i - label.Width/2,448));
            }
        });
    }
    static BitmapSource Screen(Artboard a, int w, int h)
    {
        a.Measure(new Size(w, h)); a.Arrange(new Rect(0, 0, w, h)); a.UpdateLayout();
        a.Fit(); a.UpdateLayout();
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); bmp.Render(a); bmp.Freeze(); return bmp;
    }
    internal static string RunDiagnostics(string stem)
    {
        VerifyCrop(stem);CheckAdjustments(stem);VerifyMarkDetails(stem);
        using var results=new StreamWriter(stem+"editor.tsv"){AutoFlush=true};
        void AssertImage(bool test,string name)
        {
            string id=name.Replace(' ','_');
            results.WriteLine($"edit.{id}\t{(test?"PASS":"FAIL")}\t{name}");
            Artboard.AssertImage(test,name);
        }
        var a = new Artboard(SampleImage()) { testing = true };

        var arrow = new Mark { Kind = "arrow", A = new Point(542, 115), B = new Point(637, 246) };
        a.Add(arrow);
        a.Add(new Mark { Kind = "rect", A = new Point(52, 130), B = new Point(276, 205) });
        a.Add(Relayout(new Mark { Kind = "callout", Text = "九月同比 +18.4%", A = new Point(443, 43), Ink = "#136F63" }));
        a.Add(Relayout(new Mark { Kind = "step", Text = "1", A = new Point(55, 127), B = new Point(55, 127) }));
        a.PickTool("arrow");
        SavePreview(Screen(a, 1230, 716), stem + "screen.png");
        SavePreview(Screen(a, 900, 505), stem + "compact.png");
        SavePreview(a.Render(), stem + "test.png");
        a.SaveProject(stem + "artwork.prism"); var b = LoadProject(stem + "artwork.prism"); b.testing = true;
        AssertImage(b.marks.Count == 4 && b.marks[0] == arrow, "serialized geometry");
        AssertImage(Pixels(a.Render()).SequenceEqual(Pixels(b.Render())), "pixel-identical project restore");
        b.PasteImage(Raster(85, 140, dc => dc.DrawRectangle(Accent, null, new Rect(0, 0, 85, 140))));
        b.SaveProject(stem + "drawing.prism"); var c = LoadProject(stem + "drawing.prism");
        AssertImage(c.marks.Count == 5 && c.marks[^1].Picture != null, "image layer restored");
        AssertImage(Pixels(c.Render()).SequenceEqual(Pixels(b.Render())), "image-layer pixel identity");
        b.Run("undo"); AssertImage(b.marks.Count == 4, "undo paste"); b.Run("redo"); AssertImage(b.marks.Count == 5, "redo paste");
        var src = Pixels(a.Render());
        foreach (var op in new[] { "rotate", "rotateleft", "flip", "flipv", "sharpen", "gray", "invert", "shadow", "frame", "tear", "fade", "blur", "mosaic", "spotlight", "flatten", "stamp", "crop", "sepia", "sketch", "oil", "enhance", "mono" })
        {
            a.PickTool("move"); a.area = new Rect(11, 27, 480, 200);
            a.Run(op); var after = Pixels(a.Render());
            AssertImage(a.Dirty && (op == "flatten" ? a.marks.Count == 0 && src.SequenceEqual(after) : !src.SequenceEqual(after)), op + " changes image");
            if (op == "crop") AssertImage(a.W == 480 && a.H == 200, "crop dims");
            if (op == "rotate") AssertImage(a.W == 540 && a.H == 960, "rotation dims");
            a.Run("undo"); AssertImage(Pixels(a.Render()).SequenceEqual(src), op + " undo");
        }
        var d = new Artboard(SampleImage()) { testing = true };
        int col = 0;
        foreach (var name in new[] { "arrow", "line", "elbow", "bracket", "rect", "ellipse", "step", "highlight", "text", "curved", "callout", "pointer", "magnify", "pen", "polygon", "emoji" })
        {
            double x = 30 + 220 * (col % 4), y = 35 + 120 * (col / 4);
            var m = new Mark { Kind = name, A = new Point(x, y), B = new Point(x + 105, y + 68), Text = name == "emoji" ? "🙂" : name == "step" ? "999" : "棱镜 ABC", Path = new List<Point> { new Point(x, y), new Point(x + 55, y + 25), new Point(x + 110, y) } };
            var before=Pixels(d.Render());
            d.Add(Relayout(m)); col++;
            AssertImage(d.marks.Count==col&&d.marks[^1].Kind==name&&!before.SequenceEqual(Pixels(d.Render())),"object."+name);
        }
        d.SaveProject(stem + "marks.prism");
        var round = LoadProject(stem + "marks.prism");
        AssertImage(Pixels(d.Render()).SequenceEqual(Pixels(round.Render())), "16 mark tools round-trip");
        SavePreview(d.Render(), stem + "all.png");
        d.Flood(new Point(1, 1), true); AssertImage(Pixels(d.Render())[3] == 0, "transparent fill");
        d.Run("undo");
        d.Dab(new Mark { Kind = "eraser", Path = new List<Point> { new(90, 120) } });
        AssertImage(Pixels(d.Render())[(120 * 960 + 90) * 4 + 3] == 0, "erase to transparent");
        d.Run("undo");
        var tiny = new Artboard(Raster(1, 1, dc => dc.DrawRectangle(Accent, null, new Rect(0, 0, 1, 1)))) { testing = true };
        AssertImage(tiny.Render().PixelWidth == 1, "one pixel source");
        foreach (var op in new[] { "blur", "mosaic", "spotlight", "gray", "invert", "shadow", "frame", "tear", "fade" }) { tiny.Run("select"); tiny.Run(op); tiny.Run("undo"); AssertImage(tiny.Render().PixelWidth==1&&tiny.Render().PixelHeight==1,"tiny."+op); }
        var scene = a.Render();
        var turn = Angle(scene, 30, true, Brushes.Transparent);
        AssertImage(turn.PixelWidth == 1102 && turn.PixelHeight == 948 && Pixels(turn)[3] == 0, "30-degree expansion geometry");
        var reflection = Reflection(scene, .5, .8, 10, Brushes.Transparent);
        var rp = Pixels(reflection);
        int RefAlpha(int y) => rp[(y * 960 + 480) * 4 + 3];
        AssertImage(reflection.PixelHeight == 820 && RefAlpha(545) == 0 && RefAlpha(551) > 175 && RefAlpha(685) > 65 && RefAlpha(819) < 10, "reflected alpha ramp");
        SavePreview(reflection, stem + "reflection.png");
        for (int type = 0; type < 4; type++)
        {
            var styled = BorderFinish(scene, type, 20, 18, type == 0 ? 8 : 0, Brush("#162536").Color, .7, Brushes.Transparent);
            var rgba = Pixels(styled);
            AssertImage(styled.PixelWidth > 960 && rgba[3] == 0 && rgba[(styled.PixelHeight / 2 * styled.PixelWidth + styled.PixelWidth / 2) * 4 + 3] == 255, "edge style " + type);
            if (type == 0) SavePreview(styled, stem + "shadow.png");
        }
        return "图片编辑通过。16 种标注与图片图层工程回读逐像素一致，22 项命令和撤销、透明填充、橡皮、1 像素边界、任意角度、倒影渐变和 4 种边缘样式通过。";
    }
}




