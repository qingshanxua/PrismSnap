using System;
using System.Drawing;
using System.Linq;

namespace PrismSnap;

// A rectangular desktop may include uncovered pixels (portrait displays,
// different heights, or an L-shaped arrangement). Only read real displays.
internal static class ScreenFrame
{
    internal delegate void CopyPixels(Graphics g,Rectangle source,Point destination);
    static void ReadDesktop(Graphics g,Rectangle source,Point destination)=>
        g.CopyFromScreen(source.Location,destination,source.Size,CopyPixelOperation.SourceCopy);

    internal static void Draw(ScreenLayout layout,Graphics target,Rectangle region,CopyPixels? copy=null)
    {
        copy??=ReadDesktop;
        foreach(var d in layout.Displays){
            if(!d.Bounds.Contains(region))continue;
            copy(target,region,Point.Empty);return;
        }
        target.Clear(Color.Black);
        bool visible=false;
        foreach(var d in layout.Displays){
            var part=Rectangle.Intersect(region,d.Bounds);
            if(part.Width<=0||part.Height<=0)continue;
            copy(target,part,new Point(part.X-region.X,part.Y-region.Y));
            visible=true;
        }
        if(!visible)throw new InvalidOperationException("选区已离开屏幕，请重新选择。");
    }
}

// Capture permissions in the UI refer to the footprint and to the display
// which was selected. Equal rectangle coordinates alone are not enough when
// a monitor is removed, replaced, or moved while a job is waiting.
internal sealed class ScreenFootprint
{
    readonly Rectangle area;
    readonly bool whole,work;
    readonly CaptureDisplay[] displays;
    internal ScreenFootprint(ScreenLayout original,Rectangle region,bool all=false,bool taskbar=false)
    {
        whole=all;work=taskbar;area=all?original.All:region;
        if(original.Clip(area)!=area)throw new InvalidOperationException("选区已离开屏幕，请重新选择。");
        displays=original.Displays.Where(d=>d.Bounds.IntersectsWith(area)).ToArray();
    }
    internal bool Matches(ScreenLayout current)
    {
        if(whole&&area!=current.All||!current.All.Contains(area))return false;
        int total=0;
        foreach(var d in current.Displays){
            if(!d.Bounds.IntersectsWith(area))continue;
            total++;
            bool found=false;
            foreach(var old in displays){
                if(old.Id!=d.Id||old.Bounds!=d.Bounds||work&&old.Work!=d.Work)continue;
                found=true;break;
            }
            if(!found)return false;
        }
        return total==displays.Length;
    }
    internal void Check(ScreenLayout current,string message)
    {
        if(!Matches(current))throw new InvalidOperationException(message);
    }
}
