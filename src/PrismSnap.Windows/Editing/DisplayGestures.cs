using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;

// Positions passed by WPF are DIPs. Pixel zoom is a ratio to the monitor, file DPI is metadata.
internal static class DisplayGestures
{
    internal static int Swipe(Vector delta,int fingers,bool fitted)
    {
        if(!fitted||fingers!=1||Math.Abs(delta.X)<65||Math.Abs(delta.X)<1.65*Math.Abs(delta.Y))return 0;
        return delta.X>0?-1:1;
    }
    internal static void Shift(ScrollViewer surface,FrameworkElement image,Point cursor,Vector offset,double scale,Action<double> applyZoom)
    {
        if(!double.IsFinite(scale)||scale<=0||!double.IsFinite(cursor.X+cursor.Y+offset.X+offset.Y))return;
        if(Math.Abs(scale-1)>.00001&&image.ActualWidth>0&&image.ActualHeight>0){
            // Map the same point before and after layout. This accounts for centered paper,
            // scrollbars and resize handles as well as the margin at the edge of the canvas.
            var p=surface.TranslatePoint(cursor,image);
            double u=p.X/image.ActualWidth,v=p.Y/image.ActualHeight;
            applyZoom(scale);surface.UpdateLayout();
            var now=image.TranslatePoint(new Point(u*image.ActualWidth,v*image.ActualHeight),surface);
            offset-=now-cursor;
        }
        surface.ScrollToHorizontalOffset(surface.HorizontalOffset-offset.X);
        surface.ScrollToVerticalOffset(surface.VerticalOffset-offset.Y);
    }
}
public partial class Artboard
{
    private double? testDisplayScale;
    private double ScreenScale=>testDisplayScale??VisualTreeHelper.GetDpi(this).DpiScaleX;
    protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi,newDpi);
        if(view==null||newDpi.DpiScaleX<=0)return;
        if(auto)Fit();else SetZoom(zoom*oldDpi.DpiScaleX/newDpi.DpiScaleX);
    }
    void AttachTouchControls()
    {
        _=new ContactNavigation(scroll,view,()=>tool is "move" or "pan",()=>true,()=>zoom,f=>SetZoom(f));
        // Keep WPF promotion for pen strokes and standard handling on other tools.
        scroll.IsManipulationEnabled=false;
        scroll.ManipulationStarting+=(_,e)=>{
            e.ManipulationContainer=scroll;
            e.Mode=ManipulationModes.Scale|ManipulationModes.Translate;
        };
        scroll.ManipulationDelta+=(_,e)=>{
            int fingers=e.Manipulators.Count();
            if(fingers==0)return;
            if(fingers<2&&tool!="pan"&&tool!="move"){
                // Hand a single finger back to normal stylus/mouse promotion for drawing.
                e.Cancel();return;
            }
            if(pressed||panning)Cancel();
            var d=e.DeltaManipulation;
            TouchDelta(fingers,e.ManipulationOrigin,d.Translation,d.Scale.X);e.Handled=true;
        };
    }
    void TouchDelta(int fingers,Point origin,Vector shift,double scale)
    {
        DisplayGestures.Shift(scroll,view,origin,shift,fingers>=2?scale:1,f=>SetZoom(zoom*f));
    }
    static void ScreenProof(Action<string,bool,string> verify)
    {
        var img=Images.Draw(3840,2160,dc=>{
            dc.DrawRectangle(Brushes.Teal,null,new Rect(100,100,200,100));
            dc.DrawRectangle(Brushes.Coral,null,new Rect(3839,2159,1,1));
        },Brushes.White);
        var canvas=new Artboard(img){Width=980,Height=640};
        canvas.Measure(new Size(980,640));canvas.Arrange(new Rect(0,0,980,640));canvas.UpdateLayout();
        var surface=canvas.scroll;
        foreach(var percent in new[]{100,125,150,175,200,225,250,300}){
            canvas.testDisplayScale=percent/100d;canvas.Run("100");canvas.UpdateLayout();
            double actual=canvas.view.ActualWidth*canvas.zoom*canvas.ScreenScale;
            bool pixel=Math.Abs(actual-3840)<.01&&canvas.zoomInfo.Text=="100%";
            canvas.Run("zoom.200");canvas.UpdateLayout();
            verify("display.dpi"+percent,pixel&&Math.Abs(canvas.view.ActualWidth*canvas.zoom*canvas.ScreenScale-7680)<.01&&canvas.zoomInfo.Text=="200%",
                $"模拟 {percent}% 缩放，原大宽度 {actual:0} 物理像素，放大两倍后为 7680");
        }
        canvas.testDisplayScale=1.5;canvas.Run("100");canvas.UpdateLayout();
        surface.ScrollToHorizontalOffset(470);surface.ScrollToVerticalOffset(270);canvas.UpdateLayout();
        var target=new Point(418,203);Point Here()=>surface.TranslatePoint(target,canvas.view);
        var seed=Here();canvas.TouchDelta(2,target,new Vector(0,0),1.5);canvas.UpdateLayout();
        var now=Here();verify("display.pinch",Math.Abs(canvas.zoom-1)<.001&&(now-seed).Length<2,$"双指放大 1.5 倍，触点所指像素漂移 {(now-seed).Length:0.###}");
        double left=surface.HorizontalOffset,top=surface.VerticalOffset;
        canvas.TouchDelta(1,target,new Vector(-42,30),2);canvas.UpdateLayout();
        verify("display.drag",Math.Abs(canvas.zoom-1)<.001&&Math.Abs(left+42-surface.HorizontalOffset)<1&&Math.Abs(top-30-surface.VerticalOffset)<1,"单指平移 42 × 30，不改变倍率");
        canvas.TouchDelta(2,target,new Vector(0,0),.5);canvas.UpdateLayout();
        verify("display.reduce",Math.Abs(canvas.zoom-.5)<.0001&&canvas.zoomInfo.Text=="75%","双指缩回至 75% 物理倍率");
        canvas.Fit();canvas.UpdateLayout();
        verify("display.fit",canvas.zoom*3840<=surface.ActualWidth&&canvas.zoom*2160<=surface.ActualHeight,"4K 画布适应小窗口");
        for(int i=0;i<96;i++)canvas.SavePoint();
        verify("memory.history",canvas.past.Count==80&&canvas.past.Select(s=>s.Image).Distinct().Count()==1,"对相同 4K 底图保存 96 个编辑历史，仅保留 80 项并共享一份底图");
        var rendered=canvas.Render();var corner=new byte[4];rendered.CopyPixels(new Int32Rect(3839,2159,1,1),corner,4,0);
        verify("display.4k",rendered.PixelWidth==3840&&rendered.PixelHeight==2160&&corner[0]==80&&corner[1]==127&&corner[2]==255&&corner[3]==255&&!canvas.Dirty,"平移及缩放不改动 4K 原图边界处的单个珊瑚色像素");
    }
}
