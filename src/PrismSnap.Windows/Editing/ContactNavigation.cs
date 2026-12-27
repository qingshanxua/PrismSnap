using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace PrismSnap;

// WPF's manipulation deltas are smoothed over several presentation frames.
// A fast lift may otherwise drop part of the final scale. Map actual contacts
// from their original midpoint, so pan + zoom is independent of frame rate.
internal sealed class ContactNavigation
{
    readonly ScrollViewer frame;
    readonly FrameworkElement picture;
    readonly Func<bool> navigate,pan;
    readonly Func<double> readZoom;
    readonly Action<double> zoom;
    readonly Action? tap;
    readonly Action<Vector,int>? swipe;
    readonly Dictionary<TouchDevice,Point> active=new();
    Point start,anchor;
    double spacing,initial;
    bool moved,changed;
    long began;
    int fingers;
    DispatcherOperation? update;
    public ContactNavigation(ScrollViewer frame,FrameworkElement picture,Func<bool> navigate,Func<bool> pan,
        Func<double> readZoom,Action<double> zoom,Action? tap=null,Action<Vector,int>? swipe=null)
    {
        this.frame=frame;this.picture=picture;this.navigate=navigate;this.pan=pan;
        this.readZoom=readZoom;this.zoom=zoom;this.tap=tap;this.swipe=swipe;
        frame.PreviewTouchDown+=Down;
        frame.PreviewTouchMove+=Move;
        frame.PreviewTouchUp+=Up;
        frame.LostTouchCapture+=Lost;
        frame.Unloaded+=(_,_)=>Clear();
    }
    static bool OutsideSurface(object target,ScrollViewer frame)
    {
        for(var element=target as Visual;element!=null&&element!=frame;element=VisualTreeHelper.GetParent(element) as Visual)
            if(element is ScrollBar or Thumb or TextBoxBase or ButtonBase)return true;
        return false;
    }
    (Point point,double distance) Contacts()
    {
        var a=active.Values.First();
        if(active.Count<2)return (a,0);
        var b=active.Values.Skip(1).First();
        return (a+(b-a)*.5,(b-a).Length);
    }
    void Begin()
    {
        if(active.Count is 0 or >2)return;
        frame.UpdateLayout();
        (start,spacing)=Contacts();
        initial=readZoom();
        var p=frame.TranslatePoint(start,picture);
        anchor=new Point(p.X/Math.Max(1,picture.ActualWidth),p.Y/Math.Max(1,picture.ActualHeight));
        changed=false;
    }
    void Down(object? sender,TouchEventArgs e)
    {
        if(active.Count==0&&(!navigate()||OutsideSurface(e.OriginalSource,frame)))return;
        if(!e.TouchDevice.Capture(frame))return;
        e.Handled=true;
        Flush();
        if(active.Count==0){began=Environment.TickCount64;fingers=0;moved=false;}
        active[e.TouchDevice]=e.GetTouchPoint(frame).Position;
        fingers=Math.Max(fingers,active.Count);
        Begin();
    }
    void Note(TouchEventArgs e)
    {
        e.Handled=true;
        Point p=e.GetTouchPoint(frame).Position;
        if(active[e.TouchDevice]!=p)changed=true;
        active[e.TouchDevice]=p;
        if(active.Count>1||(p-start).Length>=7)moved=true;
    }
    void Move(object? sender,TouchEventArgs e)
    {
        if(!active.ContainsKey(e.TouchDevice))return;
        Note(e);
        if(update==null&&changed)
            update=frame.Dispatcher.BeginInvoke(DispatcherPriority.Render,new Action(()=>{update=null;Apply();}));
    }
    void Apply()
    {
        if(!changed||active.Count is 0 or >2||!picture.IsLoaded)return;
        changed=false;
        var (focus,distance)=Contacts();
        if(active.Count==2){
            if(spacing<5){if(distance>=5)Begin();return;}
            var desired=initial*Math.Max(3,distance)/spacing;
            if(double.IsFinite(desired)&&Math.Abs(desired-readZoom())>1e-6)zoom(desired);
        }else if(!pan()||(!moved&&tap!=null))return;
        frame.UpdateLayout();
        var actual=picture.TranslatePoint(new Point(anchor.X*picture.ActualWidth,anchor.Y*picture.ActualHeight),frame);
        var delta=actual-focus;
        if(!double.IsFinite(delta.X+delta.Y))return;
        frame.ScrollToHorizontalOffset(frame.HorizontalOffset+delta.X);
        frame.ScrollToVerticalOffset(frame.VerticalOffset+delta.Y);
    }
    void Flush()
    {
        update?.Abort();update=null;
        Apply();
    }
    void Up(object? sender,TouchEventArgs e)
    {
        if(!active.ContainsKey(e.TouchDevice))return;
        Note(e);Flush();
        var total=active[e.TouchDevice]-start;
        active.Remove(e.TouchDevice);
        if(e.TouchDevice.Captured==frame)e.TouchDevice.Capture(null);
        if(active.Count!=0){Begin();return;}
        if(fingers!=1)return;
        if(!moved&&Environment.TickCount64-began<400)tap?.Invoke();
        else swipe?.Invoke(total,fingers);
    }
    void Lost(object? sender,TouchEventArgs e)
    {
        if(!active.Remove(e.TouchDevice))return;
        // A capture transferred to another control must never produce a tap or a swipe.
        fingers=Math.Max(fingers,2);changed=false;
        Begin();
    }
    void Clear()
    {
        update?.Abort();update=null;
        var keys=active.Keys.ToArray();active.Clear();changed=false;
        foreach(var device in keys)if(device.Captured==frame)device.Capture(null);
    }
}
