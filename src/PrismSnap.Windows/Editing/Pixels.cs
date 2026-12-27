using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;

public partial class Artboard
{
    private static void CheckSize(int w, int h)
    {
        if (w < 1 || h < 1 || (long)w * h > 125000000) throw new ArgumentOutOfRangeException(nameof(w), "画布尺寸超出可处理范围，最多 1.25 亿像素");
    }
    private static BitmapSource Raster(int w, int h, Action<DrawingContext> render, BitmapScalingMode sampling=BitmapScalingMode.Fant)
    {
        CheckSize(w, h);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, sampling);
        using (var dc = visual.RenderOpen()) render(dc);
        var image = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual); image.Freeze(); return image;
    }
    private static byte[] Pixels(BitmapSource b)
    {
        int w = b.PixelWidth, h = b.PixelHeight;
        CheckSize(w, h);
        return PngSource.Straight(b);
    }
    private static BitmapSource Pixels(byte[] data, int width, int height)
    {
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, data, width * 4);
        bitmap.Freeze(); return bitmap;
    }
    private void Sample(Point point)
    {
        var b = Render(); int x = Math.Clamp((int)point.X, 0, W - 1), y = Math.Clamp((int)point.Y, 0, H - 1);
        if (b.Format != PixelFormats.Bgra32) b = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        b.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        SetInk($"#{pixel[2]:X2}{pixel[1]:X2}{pixel[0]:X2}");
    }
    private static Int32Rect PixelBox(Rect rect)
    {
        int x = (int)rect.Left, y = (int)rect.Top;
        return new Int32Rect(x, y, Math.Max(1, (int)Math.Ceiling(rect.Right) - x), Math.Max(1, (int)Math.Ceiling(rect.Bottom) - y));
    }
    private BitmapSource Crop(BitmapSource img, Rect rect)
    {
        var box = PixelBox(Rect.Intersect(Page, rect));
        var crop = new CroppedBitmap(img, box); crop.Freeze();
        if (mask == null) return crop;
        return Raster(box.Width, box.Height, dc =>
        {
            dc.PushTransform(new TranslateTransform(-box.X, -box.Y)); dc.PushClip(mask);
            dc.DrawImage(img, Page); dc.Pop(); dc.Pop();
        });
    }

    private static BitmapSource Transform(BitmapSource bitmap, string name)
    {
        Transform transform = name switch
        {
            "rotate" => new RotateTransform(90),
            "rotateleft" => new RotateTransform(-90),
            "flip" => new ScaleTransform(-1, 1),
            _ => new ScaleTransform(1, -1)
        };
        var b = new TransformedBitmap(bitmap, transform); b.Freeze(); return b;
    }
    private static byte Clamp(double n) => (byte)Math.Clamp((int)(n + .5), 0, 255);
    private static BitmapSource Correct(BitmapSource b, int brightness, int contrast, int saturation, double gamma, bool invert = false)
    {
        var a = Pixels(b);
        int width = b.PixelWidth, height = b.PixelHeight;
        double c = (100 + contrast) / 100d, s = (100 + saturation) / 100d;
        var curve = Enumerable.Range(0, 256).Select(i => Clamp(255 * Math.Pow(Math.Clamp(((i - 127.5) * c + 127.5 + brightness) / 255, 0, 1), 1 / gamma))).ToArray();
        Parallel.For(0, height, y =>
        {
            int x = y * width * 4, stop = x + width * 4;
            for (; x < stop; x += 4)
            {
                double gray = a[x] * .0722 + a[x + 1] * .7152 + a[x + 2] * .2126;
                for (int k = x; k < x + 3; k++) a[k] = invert ? (byte)(255 - a[k]) : curve[Clamp(gray + (a[k] - gray) * s)];
            }
        });
        return Pixels(a, b.PixelWidth, b.PixelHeight);
    }
    // Sliding windows keep the blur linear in the number of pixels, even for a large radius.
    private static byte[] BoxBlur(byte[] pixels, int w, int h, int r, int passes = 2)
    {
        var scratch = new byte[pixels.Length];
        void Pass(byte[] src, byte[] dest, int length, int count, int stride, int advance)
        {
            int size = 2 * r + 1;
            Parallel.For(0, count, row =>
            {
                for (int c = 0; c < 4; c++)
                {
                    int index = row * advance + c;
                    int sum = (r + 1) * src[index];
                    for (int j = 1; j <= r; j++) sum += src[index + Math.Min(j, length - 1) * stride];
                    for (int i = 0; i < length; i++)
                    {
                        dest[index + i * stride] = (byte)((sum + r) / size);
                        sum += src[index + Math.Min(i + 1 + r, length - 1) * stride] - src[index + Math.Max(0, i - r) * stride];
                    }
                }
            });
        }
        for (int n = 0; n < passes; n++)
        {
            Pass(pixels, scratch, w, h, 4, w * 4);
            Pass(scratch, pixels, h, w, w * 4, 4);
        }
        return pixels;
    }
    private static BitmapSource Sharpen(BitmapSource img)
    {
        int w = img.PixelWidth, h = img.PixelHeight;
        var data = Pixels(img);
        var blur = BoxBlur((byte[])data.Clone(), w, h, 1, 1);
        for (int i = 0; i < data.Length; i++) if (i % 4 != 3) data[i] = Clamp(data[i] * 1.85 - blur[i] * .85);
        return Pixels(data, w, h);
    }
    internal static int MaskStroke(int amount)=>Math.Clamp((int)Math.Round(amount*.16),1,24);
    void MaskAmount(int percent)
    {
        line=MaskStroke(percent);syncing=true;strokeBox.SelectedItem=(int)line;syncing=false;
        status.Text=$"局部处理强度 {percent}%   ·   拖动鼠标选择区域";
    }
    private void LocalFilter(string id, Rect box)
    {
        if(videoPlate!=null&&id is "blur" or "mosaic"){
            var rc=Rect.Intersect(box,Page);
            if(!rc.IsEmpty&&rc.Width>=2&&rc.Height>=2)Add(new Mark{Kind=id=="blur"?"softtrack":"pixeltrack",A=rc.TopLeft,B=rc.BottomRight,Line=line},false);
            return;
        }
        var img = Render();
        if (id == "spotlight")
        {
            Replace(SpotResult(img,mask??new RectangleGeometry(box,4,4),SpotSettings,ink,1));return;
        }
        var pos = PixelBox(Rect.Intersect(box, Page));
        var patch = new CroppedBitmap(img, pos);
        int w = patch.PixelWidth, h = patch.PixelHeight;
        var data = Pixels(patch);
        int r = Math.Clamp((int)line * 3, 3, 128);
        if (id == "blur") BoxBlur(data, w, h, r);
        else
        {
            for (int y = 0; y < h; y += r)
                for (int x = 0; x < w; x += r)
                {
                    int x2 = Math.Min(w, x + r), y2 = Math.Min(h, y + r), n = (x2 - x) * (y2 - y);
                    for (int c = 0; c < 4; c++)
                    {
                        int sum = 0;
                        for (int j = y; j < y2; j++)
                            for (int i = x; i < x2; i++) sum += data[(j * w + i) * 4 + c];
                        byte avg = (byte)((sum + n / 2) / n);
                        for (int j = y; j < y2; j++)
                            for (int i = x; i < x2; i++) data[(j * w + i) * 4 + c] = avg;
                    }
                }
        }
        var result = Pixels(data, w, h);
        Replace(Raster(W, H, dc =>
        {
            dc.DrawImage(img, Page);
            if (mask != null) dc.PushClip(mask);
            dc.DrawImage(result, new Rect(pos.X, pos.Y, w, h));
            if (mask != null) dc.Pop();
        }));
    }
    private void Flood(Point p, bool transparent)
    {
        Replace(FillPixels(Render(),p,transparent,alphaThreshold,alphaAll,alphaSoft));
    }
    BitmapSource FillPixels(BitmapSource image,Point p,bool transparent,int tolerance,bool anywhere,bool soft)
    {
        int w=image.PixelWidth,h=image.PixelHeight;
        var data=Pixels(image);
        int root = (Math.Clamp((int)p.Y,0,h-1) * w + Math.Clamp((int)p.X,0,w-1)) * 4;
        var replacement = ((SolidColorBrush)Brush(ink)).Color;
        int r = data[root + 2], g = data[root + 1], b = data[root], a = data[root + 3], t = transparent ? tolerance : (int)line;
        var seen = new System.Collections.BitArray(w * h);
        var q = new Queue<int>();
        void Enqueue(int i)
        {
            if (seen[i]) return;
            seen[i] = true;
            int j = i * 4;
            var dist=Math.Max(Math.Max(Math.Abs(data[j]-b),Math.Abs(data[j+1]-g)),Math.Max(Math.Abs(data[j+2]-r),Math.Abs(data[j+3]-a)));
            if(dist>t){
                if(transparent&&soft&&dist-t<32)data[j+3]=Clamp(data[j+3]*(dist-t)/32d);
                return;
            }
            data[j] = replacement.B; data[j + 1] = replacement.G; data[j + 2] = replacement.R;
            data[j + 3] = transparent ? (byte)0 : Clamp(alpha * 255); if(!transparent||!anywhere)q.Enqueue(i);
        }
        if(transparent&&anywhere){for(int k=0;k<w*h;k++)Enqueue(k);}else Enqueue(root / 4);
        while (q.TryDequeue(out int i))
        {
            if (i >= w) Enqueue(i - w);
            if (i < w * (h - 1)) Enqueue(i + w);
            if (i % w != 0) Enqueue(i - 1);
            if (i % w != w - 1) Enqueue(i + 1);
        }
        return Pixels(data, w, h);
    }

    private void Dab(Mark m)
    {
        int w = W, h = H;
        var dst = Pixels(Render());
        var src = m.Kind=="clone"?(cloneImage==null?(byte[])dst.Clone():Pixels(cloneImage)):null;
        int sw=cloneImage?.PixelWidth??w,sh=cloneImage?.PixelHeight??h;
        var d = (clonePoint ?? start) - start;
        int r = (int)Math.Max(2, m.Line * 2);
        var erasePixel=Brush(m.Ink).Color;
        void Dot(Point pt)
        {
            int cx = (int)pt.X, cy = (int)pt.Y;
            for (int y = Math.Max(cy - r, 0); y < Math.Min(cy + r + 1, h); y++)
                for (int x = Math.Max(cx - r, 0); x < Math.Min(cx + r + 1, w); x++)
                {
                    if ((x - cx) * (x - cx) + (y - cy) * (y - cy) > r * r) continue;
                    int i = (y * w + x) * 4;
                    if(src==null){
                        double t=m.Style.Feather<=0?1:Math.Clamp((r-Math.Sqrt((x-cx)*(x-cx)+(y-cy)*(y-cy)))/m.Style.Feather,0,1);
                        if(m.Style.EraseColor){
                            dst[i]=Clamp(dst[i]+(erasePixel.B-dst[i])*t);dst[i+1]=Clamp(dst[i+1]+(erasePixel.G-dst[i+1])*t);
                            dst[i+2]=Clamp(dst[i+2]+(erasePixel.R-dst[i+2])*t);dst[i+3]=Clamp(dst[i+3]+(255-dst[i+3])*t);
                        }else{
                            dst[i+3]=Clamp(dst[i+3]*(1-t));if(dst[i+3]==0)dst[i]=dst[i+1]=dst[i+2]=0;
                        }
                        continue;
                    }
                    int sx = x + (int)d.X, sy = y + (int)d.Y;
                    if (sx < 0 || sy < 0 || sx >= sw || sy >= sh) continue;
                    int j = (sy * sw + sx) * 4;
                    double distance=Math.Sqrt((x-cx)*(x-cx)+(y-cy)*(y-cy))/r;
                    double weight=cloneHardness>=1?1:Math.Min(1,(1-distance)/(1-cloneHardness));
                    for (int k = 0; k < 4; k++) dst[i+k]=Clamp(src[j+k]*weight+dst[i+k]*(1-weight));
                }
        }
        Point last = start;
        foreach (var p in m.Path!)
        {
            int steps = Math.Max(1, (int)Math.Ceiling((p - last).Length / (r * .35)));
            for (int step = 1; step <= steps; step++) Dot(last + (p - last) * (step / (double)steps));
            last = p;
        }
        Replace(Pixels(dst, w, h));
    }

    private void EdgeEffect(string effect)
    {
        var img = Render();
        int w = W, h = H;
        int pad = Math.Clamp((int)Math.Round(Math.Min(w, h) * .035), 8, 52);
        if (effect == "shadow")
        {
            int width = w + pad * 2, height = h + pad * 2;
            CheckSize(width, height);
            var shadow = new byte[width * height * 4];
            for (int y = pad + pad / 4; y < height - pad + pad / 4; y++)
                for (int x = pad; x < width - pad; x++) shadow[(y * width + x) * 4 + 3] = 135;
            BoxBlur(shadow, width, height, Math.Max(2, pad / 3), 2);
            var layer = Pixels(shadow, width, height);
            Replace(Raster(width, height, dc => { dc.DrawImage(layer, new Rect(0, 0, width, height)); dc.DrawImage(img, new Rect(pad, pad, w, h)); }));
        }
        else if (effect == "frame")
        {
            int stroke = Math.Max(1, (int)line);
            Replace(Raster(w + 2 * stroke, h + 2 * stroke, dc =>
            {
                dc.DrawRectangle(Brush(ink), null, new Rect(0, 0, w + 2 * stroke, h + 2 * stroke));
                dc.DrawImage(img, new Rect(stroke, stroke, w, h));
            }));
        }
        else if (effect == "tear")
        {
            var points = new List<Point> { new(0, 0), new(w, 0) };
            var rand = new Random(28);
            int depth = Math.Min(pad, Math.Max(1, h / 5));
            double offset = .55;
            for (int x = w; x > 0; x -= Math.Max(1, depth / 9))
            {
                offset = Math.Clamp(offset + (rand.NextDouble() - .5) * .5, .1, .98);
                points.Add(new Point(x, h - depth * offset));
            }
            points.Add(new Point(0, h - .5 * depth));
            Replace(Raster(w, h, dc => { dc.PushClip(PathGeometry(points)); dc.DrawImage(img, Page); dc.Pop(); }));
        }
        else
        {
            var data = Pixels(img);
            double distance = Math.Max(1, Math.Min(2 * pad, Math.Min(w, h) * .28));
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = 4 * (y * w + x) + 3;
                    double t = Math.Clamp(Math.Min(Math.Min(x, w - x - 1), Math.Min(y, h - y - 1)) / distance, 0, 1);
                    data[i] = Clamp(data[i] * t * t * (3 - 2 * t));
                }
            Replace(Pixels(data, w, h));
        }
    }
    private void Statistics()
    {
        var b = SelectionOrAll();
        var (n,transparent)=PixelFacts(b);
        var pixels=b.PixelWidth*(long)b.PixelHeight;
        MessageBox.Show($"尺寸    {b.PixelWidth:N0} × {b.PixelHeight:N0} px\n总像素    {pixels:N0}\n不同 RGB 颜色    {n:N0}\n全透明像素    {transparent:N0}", HasSelection ? "选区统计" : "图像统计", MessageBoxButton.OK, MessageBoxImage.Information);
    }
    static (long count,long clear) PixelFacts(BitmapSource b)
    {
        var p=Pixels(b);
        var colors = new System.Collections.BitArray(1 << 24);
        long n = 0, transparent = 0;
        for (int i = 0; i < p.Length; i += 4)
        {
            if (p[i + 3] == 0) { transparent++; continue; }
            int c = (p[i + 2] << 16) + (p[i + 1] << 8) + p[i];
            if (!colors[c]) { colors[c] = true; n++; }
        }
        return(n,transparent);
    }
}
