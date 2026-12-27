using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;
public partial class Artboard
{
    private sealed partial record Appearance
    {
        public int VerticalText {get;init;}=1;
        public bool Closed {get;init;}
        public int Join {get;init;}
        public int Bracket {get;init;}
        public bool HorizontalBracket {get;init;}
        public int Pattern {get;init;}
        public int HighlightShape {get;init;}
        public int Inset {get;init;}
        public bool HighlightBorder {get;init;}
        public bool LensGlow {get;init;}
        public bool ArrowText {get;init;}=true;
        public int? ShadeX {get;init;}
        public int ShadowBlur {get;init;}
        public int Feather {get;init;}
        public bool EraseColor {get;init;}
        public bool SeparateColors {get;init;}
        public bool Gradient {get;init;}
        public string Fore {get;init;}="#152E43";
        public string Border {get;init;}="#163D47";
        public int BadgeRadius {get;init;}=5;
    }

    static bool AcceptsText(Mark m)=>m.Kind is "line" or "arrow" or "wave" or "elbow" or "bracket" or "polyline";
    void LineCaption()
    {
        if(Active is not {} m||!AcceptsText(m))return;
        string? value=Input("线条文字","文字跟随线段移动。留空可以去除文字。",m.Text,true);
        if(value!=null)Edit(m with{Text=value});
    }
    static void PaintLineCaption(DrawingContext dc,Mark m)
    {
        if(!AcceptsText(m)||string.IsNullOrWhiteSpace(m.Text))return;
        Point a=m.A,b=m.B;
        if(m.Kind=="elbow")a=new Point(m.A.X,m.B.Y);
        if(m.Kind=="bracket"){a=m.Box.TopLeft;b=m.Style.HorizontalBracket?m.Box.TopRight:m.Box.BottomLeft;}
        if(m.Kind=="polyline"&&m.Path is {Count:>1} path){
            int j=Enumerable.Range(1,path.Count-1).MaxBy(i=>(path[i]-path[i-1]).LengthSquared);
            a=path[j-1];b=path[j];
        }
        double angle=m.Style.ArrowText?Math.Atan2(b.Y-a.Y,b.X-a.X)*180/Math.PI:0;
        if(angle>90)angle-=180;if(angle< -90)angle+=180;
        var center=a+(b-a)*.5;
        var text=Type(m,Brush(m.Style.SeparateColors?m.Style.Fore:m.Ink));var pos=new Point(-text.Width/2,-text.Height/2);
        dc.PushOpacity(m.Alpha);dc.PushTransform(new TranslateTransform(center.X,center.Y));dc.PushTransform(new RotateTransform(angle));
        dc.DrawRoundedRectangle(m.Style.SeparateColors?Brush(m.Style.Background):Brushes.White,null,new Rect(pos.X-4,pos.Y-1,text.Width+8,text.Height+2),4,4);
        dc.DrawText(text,pos);dc.Pop();dc.Pop();dc.Pop();
    }
    void PlaceBracket(Mark target,Point origin,Point tip,bool constrain)
    {
        Vector v=tip-origin;
        bool horizontal=constrain?Math.Abs(v.X)>=Math.Abs(v.Y):look.HorizontalBracket;
        target.Style=target.Style with{HorizontalBracket=horizontal};
        target.A=origin;target.B=tip;
        if(!constrain)return;
        double major=Math.Abs(horizontal?v.X:v.Y);
        double extent=Math.Clamp(major*.16,Math.Min(4,major),60);
        double anchor=horizontal?origin.Y:origin.X;
        double room=horizontal?H:W;
        double offset=anchor+extent<=room?extent:-Math.Min(extent,anchor);
        target.B=horizontal?new Point(tip.X,origin.Y+offset):new Point(origin.X+offset,tip.Y);
    }
    static void Bracket(DrawingContext dc,Mark m,Pen pen)
    {
        var r=m.Box;
        if(m.Style.HorizontalBracket){
            dc.PushTransform(new MatrixTransform(0,1,1,0,r.Left-r.Top,r.Top-r.Left));
            try{BracketPath(dc,pen,new Rect(r.X,r.Y,r.Height,r.Width),m.Style.Bracket);}finally{dc.Pop();}
        }else BracketPath(dc,pen,r,m.Style.Bracket);
    }
    static void BracketPath(DrawingContext dc,Pen pen,Rect r,int shape)
    {
        var mid=Center(r);
        if(shape==0){
            dc.DrawGeometry(null,pen,PathGeometry(new[]{r.TopRight,r.TopLeft,r.BottomLeft,r.BottomRight},false));return;
        }
        var geo=new StreamGeometry();
        using(var g=geo.Open()){
            g.BeginFigure(r.TopRight,false,false);
            if(shape==1){
                g.BezierTo(r.TopLeft,r.BottomLeft,r.BottomRight,true,false);
            }else if(shape==2){
                g.BezierTo(new Point(mid.X,r.Top),new Point(r.Left+.75*r.Width,mid.Y),new Point(r.Left,mid.Y),true,false);
                g.BezierTo(new Point(r.Left+.75*r.Width,mid.Y),new Point(mid.X,r.Bottom),r.BottomRight,true,false);
            }else{
                g.LineTo(new Point(r.Left,mid.Y),true,false);g.LineTo(r.BottomRight,true,false);
            }
        }
        geo.Freeze();dc.DrawGeometry(null,pen,geo);
    }
    static void HighlightArea(DrawingContext dc,Mark m,Brush b)
    {
        var r=m.Box;double inset=Math.Min(m.Style.Inset,Math.Max(0,(Math.Min(r.Width,r.Height)-1)/2));
        r.Inflate(-inset,-inset);
        int radius=m.Style.HighlightShape==1?m.Style.Radius:0;
        Geometry region=m.Style.HighlightShape==2?new EllipseGeometry(r):new RectangleGeometry(r,radius,radius);
        dc.PushOpacity(.42);dc.DrawGeometry(b,null,region);dc.Pop();
        if(m.Style.HighlightBorder)dc.DrawGeometry(null,StyledPen(m.Style.SeparateColors?Brush(m.Style.Border):b,m),region);
    }
    static Brush MarkFill(Mark m,Brush b)
    {
        Brush fill=m.Style.SeparateColors?Brush(m.Style.Background):b;
        if(m.Style.Gradient&&fill is SolidColorBrush solid){
            var c=solid.Color;
            var lighter=Color.FromArgb(c.A,Clamp(c.R*.58+107),Clamp(c.G*.58+107),Clamp(c.B*.58+107));
            return new LinearGradientBrush(lighter,c,90);
        }
        return fill;
    }
    void SoftObject(DrawingContext dc,Mark m,bool shadow)
    {
        var style=m.Style;int blur=shadow?style.ShadowBlur:style.Feather;
        var r=m.Box;
        if(m.Path is {Count:>0})foreach(var p in m.Path)r.Union(p);
        int gap=4+2*blur+(int)Math.Ceiling(Math.Max(m.Size*1.3,Math.Max(m.Line*4,m.Style.Outline*2)));
        r.Inflate(gap,gap);r.Intersect(new Rect(-gap,-gap,W+2*gap,H+2*gap));
        if(r.IsEmpty)return;
        int x=(int)Math.Floor(r.X),y=(int)Math.Floor(r.Y);
        int w=Math.Max(1,(int)Math.Ceiling(r.Right)-x),h=Math.Max(1,(int)Math.Ceiling(r.Bottom)-y);
        if((long)w*h>21000000){if(!shadow)DrawCore(dc,m);return;}
        var plane=Raster(w,h,d=>{
            d.PushTransform(new TranslateTransform(-x,-y));DrawCore(d,m);d.Pop();
        });
        var data=Pixels(plane);
        for(int i=0;i<data.Length;i+=4){
            for(int k=0;k<3;k++)data[i+k]=Clamp(data[i+k]*data[i+3]/255d);
        }
        if(blur>0)BoxBlur(data,w,h,blur);
        for(int i=0;i<data.Length;i+=4){
            if(shadow){data[i]=46;data[i+1]=32;data[i+2]=23;data[i+3]=Clamp(data[i+3]*style.ShadowStrength/100d);}
            else if(data[i+3]!=0)for(int k=0;k<3;k++)data[i+k]=Clamp(data[i+k]*255d/data[i+3]);
        }
        dc.DrawImage(Pixels(data,w,h),new Rect(x+(shadow?style.ShadeX??style.Depth:0),y+(shadow?style.Depth:0),w,h));
    }
    static bool AdvancedValid(Appearance s)
    {
        bool ValidColor(string x){if(x==null||!x.StartsWith('#'))return false;_=Brush(x);return true;}
        return s.Arc is >=-220 and <=220&&s.VerticalText is >=0 and <=2&&s.Join is >=0 and <=2&&s.Pattern is >=0 and <=4&&s.Bracket is >=0 and <=3&&
            s.HighlightShape is >=0 and <=2&&s.Inset is >=0 and <=128&&s.ShadowBlur is >=0 and <=64&&s.Feather is >=0 and <=64&&
            (s.ShadeX is null or >=-100 and <=100)&&s.Depth is >=-100 and <=100&&s.BadgeRadius is >=0 and <=1000&&ValidColor(s.Fore)&&ValidColor(s.Border);
    }
}
