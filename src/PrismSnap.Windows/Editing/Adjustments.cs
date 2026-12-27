using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;

internal sealed record Adjustments
{
    public int Exposure {get;set;}
    public int Contrast {get;set;}
    public int Gamma {get;set;}=100;
    public int Red {get;set;}
    public int Green {get;set;}
    public int Blue {get;set;}
    public int Hue {get;set;}
    public int Saturation {get;set;}
    public int Shadows {get;set;}
    public int Highlights {get;set;}
    public int LightRadius {get;set;}=28;
    public int Light {get;set;}
    public int SharpRadius {get;set;}=3;
    public int SharpAmount {get;set;}=82;
    public int SoftRadius {get;set;}=6;
    public int SoftAmount {get;set;}=100;
    public int Threshold {get;set;}=2;
    public int Mode {get;set;}=1;
    public bool Gray {get;set;}
    public string Back {get;set;}="#101826";
    public int Darkness {get;set;}=63;
    public int BackBlur {get;set;}
    public int Feather {get;set;}
    public int Border {get;set;}=2;
    public bool PenColor {get;set;}
    public bool Split {get;set;}
    internal Adjustments Restore(string mode)=>mode switch{
        "spotsettings"=>this with{Darkness=63,Border=2,BackBlur=0,Feather=0,PenColor=false,Gray=false,Back="#101826"},
        "color" or "illumination"=>this with{Exposure=0,Contrast=0,Gamma=100,Red=0,Green=0,Blue=0,Hue=0,Saturation=0,Shadows=0,Highlights=0,LightRadius=28,Light=0},
        _=>this with{SharpRadius=3,SharpAmount=82,SoftRadius=6,SoftAmount=100,Threshold=2}
    };
}
internal sealed partial class Preferences
{
    public Adjustments Tuning {get;set;}=new();
}
public partial class Artboard
{
    static BitmapSource ColorAdjust(BitmapSource img,Adjustments a)
    {
        var px=Pixels(img);
        int width=img.PixelWidth,height=img.PixelHeight;
        double mult=1+a.Contrast*.01,sat=1+a.Saturation*.01;
        double gamma=1/Math.Max(.05,a.Gamma*.01);
        var tone=Enumerable.Range(0,256).Select(i=>255*Math.Pow(Math.Clamp(((i-127.5)*mult+127.5+a.Exposure)/255d,0,1),gamma)).ToArray();
        double offset=a.Hue/60d;
        Parallel.For(0,height,y=>{
            for(int i=y*width*4,end=i+width*4;i<end;i+=4){
                if(px[i+3]==0)continue;
                double red=tone[px[i+2]]+a.Red,green=tone[px[i+1]]+a.Green,blue=tone[px[i]]+a.Blue;
                if(a.Hue!=0){
                    double max=Math.Max(red,Math.Max(green,blue)),min=Math.Min(red,Math.Min(green,blue)),delta=max-min;
                    if(delta>1e-8){
                        double hue=max==red?(green-blue)/delta:max==green?(blue-red)/delta+2:(red-green)/delta+4;
                        hue=(hue+offset+12)%6;
                        double x=min+delta*(1-Math.Abs(hue%2-1));
                        (red,green,blue)=((int)hue) switch{0=>(max,x,min),1=>(x,max,min),2=>(min,max,x),3=>(min,x,max),4=>(x,min,max),_=>(max,min,x)};
                    }
                }
                double luma=red*.2126+green*.7152+blue*.0722;
                double t=Math.Clamp(luma/255,0,1);
                double shadow=(1-t)*(1-t)*a.Shadows,highlight=t*t*a.Highlights;
                px[i+2]=Clamp(luma+(red-luma)*sat+shadow+highlight);
                px[i+1]=Clamp(luma+(green-luma)*sat+shadow+highlight);
                px[i]=Clamp(luma+(blue-luma)*sat+shadow+highlight);
            }
        });
        return Pixels(px,width,height);
    }
    static BitmapSource ContrastDetail(BitmapSource image,int mode,int r,int amount,int threshold)
    {
        var w=image.PixelWidth;var h=image.PixelHeight;
        var a=Pixels(image);var low=BoxBlur((byte[])a.Clone(),w,h,Math.Clamp(r,1,128),mode==0?1:2);
        var strength=amount*.01;
        for(int i=0;i<a.Length;i+=4){
            if(a[i+3]==0)continue;
            for(int k=i;k<i+3;k++){
                int d=a[k]-low[k];if(mode==1&&Math.Abs(d)<threshold)continue;
                a[k]=Clamp(a[k]+strength*d*(mode==2?-1:1));
            }
        }
        return Pixels(a,w,h);
    }
    static BitmapSource SpotResult(BitmapSource image,Geometry area,Adjustments a,string pen,double scale)
    {
        int w=image.PixelWidth,h=image.PixelHeight;
        int Radius(int n)=>n<=0?0:Math.Clamp((int)Math.Round(n*scale),1,180);
        var input=Pixels(image);var back=a.BackBlur>0?BoxBlur((byte[])input.Clone(),w,h,Radius(a.BackBlur)):input;
        var map=Pixels(Raster(w,h,d=>d.DrawGeometry(Brushes.White,null,area)));
        if(a.Feather>0)BoxBlur(map,w,h,Radius(a.Feather));
        var color=Brush(a.Back).Color;var tint=new[]{color.B,color.G,color.R};
        double alpha=a.Darkness/100d;
        Parallel.For(0,h,y=>{
            for(int i=y*w*4,end=i+4*w;i<end;i+=4){
                if(input[i+3]==0||map[i+3]==255)continue;
                double f=1-map[i+3]/255d;
                double gray=back[i]*.0722+back[i+1]*.7152+back[i+2]*.2126;
                for(int k=0;k<3;k++){
                    double component=a.Gray?gray:back[i+k];
                    double outside=component*(1-alpha)+tint[k]*alpha;
                    input[i+k]=Clamp(input[i+k]*(1-f)+outside*f);
                }
            }
        });
        var output=Pixels(input,w,h);
        if(a.Border==0)return output;
        return Raster(w,h,dc=>{
            dc.DrawImage(output,new Rect(0,0,w,h));
            dc.DrawGeometry(null,new Pen(a.PenColor?Brush(pen):Brushes.White,Math.Max(.6,a.Border*scale)),area);
        });
    }
    Adjustments? currentSpot;
    Adjustments SpotSettings=>currentSpot??(Application.Current as App)?.P.Tuning??new();
}
