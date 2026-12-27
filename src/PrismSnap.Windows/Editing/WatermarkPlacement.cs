using System;
using System.Windows;
using System.Windows.Media.Imaging;
namespace PrismSnap;
internal readonly record struct WatermarkPlacement(Rect Target, Rect Range, Vector OutputOffset)
{
    internal static WatermarkPlacement Compute(BitmapSource source,BitmapSource mark,EdgePlan p,double scale)
    {
        int S(int n)=>n==0?0:Math.Sign(n)*Math.Max(1,(int)Math.Round(Math.Abs(n)*scale));
        int w=source.PixelWidth,h=source.PixelHeight;
        int gap=Math.Clamp(S(p.Inset),0,(Math.Min(w,h)-1)/2);
        double factor=Math.Min((w-2*gap)*(p.OriginalPixels?1:Math.Clamp(p.Size,1,100)/100d)/mark.PixelWidth,(h-2d*gap)/mark.PixelHeight);
        if(p.OriginalPixels)factor=Math.Min(factor,scale);
        int ww=Math.Max(1,(int)Math.Round(mark.PixelWidth*factor)),hh=Math.Max(1,(int)Math.Round(mark.PixelHeight*factor));
        var range=new Rect(gap,gap,Math.Max(0,w-2*gap-ww),Math.Max(0,h-2*gap-hh));
        double cx=p.Anchor==9?Math.Clamp(p.FreeX,0,1):p.Anchor%3*.5;
        double cy=p.Anchor==9?Math.Clamp(p.FreeY,0,1):p.Anchor/3*.5;
        var target=new Rect(gap+Math.Round(range.Width*cx),gap+Math.Round(range.Height*cy),ww,hh);
        int border=p.Outline?S(p.Thickness):0;
        int pad=2*((S(p.Blur)+1)/2);
        return new(target,range,new Vector(border+(p.Shadow?Math.Max(0,pad-S(p.DepthX)):0),border+(p.Shadow?Math.Max(0,pad-S(p.DepthY)):0)));
    }
    internal double RelativeWidth=>100*Target.Width/(Range.Width+Target.Width);
    internal Point Midpoint=>Target.TopLeft+new Vector(Target.Width*.5,Target.Height*.5);
    internal void Resize(BitmapSource source,BitmapSource mark,EdgePlan p,double scale,int percent,bool original,bool keepCorner=false)
    {
        // Keep the exact source width when an integer percentage cannot represent it.
        p.OriginalPixels=original;
        if(!original)p.Size=Math.Clamp(percent,1,100);
        var after=Compute(source,mark,p,scale);
        if(original)p.Size=Math.Clamp((int)Math.Round(after.RelativeWidth),1,100);
        if(keepCorner)after.Position(p,Target.TopLeft);else after.Center(p,Midpoint);
    }
    internal void DragCorner(BitmapSource source,BitmapSource mark,EdgePlan p,double scale,Point point)
    {
        // Project onto the artwork diagonal and keep the opposite corner fixed.
        var edge=Target.BottomRight-Target.TopLeft;
        var factor=Vector.Multiply(point-Target.TopLeft,edge)/Math.Max(1,edge.LengthSquared);
        double max=Math.Min((Range.Right+Target.Width-Target.Left)/Target.Width,
                            (Range.Bottom+Target.Height-Target.Top)/Target.Height);
        int ceiling=Math.Clamp((int)Math.Floor(max*RelativeWidth+.00001),1,100);
        Resize(source,mark,p,scale,Math.Min(ceiling,(int)Math.Round(Math.Clamp(factor,0,max)*RelativeWidth)),false,true);
    }
    internal Point ToDisplay(Point input,Size viewport,BitmapSource result)
    {
        double k=Math.Min(viewport.Width/result.PixelWidth,viewport.Height/result.PixelHeight);
        return new Point((input.X+OutputOffset.X)*k+(viewport.Width-result.PixelWidth*k)*.5,
            (input.Y+OutputOffset.Y)*k+(viewport.Height-result.PixelHeight*k)*.5);
    }
    internal Point ToInput(Point display,Size viewport,BitmapSource result)
    {
        double k=Math.Min(viewport.Width/result.PixelWidth,viewport.Height/result.PixelHeight);
        double x=(display.X-(viewport.Width-result.PixelWidth*k)*.5)/k;
        double y=(display.Y-(viewport.Height-result.PixelHeight*k)*.5)/k;
        return new Point(x-OutputOffset.X,y-OutputOffset.Y);
    }
    internal void Position(EdgePlan p,Point topLeft)
    {
        p.Anchor=9;
        p.FreeX=Range.Width<=0?.5:Math.Clamp((topLeft.X-Range.Left)/Range.Width,0,1);
        p.FreeY=Range.Height<=0?.5:Math.Clamp((topLeft.Y-Range.Top)/Range.Height,0,1);
    }
    internal void Center(EdgePlan p,Point center)=>Position(p,new Point(center.X-Target.Width*.5,center.Y-Target.Height*.5));
}
