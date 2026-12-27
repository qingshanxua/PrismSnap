using System;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;

internal sealed record TitleBand
{
    public bool Auto {get;set;}
    public bool HeaderOnly {get;set;}
    public bool Remember {get;set;}
    public string Header {get;set;} = "{date}    {time}";
    public string Body {get;set;} = "";
    public bool Above {get;set;}
    public string Font {get;set;} = "Microsoft YaHei UI";
    public int Size {get;set;} = 18;
    public bool Bold {get;set;}
    public bool Italic {get;set;}
    public bool Underline {get;set;}
    public bool Strike {get;set;}
    public int Alignment {get;set;} = 1;
    public int Gap {get;set;} = 12;
    public int Outline {get;set;} = 1;
    public int Style {get;set;} = 1;
    public string Paper {get;set;} = "#FFFFFF";
    public string Text {get;set;} = "#183039";
    public string Border {get;set;} = "#C5D4D6";
    public string Format(DateTime at,string? body=null)
    {
        string heading=Header.Replace("{date}",at.ToString("yyyy-MM-dd")).Replace("{time}",at.ToString("HH:mm:ss"));
        if(heading.Contains("{computer}"))heading=heading.Replace("{computer}",Environment.MachineName);
        if(heading.Contains("{user}"))heading=heading.Replace("{user}",Environment.UserName);
        return string.Join("\n",new[]{heading,HeaderOnly?"":body??Body}.Where(s=>!string.IsNullOrWhiteSpace(s)));
    }
}

internal sealed record EdgePlan
{
    public bool Auto {get;set;}
    public bool Shadow {get;set;} = true;
    public int DepthX {get;set;} = 4;
    public int DepthY {get;set;} = 7;
    public int Blur {get;set;} = 14;
    public int Darkness {get;set;} = 45;
    public string Shade {get;set;} = "#142F38";
    public int Fade {get;set;}
    public int Tear {get;set;}
    public int TearDepth {get;set;} = 15;
    public int FadeDepth {get;set;} = 22;
    public bool Outline {get;set;}
    public int Thickness {get;set;} = 2;
    public string Color {get;set;} = "#217B6E";
    public bool Transparent {get;set;} = true;
    public string Paper {get;set;} = "#FFFFFF";
    public bool Logo {get;set;}
    public bool OriginalPixels {get;set;}
    public string File {get;set;} = "";
    public int Size {get;set;} = 18;
    public int Anchor {get;set;} = 8;
    public double FreeX {get;set;}=.5;
    public double FreeY {get;set;}=.5;
    public int Opacity {get;set;} = 52;
    public int Inset {get;set;} = 12;
}
internal sealed partial class Preferences
{
    public TitleBand Heading {get;set;}=new();
    public EdgePlan Trim {get;set;}=new();
}

public partial class Artboard
{
    internal void ApplyDecoration(BitmapSource image)=>Replace(image);
    internal static BitmapSource AddTitle(BitmapSource image,TitleBand style,DateTime now,string? body=null,double scale=1)
    {
        var value=style.Format(now,body);
        if(string.IsNullOrWhiteSpace(value))return image;
        var face=new Typeface(new FontFamily(style.Font),style.Italic?FontStyles.Italic:FontStyles.Normal,style.Bold?FontWeights.Bold:FontWeights.Normal,FontStretches.Normal);
        var text=new FormattedText(value,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,face,Math.Max(1,style.Size*scale),Kit.B(style.Text),1);
        var lines=new TextDecorationCollection();
        if(style.Underline)lines.Add(TextDecorations.Underline[0]);
        if(style.Strike)lines.Add(TextDecorations.Strikethrough[0]);
        text.SetTextDecorations(lines);
        int w=image.PixelWidth,h=image.PixelHeight;
        double rule=style.Style==2?0:Math.Min(w/2d,style.Outline*scale);
        double inset=Math.Min((w-1)/2d,Math.Ceiling(style.Gap*scale+rule));
        text.MaxTextWidth=Math.Max(1,w-2*inset);
        text.TextAlignment=style.Alignment switch{0=>TextAlignment.Left,2=>TextAlignment.Right,_=>TextAlignment.Center};
        int height=(int)Math.Ceiling(text.Height+2*(style.Gap*scale+rule));
        int top=style.Above?0:h;
        var r=Raster(w,h+height,d=>{
            d.DrawImage(image,new Rect(0,style.Above?height:0,w,h));
            d.DrawRectangle(Kit.B(style.Paper),null,new Rect(0,top,w,height));
            if(rule>0)
            {
                var pen=new Pen(Kit.B(style.Border),rule);
                if(style.Style==0)d.DrawRectangle(null,pen,new Rect(rule/2,top+rule/2,w-rule,height-rule));
                else {double y=style.Above?height-rule/2:top+rule/2;d.DrawLine(pen,new Point(0,y),new Point(w,y));}
            }
            d.PushClip(new RectangleGeometry(new Rect(0,top,w,height)));
            d.DrawText(text,new Point(inset,top+rule+style.Gap*scale));d.Pop();
        });
        return Images.WithResolution(r,image.DpiX);
    }

    static double[] Ragged(int count,int amplitude,int seed)
    {
        var noise=new Random(seed);
        double p=.27;var cuts=new double[count];
        for(int i=0;i<count;i++){
            p=Math.Clamp(p+(noise.NextDouble()-.49)*.39,.10,.99);cuts[i]=amplitude*p;
        }
        return cuts;
    }
    // Bits in each side mask follow the same order as the switches: left, top, right, bottom.
    internal static BitmapSource TrimImage(BitmapSource image,EdgePlan plan,double scale=1,BitmapSource? logo=null)
    {
        int w=image.PixelWidth,h=image.PixelHeight;
        int S(int n)=>n==0?0:Math.Sign(n)*Math.Max(1,(int)Math.Round(Math.Abs(n)*scale));
        if(plan.Logo)
        {
            if(logo==null&&!File.Exists(plan.File))throw new FileNotFoundException("请选择水印图片。");
            logo??=Images.Load(plan.File);
            var target=WatermarkPlacement.Compute(image,logo,plan,scale).Target;
            if(target.Width==logo.PixelWidth&&target.Height==logo.PixelHeight){
                image=CompositePixels(image,logo,(int)target.X,(int)target.Y,plan.Opacity);
            }else image=Images.WithResolution(Raster(w,h,d=>{
                d.DrawImage(image,new Rect(0,0,w,h));d.PushOpacity(plan.Opacity/100d);d.DrawImage(logo,target);d.Pop();
            }),image.DpiX);
        }
        if((plan.Tear|plan.Fade)!=0)
        {
            var bytes=Pixels(image);
            int amp=S(plan.TearDepth),depth=Math.Max(1,S(plan.FadeDepth));
            var left=Ragged(h,Math.Min(amp,w/3),17);var right=Ragged(h,Math.Min(amp,w/3),37);
            var top=Ragged(w,Math.Min(amp,h/3),39);var bottom=Ragged(w,Math.Min(amp,h/3),41);
            double Factor(int side,double distance,double cut)
            {
                if((plan.Tear&side)!=0)distance-=cut;
                if(distance<0)return 0;
                if((plan.Fade&side)==0||distance>=depth)return 1;
                double f=distance/depth;return f*f*(3-2*f);
            }
            for(int y=0;y<h;y++)for(int x=0;x<w;x++)
            {
                int i=(y*w+x)*4+3;
                bytes[i]=Clamp(bytes[i]*Factor(1,x,left[y])*Factor(2,y,top[x])*Factor(4,w-1-x,right[y])*Factor(8,h-1-y,bottom[x]));
            }
            image=Images.WithResolution(Pixels(bytes,w,h),image.DpiX);
        }
        if(plan.Outline)image=Images.WithResolution(BorderFinish(image,2,S(plan.Thickness),0,0,(Color)ColorConverter.ConvertFromString(plan.Color),1,Brushes.Transparent),image.DpiX);
        if(!plan.Shadow&&plan.Transparent)return image;
        return ApplyShadow(image,plan.Shadow?S(plan.Blur):0,plan.Shadow?S(plan.DepthX):0,plan.Shadow?S(plan.DepthY):0,
            plan.Shadow?plan.Darkness/100d:0,(SolidColorBrush)Kit.B(plan.Shade),plan.Transparent?Brushes.Transparent:Kit.B(plan.Paper));
    }

    // Exact 1:1 source-over in straight BGRA. Keeping opacity as an integer
    // fraction avoids rounding the intermediate premultiplied color twice.
    static BitmapSource CompositePixels(BitmapSource image,BitmapSource stamp,int left,int top,int opacity)
    {
        int w=image.PixelWidth,h=image.PixelHeight,sw=stamp.PixelWidth,sh=stamp.PixelHeight;
        opacity=Math.Clamp(opacity,0,100);if(opacity==0)return image;
        if(left<0||top<0||left+sw>w||top+sh>h)throw new ArgumentOutOfRangeException(nameof(left));
        var canvas=Pixels(image);var art=Pixels(stamp);
        for(int y=0;y<sh;y++){
            int i=4*((top+y)*w+left),j=4*y*sw;
            for(int x=0;x<sw;x++,i+=4,j+=4){
                int a=art[j+3]*opacity;
                if(a==0)continue;
                int fg=a*255,bg=(25500-a)*canvas[i+3],sum=fg+bg;
                for(int c=0;c<3;c++)canvas[i+c]=(byte)((art[j+c]*fg+canvas[i+c]*bg+sum/2)/sum);
                canvas[i+3]=(byte)((sum+12750)/25500);
            }
        }
        var b=BitmapSource.Create(w,h,image.DpiX,image.DpiY,PixelFormats.Bgra32,null,canvas,w*4);
        b.Freeze();return b;
    }

    static BitmapSource ApplyShadow(BitmapSource img,int blur,int dx,int dy,double amount,SolidColorBrush tint,Brush paper)
    {
        int p=blur>0?2*((blur+1)/2):0,x=Math.Max(0,p-dx),y=Math.Max(0,p-dy);
        int w=img.PixelWidth,h=img.PixelHeight,tw=w+x+Math.Max(0,p+dx),th=h+y+Math.Max(0,p+dy);
        CheckSize(tw,th);BitmapSource? layer=null;
        if(amount>0)
        {
            var a=Pixels(img);var shadow=new byte[checked(tw*th*4)];
            for(int j=0;j<h;j++)for(int i=0;i<w;i++)shadow[4*((j+y+dy)*tw+i+x+dx)+3]=Clamp(a[4*(j*w+i)+3]*amount);
            if(p>0)BoxBlur(shadow,tw,th,p/2,2);
            var c=tint.Color;
            for(int j=0;j<shadow.Length;j+=4){shadow[j]=c.B;shadow[j+1]=c.G;shadow[j+2]=c.R;}
            layer=Pixels(shadow,tw,th);
        }
        return Images.WithResolution(Raster(tw,th,d=>{
            var bounds=new Rect(0,0,tw,th);d.DrawRectangle(paper,null,bounds);
            if(layer!=null)d.DrawImage(layer,bounds);
            d.DrawImage(img,new Rect(x,y,w,h));
        },BitmapScalingMode.NearestNeighbor),img.DpiX);
    }
}
