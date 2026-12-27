using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace PrismSnap;

public partial class Artboard
{
    // For a centered crop (x,y), the original axes require cx + sy <= W and sx + cy <= H.
    // Evaluate whole-pixel widths so that rounding at angles near 45 degrees is stable.
    static (int width,int height) InnerSize(int w,int h,double angle,bool keep)
    {
        double radians=angle*Math.PI/180;
        double c=Math.Abs(Math.Cos(radians)),s=Math.Abs(Math.Sin(radians));
        if(c<1e-10)c=0;if(s<1e-10)s=0;
        if(keep){
            double factor=Math.Min(w/(c*w+s*h),h/(s*w+c*h));
            return (Math.Max(1,(int)Math.Floor(w*factor+1e-8)),Math.Max(1,(int)Math.Floor(h*factor+1e-8)));
        }
        if(c==0)return(h,w);if(s==0)return(w,h);
        long area=0;int width=1,height=1;
        int end=(int)Math.Floor(Math.Min(w/c,h/s)+1e-9);
        for(int x=1;x<=end;x++){
            int y=(int)Math.Floor(Math.Min((w-c*x)/s,(h-s*x)/c)+1e-8);
            if((long)x*y>area){area=(long)x*y;width=x;height=y;}
        }
        return(width,height);
    }
    static BitmapSource AutoAngle(BitmapSource b,double degrees,bool keep,Brush bg)
    {
        var (w,h)=InnerSize(b.PixelWidth,b.PixelHeight,degrees,keep);
        return Images.WithResolution(RotatedRaster(b,degrees,bg,w,h),b.DpiX);
    }

    static void EffectViewer(Window owner,BitmapSource before,BitmapSource after)
    {
        var image=new Image{Source=after,Stretch=Stretch.Uniform};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        var root=new Grid {Background=Kit.B("#0F1C28")};
        var win=new Window{Owner=owner,WindowStyle=WindowStyle.None,WindowState=WindowState.Maximized,Title="效果预览",Content=root,ShowInTaskbar=false};
        if(App.Testing){win.WindowState=WindowState.Normal;win.ShowActivated=false;win.Opacity=0;win.Loaded+=(_,_)=>win.WindowState=WindowState.Maximized;}
        var label=Kit.T("",14,"White",true);
        void Switch(bool original){
            var bitmap=original?before:after;image.Source=bitmap;
            label.Text=(original?"原始图像":"处理结果")+$"     {bitmap.PixelWidth} × {bitmap.PixelHeight}     ·     按住空格或鼠标左键看原图     ·     Esc 返回";
        }
        root.Children.Add(image);
        var band=Kit.Box(label,"#E51C3040",8,12,false);
        band.HorizontalAlignment=HorizontalAlignment.Center;band.VerticalAlignment=VerticalAlignment.Bottom;band.Margin=new Thickness(15);
        root.Children.Add(band);
        win.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Space)Switch(true);if(e.Key is Key.Escape or Key.Enter or Key.F11)win.Close();};
        win.PreviewKeyUp+=(_,e)=>{if(e.Key==Key.Space)Switch(false);};
        root.MouseLeftButtonDown+=(_,_)=>{root.CaptureMouse();Switch(true);};
        root.MouseLeftButtonUp+=(_,_)=>{root.ReleaseMouseCapture();Switch(false);};
        root.LostMouseCapture+=(_,_)=>Switch(false);
        win.MouseRightButtonDown+=(_,_)=>win.Close();Switch(false);win.ShowDialog();
    }

    static void VerifyCrop(string dir)
    {
        using var results=new StreamWriter(Path.Combine(dir,"rotate.tsv")){AutoFlush=true};
        void Check(string key,bool ok,string note){
            results.WriteLine($"turn.{key}\t{(ok?"PASS":"FAIL")}\t{note}");
            if(!ok)throw new InvalidDataException(note);
        }
        int[] angles={-180,-135,-90,-67,-45,-13,0,14,30,45,60,89,90,178};
        foreach(var (w,h) in new[]{(28,19),(14,32),(24,24)})foreach(int degrees in angles){
            var (x,y)=InnerSize(w,h,degrees,false);
            var g=degrees*Math.PI/180;
            int best=0;
            for(int u=1;u<=w+h;u++)for(int v=1;v<=w+h;v++){
                bool fits=true;
                foreach(int z in new[]{-1,1}){
                    double a=u*Math.Cos(g)-z*v*Math.Sin(g);
                    double b=u*Math.Sin(g)+z*v*Math.Cos(g);
                    if(Math.Abs(a)>w+1e-8||Math.Abs(b)>h+1e-8)fits=false;
                }
                if(fits)best=Math.Max(best,u*v);
            }
            Check($"max.{w}.{degrees}",x*y==best,$"{w}×{h} 旋转 {degrees}° 后内接 {x}×{y} 与逐角点枚举最大面积一致");
        }
        var sample=Images.Draw(420,260,d=>d.DrawRectangle(Brushes.Orange,null,new Rect(0,0,420,260)));
        foreach(int angle in new[]{0,30,45,90,-5,-86}){
            var img=AutoAngle(sample,angle,true,Brushes.Transparent);var px=Pixels(img);
            Check("ratio."+angle,Math.Abs(img.PixelWidth/420d-img.PixelHeight/260d)<.004,$"保留原宽高比例 {angle}°，偏差小于一个像素");
            int w=img.PixelWidth,h=img.PixelHeight;
            var corners=new[]{3,4*(w-1)+3,4*(h-1)*w+3,4*w*h-1};
            Check("corner."+angle,corners.All(i=>px[i]>=216),$"四角不留明显透明三角 {angle}°，最小 alpha {corners.Min(i=>px[i])}");
            if(angle==30)SavePreview(img,Path.Combine(dir,"crop-30.png"));
        }
        Check("fits",Fits(680,400,10,20,670,380)&&!Fits(680,400,11,20,670,380)&&!Fits(680,400,200,200,0,0),"选区刚好触边可用，越界与零尺寸被拦截");
        Check("presets",AreaSizes.Length>=12&&AreaSizes.Distinct().Count()==AreaSizes.Length&&AreaSizes.Contains((1600,1200)),"标准选区尺寸可枚举且不重复");
        var trim=TrimImage(sample,new EdgePlan{Outline=true,Blur=8,DepthX=3,DepthY=4});
        var framed=Expand(trim,5,6,7,8,Colors.Aqua);
        var color=Pixels(framed);
        Check("compose",framed.PixelWidth==trim.PixelWidth+12&&framed.PixelHeight==trim.PixelHeight+14&&color[0]==255&&color[1]==255&&color[2]==0,"阴影和边缘先渲染，外加四向扩展和指定填充色");
    }
}
