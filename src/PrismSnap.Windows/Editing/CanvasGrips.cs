using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace PrismSnap;
public partial class Artboard
{
    readonly Canvas canvasGrips=new();
    bool showCanvasGrips=false,moveWithAlt;
    int gripCount=8;
    readonly Thumb[] grips=new Thumb[8];
    internal int VisibleGripCount=>!showCanvasGrips?0:gripCount;
    void GripLayout()
    {
        if(grips[0]==null)return;
        bool visible=showCanvasGrips&&videoPlate==null;
        canvasGrips.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        var pts=Corners(new Rect(0,0,canvasGrips.ActualWidth,canvasGrips.ActualHeight));
        for(int i=0;i<8;i++)
        {
            var thumb=grips[i];
            thumb.Visibility=gripCount==4&&i%2==1?Visibility.Collapsed:Visibility.Visible;
            int dx=i is 0 or 6 or 7?-1:i is 2 or 3 or 4?1:0;
            int dy=i is 0 or 1 or 2?-1:i is 4 or 5 or 6?1:0;
            Canvas.SetLeft(thumb,pts[i].X-5+dx*6);
            Canvas.SetTop(thumb,pts[i].Y-5+dy*6);
        }
    }
    internal static (int width,int height,int offsetX,int offsetY) ExpandBounds(int w,int h,int edge,int dx,int dy)
    {
        bool left=edge is 0 or 6 or 7,top=edge is 0 or 1 or 2;
        int width=Math.Clamp(w+(left?-dx:edge is 2 or 3 or 4?dx:0),1,100000);
        int height=Math.Clamp(h+(top?-dy:edge is 4 or 5 or 6?dy:0),1,100000);
        return (width,height,left?width-w:0,top?height-h:0);
    }
    internal void ExtendGrip(int side,int dx,int dy)
    {
        var (w,h,x,y)=ExpandBounds(W,H,side,dx,dy);
        if(w==W&&h==H)return;
        CheckSize(w,h);
        var moved=Images.WithResolution(Raster(w,h,dc=>dc.DrawImage(source,new Rect(x,y,W,H))),source.DpiX);
        Cancel();SavePoint();
        source=moved;
        marks=marks.Select(m=>m.Translate(new Vector(x,y))).ToList();
        ClearPick();Notify();
    }
    FrameworkElement WithGrips()
    {
        var layer=new Grid();layer.Children.Add(view);layer.Children.Add(canvasGrips);
        canvasGrips.SizeChanged+=(_,_)=>GripLayout();
        var outline=new Border{BorderBrush=Accent,BorderThickness=new Thickness(1.2),Background=Brush("#1812A38E"),Visibility=Visibility.Collapsed,IsHitTestVisible=false};
        canvasGrips.Children.Add(outline);
        var cursors=new[]{Cursors.SizeNWSE,Cursors.SizeNS,Cursors.SizeNESW,Cursors.SizeWE};
        for(int i=0;i<8;i++)
        {
            int key=i;
            var thumb=grips[i]=new Thumb{Width=10,Height=10,Cursor=cursors[i%4],ToolTip="拖动调整画布边界，空白区域为透明",Background=Brushes.White,BorderBrush=Brush("#849CA5"),BorderThickness=new Thickness(1)};
            canvasGrips.Children.Add(thumb);
            double x=0,y=0;
            thumb.DragStarted+=(_,_)=>{x=0;y=0;};
            thumb.DragDelta+=(_,e)=>{
                x+=e.HorizontalChange/zoom;y+=e.VerticalChange/zoom;
                var s=ExpandBounds(W,H,key,(int)Math.Round(x),(int)Math.Round(y));
                Canvas.SetLeft(outline,-s.offsetX*zoom);Canvas.SetTop(outline,-s.offsetY*zoom);
                outline.Width=s.width*zoom;outline.Height=s.height*zoom;outline.Visibility=Visibility.Visible;
                status.Text=$"调整画布   {s.width} × {s.height} px";
            };
            thumb.DragCompleted+=(_,e)=>{
                outline.Visibility=Visibility.Collapsed;
                if(!e.Canceled)Guard(()=>ExtendGrip(key,(int)Math.Round(x),(int)Math.Round(y)));
            };
        }
        GripLayout();return layer;
    }
}
