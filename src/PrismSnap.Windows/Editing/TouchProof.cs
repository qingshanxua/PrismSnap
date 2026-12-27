using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PrismSnap;

// Input is scoped to our own WPF presentation source. No OS-level input,
// native mouse/touch injection, hardware, clipboard, or desktop capture.
// https://learn.microsoft.com/dotnet/api/system.windows.input.touchdevice
internal sealed class Finger : TouchDevice, IDisposable
{
    readonly UIElement target;
    readonly PresentationSource host;
    TouchAction action;
    Point point;
    static int serial=290;
    public Finger(UIElement surface):base(++serial){
        target=surface;host=PresentationSource.FromVisual(surface)??throw new InvalidOperationException();
    }
    public override TouchPoint GetTouchPoint(IInputElement? relativeTo)
    {
        var p=target.TranslatePoint(point,relativeTo as UIElement??(UIElement)host.RootVisual);
        return new TouchPoint(this,p,new Rect(p.X-2,p.Y-2,4,4),action);
    }
    public override TouchPointCollection GetIntermediateTouchPoints(IInputElement? relativeTo)
         =>new(){GetTouchPoint(relativeTo)};
    public void Down(Point at){
        point=at;action=TouchAction.Down;SetActiveSource(host);Activate();ReportDown();
    }
    public void Move(Point at){point=at;action=TouchAction.Move;ReportMove();}
    public void Up(){
        if(!IsActive)return;
        try{action=TouchAction.Up;ReportUp();}
        finally{Deactivate();}
    }
    public void Dispose(){Up();}
    public static void Pump(int delay=42)
    {
        // Let WPF process its own touch hit testing, capture and manipulation frames.
        var frame=new DispatcherFrame();
        var tick=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(delay)};
        tick.Tick+=(_,_)=>{tick.Stop();frame.Continue=false;};
        tick.Start();try{Dispatcher.PushFrame(frame);}finally{tick.Stop();}
    }
    public static void Track(UIElement surface, Action<string> trace)
    {
        surface.AddHandler(UIElement.PreviewTouchDownEvent,new EventHandler<TouchEventArgs>((_,e)=>trace($"down {e.TouchDevice.Id} at {e.GetTouchPoint(surface).Position}")),true);
        surface.AddHandler(UIElement.PreviewTouchMoveEvent,new EventHandler<TouchEventArgs>((_,e)=>trace($"move {e.TouchDevice.Id} at {e.GetTouchPoint(surface).Position}")),true);
        surface.AddHandler(UIElement.PreviewTouchUpEvent,new EventHandler<TouchEventArgs>((_,e)=>trace($"up {e.TouchDevice.Id}")),true);
        surface.AddHandler(UIElement.ManipulationStartingEvent,new EventHandler<ManipulationStartingEventArgs>((_,e)=>trace("starting")),true);
        surface.AddHandler(UIElement.ManipulationDeltaEvent,new EventHandler<ManipulationDeltaEventArgs>((_,e)=>trace($"delta {e.Manipulators.Count()} t={e.DeltaManipulation.Translation} s={e.DeltaManipulation.Scale} at {e.ManipulationOrigin}")),true);
        surface.AddHandler(UIElement.ManipulationCompletedEvent,new EventHandler<ManipulationCompletedEventArgs>((_,e)=>trace($"done t={e.TotalManipulation.Translation} s={e.TotalManipulation.Scale}")),true);
    }
    public static void Prove(App app,string dir){
        var path=Directory.CreateDirectory(Path.Combine(dir,"touch")).FullName;
        using var checks=new StreamWriter(Path.Combine(path,"input.tsv")){AutoFlush=true};
        using var events=new StreamWriter(Path.Combine(path,"events.log")){AutoFlush=true};
        void Verify(string id,bool ok,string message){
            checks.WriteLine($"touch.{id}\t{(ok?"PASS":"FAIL")}\t{message}");
            if(!ok)throw new InvalidDataException(id+" "+message);
        }
        var before=app.P;app.P=new Preferences{Folder=dir,ConfirmClose=false};
        var desk=new Desk(app);
        try{
            desk.TouchProof(Verify,events.WriteLine);
            Artboard.TouchProof(Verify,events.WriteLine);
        }finally{
            desk.Docs.ForEach(d=>d.Editor.Dirty=false);desk.Close();app.P=before;
        }
    }
}

internal sealed partial class Desk
{
    internal void TouchProof(Action<string,bool,string> verify,Action<string> trace)
    {
        for(int k=0;k<3;k++)Add(Images.Draw(720+k*60,420,_=>{},k==1?Brushes.Teal:Brushes.WhiteSmoke));
        Pick(Group.ElementAt(1));
        FullPreview((win,step,scale,details,image,meta)=>{
            win.Opacity=0;win.ShowActivated=false;win.ShowInTaskbar=false;
            win.Show();win.UpdateLayout();Finger.Pump();
            var root=(Grid)win.Content;
            var bar=((Action<Vector,int>,Action,Border))root.Tag;
            var viewport=(ScrollViewer)root.Children[0];
            int current()=>((BitmapSource)image.Source).PixelWidth;
            Finger.Track(viewport,trace);
            using var a=new Finger(viewport);using var b=new Finger(viewport);
            Point center=new(viewport.ActualWidth*.5,viewport.ActualHeight*.42);
            void Tap(){a.Down(center);a.Up();Finger.Pump();}
            void Drag(double x,double y){
                a.Down(center);Finger.Pump();
                a.Move(center+new Vector(x/2,y/2));Finger.Pump();
                a.Move(center+new Vector(x,y));Finger.Pump();a.Up();Finger.Pump();
            }
            Tap();bool hidden=bar.Item3.Visibility==Visibility.Collapsed;
            Tap();verify("tap",hidden&&bar.Item3.Visibility==Visibility.Visible&&current()==780,"连续两次轻触，工具条隐藏后恢复");
            Drag(-120,10);bool next=current()==840;Drag(112,0);
            verify("swipe",next&&current()==780,"单指左滑到下一张，右滑返回");
            Drag(41,18);Drag(-115,100);
            verify("diagonal",current()==780&&bar.Item3.Visibility==Visibility.Visible,"短滑与斜滑维持当前页，控制条无误触");
            a.Down(center);Finger.Pump();a.Move(center-new Vector(58,0));Finger.Pump();
            a.Move(center);Finger.Pump();a.Up();Finger.Pump();
            verify("return",current()==780&&bar.Item3.Visibility==Visibility.Visible,"手指滑出后回到原点，工具条无误触");
            a.Down(center);Finger.Pump(465);a.Up();Finger.Pump();
            verify("hold",current()==780&&bar.Item3.Visibility==Visibility.Visible,"停留超过轻触时限后松开，工具条无误触");
            a.Down(center);a.Move(center-new Vector(90,0));a.Up();
            bool fast=current()==840;
            a.Down(center);a.Move(center+new Vector(90,0));a.Up();
            verify("fast",fast&&current()==780,"同一帧完成的快速短划可来回翻页");
            a.Down(center);a.Move(center-new Vector(90,0));a.Capture(null);a.Up();Finger.Pump();
            verify("lost",current()==780&&bar.Item3.Visibility==Visibility.Visible,"系统取消触点捕获后不翻页也不触发轻触");
            double fitted=image.Width;
            a.Down(center-new Vector(80,0));b.Down(center+new Vector(80,0));Finger.Pump();
            a.Move(center-new Vector(120,0));b.Move(center+new Vector(120,0));Finger.Pump();
            a.Up();b.Up();Finger.Pump();
            verify("pinch",Math.Abs(image.Width/fitted-1.5)<.02&&current()==780&&bar.Item3.Visibility==Visibility.Visible,
                $"双指横向放大 1.5 倍，实测 {image.Width/fitted:0.###}，保持当前页");
            Drag(-125,0);
            verify("guard",current()==780&&viewport.HorizontalOffset>0,"放大状态下横滑平移，不翻页");
            Tap();verify("post",bar.Item3.Visibility==Visibility.Collapsed&&current()==780,"双指操作后再次轻触仍有效");
        });
    }
}

public partial class Artboard
{
    internal static void TouchProof(Action<string,bool,string> verify,Action<string> trace)
    {
        var canvas=new Artboard(Images.Draw(1920,1080,d=>d.DrawEllipse(Brushes.Tomato,null,new Point(630,430),21,21),Brushes.WhiteSmoke)){testing=true};
        var host=new Window{Width=1000,Height=620,Content=canvas,ShowActivated=false,ShowInTaskbar=false,Opacity=0};
        try{
            host.Show();host.UpdateLayout();Finger.Pump();
            var area=canvas.scroll;
            Finger.Track(area,trace);
            canvas.Run("zoom.200");canvas.UpdateLayout();
            area.ScrollToHorizontalOffset(230);area.ScrollToVerticalOffset(160);canvas.UpdateLayout();
            var center=new Point(area.ActualWidth*.45,area.ActualHeight*.45);
            Point Here()=>area.TranslatePoint(center,canvas.view);
            double z=canvas.zoom;var anchor=Here();double before=area.HorizontalOffset;
            using var a=new Finger(area);using var b=new Finger(area);
            a.Down(center);Finger.Pump();a.Move(center-new Vector(75,0));Finger.Pump();a.Up();Finger.Pump();
            verify("drag",Math.Abs(area.HorizontalOffset-before-75)<1.5&&Math.Abs(z-canvas.zoom)<1e-6,
                $"编辑区单指向左移动 75，横向滚动量 {area.HorizontalOffset-before:0.##}");
            anchor=Here();
            void Resize(double from,double to){
                a.Down(center-new Vector(from,0));b.Down(center+new Vector(from,0));Finger.Pump();
                a.Move(center-new Vector(to,0));b.Move(center+new Vector(to,0));Finger.Pump();
                a.Up();b.Up();Finger.Pump();
            }
            Resize(68,102);
            verify("enlarge",Math.Abs(canvas.zoom/z-1.5)<.02&&(Here()-anchor).Length<2,
                $"张开手指，倍率 {canvas.zoom/z:0.###}，中心偏移 {(Here()-anchor).Length:0.##} 像素");
            Resize(102,68);
            verify("shrink",Math.Abs(canvas.zoom/z-1)<.02&&(Here()-anchor).Length<2,
                $"收拢手指，倍率 {canvas.zoom/z:0.###}，中心偏移 {(Here()-anchor).Length:0.##} 像素");
            anchor=Here();
            var move=new Vector(73,-31);
            a.Down(center-new Vector(92,0));b.Down(center+new Vector(92,0));Finger.Pump();
            a.Move(center-new Vector(138,0)+move);b.Move(center+new Vector(138,0)+move);
            Finger.Pump();a.Up();b.Up();Finger.Pump();
            var moved=area.TranslatePoint(center+move,canvas.view);
            verify("combined",Math.Abs(canvas.zoom/z-1.5)<.02&&(moved-anchor).Length<2.5,
                $"同时平移并放大，指间中点对应的图像坐标应稳定。偏移 {(moved-anchor).Length:0.###} 像素");
            double largest=0,maxScaleError=0;
            for(int k=0;k<16;k++){
                double angle=Math.PI*k/8;
                double factor=(k%2==0)?1.25:.8;
                var axis=new Vector(Math.Cos(angle)*83,Math.Sin(angle)*83);
                var shift=k%2==0?new Vector(-27.5,14.8):new Vector(27.5,-14.8);
                var known=Here();double baseZoom=canvas.zoom;
                a.Down(center-axis);b.Down(center+axis);
                var finish=center+shift;
                if(k%3==0){a.Move(finish-axis*factor);Finger.Pump(20);b.Move(finish+axis*factor);}
                else{b.Move(finish+axis*factor);a.Move(finish-axis*factor);}
                if(k%2==0){b.Up();a.Up();}else{a.Up();b.Up();}
                canvas.UpdateLayout();
                largest=Math.Max(largest,(area.TranslatePoint(finish,canvas.view)-known).Length);
                maxScaleError=Math.Max(maxScaleError,Math.Abs(canvas.zoom/baseZoom-factor));
            }
            verify("angles",largest<1.6&&maxScaleError<1e-5,
                $"16 个方向交替捏合与张开，含同帧松手、反序松手、错帧移动，最大偏移 {largest:0.###} 像素，最大倍率误差 {maxScaleError:G2}");
            canvas.PickTool("pen");bool drawing=area.IsManipulationEnabled;
            canvas.PickTool("pan");double fromPan=area.VerticalOffset;
            a.Down(center);a.Move(center-new Vector(0,40));a.Up();Finger.Pump();
            verify("pan",drawing&&!area.IsManipulationEnabled&&Math.Abs(area.VerticalOffset-fromPan-40)<1.5,
                $"从画笔切回平移，单帧竖向移动 40，实测 {area.VerticalOffset-fromPan:0.##}");
            verify("clean",!canvas.Dirty&&!canvas.HasMarks&&!canvas.pressed&&!canvas.panning&&DialogProof.Same(canvas.Render(),canvas.source),
                "没有添加意外标注、遗留按下状态或修改任何图像像素");
        }finally{host.Close();}
    }
}
