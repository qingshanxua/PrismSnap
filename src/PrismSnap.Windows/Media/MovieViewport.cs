using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PrismSnap;
public partial class TimelineWindow
{
    // The preview is independent of the pan/zoom applied to the rendered movie.
    static readonly double[] PreviewScales = {0,.25,.5,.75,1,1.5,2,3,4,8};
    int scaleIndex;
    Point? panStart;
    Vector panOrigin;
    (double X,double Y,double Factor) beforeZoom;
    void InstallViewer()
    {
        Viewport.PreviewMouseWheel+=(_,e)=>{
            if(Keyboard.Modifiers!=ModifierKeys.Control||media.Width<=0||Mouse.Captured!=null)return;
            double scale=PreviewScales[scaleIndex];
            if(scale==0)scale=ViewportBox.ActualWidth*VisualTreeHelper.GetDpi(this).DpiScaleX/media.Width;
            var index=e.Delta>0?Array.FindIndex(PreviewScales,x=>x>scale+.0001):Array.FindLastIndex(PreviewScales,x=>x<scale-.0001);
            SetViewScale(Math.Clamp(index<0?PreviewScales.Length-1:index,1,PreviewScales.Length-1),e.GetPosition(ViewportBox),e.GetPosition(Viewport));
            e.Handled=true;
        };
        Viewport.PreviewMouseDown+=(_,e)=>{
            if(e.ChangedButton!=MouseButton.Middle||scaleIndex==0||media.Width==0||Mouse.Captured!=null)return;
            panStart=e.GetPosition(Viewport);
            panOrigin=new(Viewport.HorizontalOffset,Viewport.VerticalOffset);
            Viewport.Cursor=Cursors.ScrollAll;Viewport.CaptureMouse();e.Handled=true;
        };
        Viewport.PreviewMouseMove+=(_,e)=>{
            if(panStart is not Point anchor||!Viewport.IsMouseCaptured)return;
            var p=panOrigin-(e.GetPosition(Viewport)-anchor);
            Viewport.ScrollToHorizontalOffset(p.X);Viewport.ScrollToVerticalOffset(p.Y);e.Handled=true;
        };
        Viewport.PreviewMouseUp+=(_,e)=>{
            if(e.ChangedButton!=MouseButton.Middle||panStart==null)return;
            Viewport.ReleaseMouseCapture();e.Handled=true;
        };
        Viewport.LostMouseCapture+=(_,_)=>{panStart=null;Viewport.Cursor=null;};
        DpiChanged+=(_,_)=>{if(scaleIndex>0)SetViewScale(scaleIndex);};
    }
    void SetViewScale(int index,Point? content=null,Point? position=null)
    {
        scaleIndex=media.Width<=0?0:Math.Clamp(index,0,PreviewScales.Length-1);
        bool fit=scaleIndex==0;
        double scale=PreviewScales[scaleIndex];
        double ax=Math.Clamp((content?.X??(Viewport.HorizontalOffset+Viewport.ViewportWidth*.5))/Math.Max(1,ViewportBox.ActualWidth),0,1);
        double ay=Math.Clamp((content?.Y??(Viewport.VerticalOffset+Viewport.ViewportHeight*.5))/Math.Max(1,ViewportBox.ActualHeight),0,1);
        if(content==null&&ViewportBox.ActualWidth<=Viewport.ViewportWidth)ax=.5;
        if(content==null&&ViewportBox.ActualHeight<=Viewport.ViewportHeight)ay=.5;
        var dpi=VisualTreeHelper.GetDpi(this);
        Viewport.HorizontalScrollBarVisibility=Viewport.VerticalScrollBarVisibility=fit?ScrollBarVisibility.Disabled:ScrollBarVisibility.Auto;
        ViewportBox.Width=fit?double.NaN:media.Width*scale/dpi.DpiScaleX;
        ViewportBox.Height=fit?double.NaN:media.Height*scale/dpi.DpiScaleY;
        RenderOptions.SetBitmapScalingMode(ViewportBox,scale>=1?BitmapScalingMode.NearestNeighbor:BitmapScalingMode.HighQuality);
        ViewScaleButton.Content=fit?"适合 ▾":$"{scale*100:0}% ▾";
        if(!fit){
            Viewport.UpdateLayout();
            Viewport.ScrollToHorizontalOffset(ax*ViewportBox.Width-(position?.X??Viewport.ViewportWidth*.5));
            Viewport.ScrollToVerticalOffset(ay*ViewportBox.Height-(position?.Y??Viewport.ViewportHeight*.5));
        }else{Viewport.ScrollToHome();}
    }
    void ViewScaleMenu(object sender,RoutedEventArgs e)
    {
        if(media.Width==0){Info.Text="打开视频后可切换显示比例。";return;}
        var menu=new ContextMenu{PlacementTarget=ViewScaleButton,Placement=System.Windows.Controls.Primitives.PlacementMode.Top};
        foreach(int i in Enumerable.Range(0,PreviewScales.Length)){
            var item=new MenuItem{Header=i switch{0=>"适合窗口",4=>"原始像素  100%",_=>$"{100*PreviewScales[i]:0}%"},
                IsChecked=scaleIndex==i,InputGestureText=i==0?"Ctrl+0":i==4?"Ctrl+1":""};
            item.Click+=(_,_)=>SetViewScale(i);menu.Items.Add(item);
        }
        menu.IsOpen=true;
    }
    void DragZoom(Point p)
    {
        if(media.Width<=0||media.Height<=0)return;
        p=new(Math.Clamp(p.X,0,media.Width),Math.Clamp(p.Y,0,media.Height));
        double w=Math.Abs(p.X-from.X),h=Math.Abs(p.Y-from.Y);
        cx=Math.Clamp((p.X+from.X)/(2*media.Width),0,1);
        cy=Math.Clamp((p.Y+from.Y)/(2*media.Height),0,1);
        var factor=Math.Min(media.Width/Math.Max(.01,w),media.Height/Math.Max(.01,h));
        Zoom.Value=Math.Clamp(Math.Round(factor,1),1,20);
        UpdateFrame();
        Info.Text=$"裁取 {Frame.Width:0} × {Frame.Height:0} px    ·    {Zoom.Value:0.0} 倍"+(factor>20?"    已到 20 倍上限":"");
    }
    void CancelZoom()
    {
        zoomDrag=false;Ink.ReleaseMouseCapture();
        cx=beforeZoom.X;cy=beforeZoom.Y;Zoom.Value=beforeZoom.Factor;UpdateFrame();
    }
}
