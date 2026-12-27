using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using Pixels=System.Drawing.Rectangle;
using Pixel=System.Drawing.Point;

namespace PrismSnap;

internal static class DisplayArea
{
    internal static Rect FromPixels(Pixels box,double dpi)
    {
        if(!double.IsFinite(dpi)||dpi<=0)dpi=1;
        return new Rect(box.X/dpi,box.Y/dpi,box.Width/dpi,box.Height/dpi);
    }
    internal static Rect For(Window window)
    {
        var hwnd=new WindowInteropHelper(window).Handle;
        if(hwnd==IntPtr.Zero)return SystemParameters.WorkArea;
        var scale=VisualTreeHelper.GetDpi(window).DpiScaleX;
        return FromPixels(Screen.FromHandle(hwnd).WorkingArea,scale);
    }
    internal static Point Fraction(Rect area,Size size,Point position)
    {
        static double Ratio(double offset,double extent)=>extent<=0?0:Math.Clamp(offset/extent,0,1);
        return new Point(Ratio(position.X-area.Left,area.Width-size.Width),Ratio(position.Y-area.Top,area.Height-size.Height));
    }
    internal static Point At(Rect area,Size size,Point factor)
    {
        static double Valid(double n)=>double.IsFinite(n)?Math.Clamp(n,0,1):0;
        return new Point(area.Left+Math.Max(0,area.Width-size.Width)*Valid(factor.X),
            area.Top+Math.Max(0,area.Height-size.Height)*Valid(factor.Y));
    }
    internal static bool Relocate(Window win,Screen screen,Point factor)
    {
        var hwnd=new WindowInteropHelper(win).Handle;if(hwnd==IntPtr.Zero)return false;
        var bounds=screen.WorkingArea;
        // Use native pixel positions for monitor crossing. Recalculate after the DPI transition.
        for(int k=0;k<2;k++){
            win.UpdateLayout();
            var scale=VisualTreeHelper.GetDpi(win).DpiScaleX;
            var px=At(FromPixels(bounds,1),new Size(win.ActualWidth*scale,win.ActualHeight*scale),factor);
            if(!Desktop.SetWindowPos(hwnd,IntPtr.Zero,(int)Math.Round(px.X),(int)Math.Round(px.Y),0,0,0x215))return false;
        }
        return true;
    }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Pixel pt,uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int type,out uint dx,out uint dy);
    internal static int ScaleAt(Pixel point,int fallback)
    {
        try{
            var monitor=MonitorFromPoint(point,2);
            if(monitor!=IntPtr.Zero&&GetDpiForMonitor(monitor,0,out uint dx,out _)==0&&dx>0)return (int)dx;
        }catch(EntryPointNotFoundException){}catch(DllNotFoundException){}
        return fallback;
    }
}
