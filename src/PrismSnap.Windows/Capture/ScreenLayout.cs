using System;
using System.Drawing;
using System.Linq;
using Forms=System.Windows.Forms;

namespace PrismSnap;

// All boxes are physical pixels, including negative origins and taskbars
// attached to the left or top. Take a single snapshot for each operation.
internal sealed record CaptureDisplay(Rectangle Bounds,Rectangle Work,bool Primary=false,string Id="");
internal sealed record ScreenLayout(Rectangle All,CaptureDisplay[] Displays,Point Pointer)
{
    internal static ScreenLayout Current()=>new(Forms.SystemInformation.VirtualScreen,
        Forms.Screen.AllScreens.OrderByDescending(s=>s.Primary).Select(s=>new CaptureDisplay(s.Bounds,s.WorkingArea,s.Primary,s.DeviceName)).ToArray(),
        Forms.Cursor.Position);
    internal CaptureDisplay Active{
        get{
            foreach(var screen in Displays)if(screen.Bounds.Contains(Pointer))return screen;
            return Displays.FirstOrDefault(s=>s.Primary)??Displays.First();
        }
    }
    internal Rectangle Direct(string command)=>command switch{
        "full"=>All,"monitor"=>Active.Bounds,"workarea"=>Active.Work,
        _=>throw new ArgumentException("未知的屏幕范围。")
    };
    internal Rectangle Clip(Rectangle proposed){
        var result=Rectangle.Intersect(All,proposed);
        if(result.Width<1||result.Height<1||!Displays.Any(d=>d.Bounds.IntersectsWith(result)))
            throw new InvalidOperationException("选区已离开屏幕，请重新选择。");
        return result;
    }
}
