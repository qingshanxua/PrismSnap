using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;

public partial class Artboard
{
    private static BitmapSource Angle(BitmapSource source, double degrees, bool expand, Brush background)
    {
        int w = source.PixelWidth, h = source.PixelHeight;
        double theta = degrees * Math.PI / 180;
        double sine = Math.Abs(Math.Sin(theta)), cosine = Math.Abs(Math.Cos(theta));
        int width = expand ? (int)Math.Ceiling(w * cosine + h * sine - 1e-8) : w;
        int height = expand ? (int)Math.Ceiling(h * cosine + w * sine - 1e-8) : h;
        return RotatedRaster(source,degrees,background,width,height);
    }
    private static BitmapSource RotatedRaster(BitmapSource source,double degrees,Brush background,int width,int height)
    {
        int w=source.PixelWidth,h=source.PixelHeight;
        if(width>32766||height>32766||(long)width*height>125000000)throw new ArgumentOutOfRangeException("旋转后画布过大，请选择自动裁剪。");
        return Raster(width, height, dc =>
        {
            dc.DrawRectangle(background, null, new Rect(0, 0, width, height));
            dc.PushTransform(new TranslateTransform(width * .5, height * .5));
            dc.PushTransform(new RotateTransform(degrees));
            dc.DrawImage(source, new Rect(-w * .5, -h * .5, w, h));
            dc.Pop(); dc.Pop();
        });
    }

    private static BitmapSource Reflection(BitmapSource source, double fraction, double opacity, int spacing, Brush background)
    {
        int w = source.PixelWidth, h = source.PixelHeight;
        int top = h + spacing, depth = Math.Clamp((int)Math.Round(h * fraction), 1, h);
        return Raster(w, top + depth, dc =>
        {
            dc.DrawRectangle(background, null, new Rect(0, 0, w, top + depth));
            dc.DrawImage(source, new Rect(0, 0, w, h));
            dc.PushOpacity(opacity);
            dc.PushClip(new RectangleGeometry(new Rect(0, top, w, depth)));
            // A relative mask covers the full mirrored source. Finish the ramp inside the visible part.
            var mask = new LinearGradientBrush(Colors.White, Colors.Transparent, new Point(0, 0), new Point(0, (double)depth / h));
            dc.PushOpacityMask(mask);
            dc.PushTransform(new TranslateTransform(0, top + h));
            dc.PushTransform(new ScaleTransform(1, -1));
            dc.DrawImage(source, new Rect(0, 0, w, h));
            dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();
        });
    }

    private static BitmapSource BorderFinish(BitmapSource source, int type, int thickness, int radius, int offset, Color color, double opacity, Brush background)
    {
        int w = source.PixelWidth, h = source.PixelHeight;
        int pad = type is 0 or 1 ? thickness + Math.Abs(offset) + 2 : thickness;
        int width = w + 2 * pad, height = h + 2 * pad;
        CheckSize(width, height);
        radius = Math.Min(radius, Math.Min(w, h) / 2);
        var rect = new Rect(pad, pad, w, h);
        var shape = new RectangleGeometry(rect, radius, radius);
        var frame = new SolidColorBrush(color) { Opacity = opacity };
        BitmapSource? shade = null;
        if (type is 0 or 1)
        {
            var alpha = new byte[checked(width * height * 4)];
            var src = Pixels(source);
            int dy = type == 0 ? offset : 0, dx = dy / 2;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (radius > 0)
                    {
                        int a = Math.Max(0, radius - Math.Min(x, w - x - 1)), b = Math.Max(0, radius - Math.Min(y, h - y - 1));
                        if (a * a + b * b > radius * radius) continue;
                    }
                    int at = ((y + pad + dy) * width + x + pad + dx) * 4;
                    alpha[at + 3] = Clamp(src[(y * w + x) * 4 + 3] * opacity);
                }
            var blur = BoxBlur(alpha, width, height, Math.Max(1, thickness / 2), 2);
            for (int i = 0; i < blur.Length; i += 4) { blur[i] = color.B; blur[i + 1] = color.G; blur[i + 2] = color.R; }
            shade = Pixels(blur, width, height);
        }
        return Raster(width, height, dc =>
        {
            var bounds = new Rect(0, 0, width, height);
            dc.DrawRectangle(background, null, bounds);
            if (shade != null) dc.DrawImage(shade, bounds);
            else
            {
                int outer = radius == 0 ? 0 : radius + pad;
                var border = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(bounds, outer, outer), shape);
                dc.DrawGeometry(frame, null, border);
                if (type == 3)
                {
                    double t = Math.Max(1, pad * .12);
                    var pen = new Pen(Brushes.White, t);
                    double inset = .38 * pad;
                    var inner = Rect.Inflate(bounds, -inset, -inset);
                    var r = outer == 0 ? 0 : outer - inset;
                    dc.DrawRoundedRectangle(null, pen, inner, r, r);
                }
            }
            dc.PushClip(shape); dc.DrawImage(source, rect); dc.Pop();
        }, BitmapScalingMode.NearestNeighbor);
    }

    internal static BitmapSource Mirror(BitmapSource image,double depth,double opacity,int gap,double angle,double shade,Brush fill,double factor=1)
    {
        var r=Reflection(image,depth,opacity,gap,Brushes.Transparent);
        if(Math.Abs(angle)>.001)r=Angle(r,angle,true,Brushes.Transparent);
        int radius=shade>0?Math.Max(1,(int)Math.Round(15*factor)):0;
        return ApplyShadow(r,radius,radius/4,radius/2,shade,Brushes.Black,fill);
    }

    private void FinishDialog(string kind)
    {
        var img = Render();
        var p = new StackPanel();
        var sheet = Sheet(kind switch { "angle" => "按角度旋转", "reflection" => "镜面倒影", _ => "阴影与边框" }, p, Window.GetWindow(this), 460);
        var preview = new Image { Height = 174, Stretch = Stretch.Uniform };
        var stage = new Border { Background = Checker(), CornerRadius = new CornerRadius(6), Padding = new Thickness(10), Child = preview, Margin = new Thickness(0, 0, 0, 8) };
        p.Children.Add(stage);
        var ratio = Math.Min(1, Math.Min(350d / W, 160d / H));
        int width = Math.Max(1, (int)Math.Round(W * ratio)), height = Math.Max(1, (int)Math.Round(H * ratio));
        var small = Raster(width, height, dc => dc.DrawImage(img, new Rect(0, 0, width, height)));
        Action update = () => { };
        Slider Field(string label, int min, int max, int value, double tick = 1)
        {
            var row = new DockPanel { Margin = new Thickness(0, 11, 0, 0) };
            var title = Label(label); title.Width = 84;
            var number = Label(value.ToString()); number.Width = 57; number.TextAlignment = TextAlignment.Right;
            var slider = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = tick, IsSnapToTickEnabled = true, SmallChange = tick };
            row.Children.Add(title); DockPanel.SetDock(number, Dock.Right); row.Children.Add(number); row.Children.Add(slider); p.Children.Add(row);
            slider.ValueChanged += (_, _) => { number.Text = slider.Value.ToString("0.#"); update(); }; return slider;
        }
        ComboBox Options(string label, int initial, params string[] options)
        {
            var row = new DockPanel { Margin = new Thickness(0, 9, 0, 0) };
            var title = Label(label); title.Width = 84; row.Children.Add(title);
            var box = new ComboBox { Height = 31, ItemsSource = options, SelectedIndex = initial };
            box.SelectionChanged += (_, _) => update(); row.Children.Add(box); p.Children.Add(row);
            return box;
        }
        Func<BitmapSource, double, Brush, BitmapSource> effect;
        if (kind == "angle")
        {
            var angle = Field("角度 (°)", -180, 180, 15, .1);
            var presets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(84, 8, 0, 0) };
            foreach (double a in new[] { -90, -45, 0, 45, 90 }) presets.Children.Add(Btn(a + "°", () => angle.Value = a));
            p.Children.Add(presets);
            var size = Options("画布", 0, "扩展以容纳完整图像", "保持原尺寸并裁切","自动裁剪 · 最大矩形","自动裁剪 · 保持宽高比");
            effect = (b, f, bg) => size.SelectedIndex>=2?AutoAngle(b,angle.Value,size.SelectedIndex==3,bg):Angle(b,angle.Value,size.SelectedIndex==0,bg);
        }
        else if (kind == "reflection")
        {
            var depth = Field("倒影高度 %", 5, 100, 42);
            var opacity = Field("不透明度 %", 1, 100, 46);
            var gap = Field("间隔 px", 0, 100, 5);
            var tilt = Field("旋转 (°)", -90, 90, 0,.5);
            var shade = Field("阴影 %",0,100,0);
            var color = new TextBox {Text="#E1F2F2",Width=111};
            p.Children.Add(Kit.Row(Label("自定底色").Space(0,0,26),color).Space(0,8));
            color.TextChanged+=(_,_)=>update();
            effect = (b, f, bg) => {
                var fill=bg;
                if(bg==Brushes.Magenta)try{fill=Kit.B(color.Text);}catch{fill=Brushes.Transparent;}
                return Mirror(b,depth.Value/100,opacity.Value/100,(int)Math.Round(gap.Value*f),tilt.Value,shade.Value/100,fill,f);
            };
        }
        else
        {
            var type = Options("样式", 0, "投影", "外发光", "纯色边框", "双线边框");
            var widthBox = Field("宽度 px", 1, 120, 24);
            var round = Field("圆角 px", 0, 140, 14);
            var offset = Field("偏移 px", -80, 80, 9);
            var opacity = Field("不透明度 %", 1, 100, 48);
            var colors = new[] { "#182638", "#FFFFFF", "#136F63", "#287BEA", "#EA4946", ink };
            var color = Options("效果颜色", 0, "墨黑", "纯白", "松绿", "海蓝", "珊瑚红", "当前画笔  " + ink);
            effect = (b, f, bg) =>
            {
                offset.IsEnabled = type.SelectedIndex == 0;
                int Scale(double value) => (int)Math.Round(value * f);
                return BorderFinish(b, type.SelectedIndex, Math.Max(1, Scale(widthBox.Value)), Scale(round.Value),
                    offset.IsEnabled ? Scale(offset.Value) : 0, Brush(colors[color.SelectedIndex]).Color, opacity.Value / 100, bg);
            };
        }
        var backdrop = Options("背景", 0, "透明", "纯白", "浅灰", "深色", kind=="reflection"?"自定底色":"暖灰");
        Brush BackgroundFill() => backdrop.SelectedIndex switch { 1 => Brushes.White, 2 => Brush("#EBF1F5"), 3 => Dark,4=> kind=="reflection"?Brushes.Magenta:Brush("#F0ECE8"), _ => Brushes.Transparent };
        var original=Btn("按住看原图",()=>{});
        original.PreviewMouseLeftButtonDown+=(_,_)=>preview.Source=small;
        original.PreviewMouseLeftButtonUp+=(_,_)=>update();
        original.LostMouseCapture+=(_,_)=>update();
        var large=Btn("全屏对照…",()=>EffectViewer(sheet,img,effect(img,1,BackgroundFill())));
        p.Children.Add(Kit.Row(original,large).Space(84,7));
        update = () => preview.Source = effect(small, ratio, BackgroundFill());
        update();
        var note = Label("应用将合并当前标注，可撤销。", 12); note.Margin = new Thickness(0, 11, 0, 0); p.Children.Add(note);
        Buttons(sheet, p, "应用");
        if (sheet.ShowDialog() == true) Replace(effect(img, 1, BackgroundFill()));
    }
}
