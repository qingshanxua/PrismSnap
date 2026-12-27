using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;
using Wpf = System.Windows;
using WpfPixels = System.Windows.Media.PixelFormats;

namespace PrismSnap;

/// <summary>All bounds in this component use the physical virtual desktop coordinate space.</summary>
public static class Snip
{
    internal static Func<string,string> Caption=static s=>s;
    private static Selection? last;
    internal static Rectangle? LastBounds=>last?.Area;
    internal static int ScrollDelay=320;
    internal static bool Loupe=true,ThinLines=false;
    internal static Func<Size,Size?>? ChooseFixed {get;set;}
    internal static Func<BitmapSource?>? PasteForPin {get;set;}
    internal static bool UseTiny{get;set;}=true;
    internal static bool AcceptSize(int w,int h)=>w>0&&h>0&&(UseTiny||w>5&&h>5);
    internal static Instruments Instruments=new();
    internal static Func<Color,bool>? OnColor {get;set;}
    internal sealed record Selection(Rectangle Area, Point[]? Outline = null, Rectangle[]? Islands = null, bool Manual = false)
    {
        internal ScreenFootprint? Monitors {get;init;}
    }
    static Selection Remember(Selection selection,ScreenLayout layout,string mode)=>selection with{
        Monitors=new ScreenFootprint(layout,selection.Area,mode=="full",mode=="workarea")
    };
    static Rectangle Repeat(ScreenLayout layout){
        var choice=last??throw new InvalidOperationException("请先截取一次区域，再使用「上次区域」。");
        choice.Monitors?.Check(layout,"上次区域的屏幕已变更，请重新选择。");
        return layout.Clip(choice.Area);
    }

    public static Task<BitmapSource?> Take(string mode, bool cursor = false, int width = 800, int height = 600, IntPtr target = default)
        =>TakeOn(ScreenLayout.Current(),Desktop.Read,mode,cursor,width,height,target);

    internal static async Task<BitmapSource?> TakeOn(ScreenLayout layout,Func<Rectangle,bool,Bitmap> read,string mode, bool cursor = false, int width = 800, int height = 600, IntPtr target = default)
    {
        var bounds = layout.All;
        Rectangle direct = mode switch
        {
            "full" or "monitor" or "workarea" => layout.Direct(mode),
            "active" => Desktop.WindowBounds(target == IntPtr.Zero ? Desktop.GetForegroundWindow() : target),
            "last" => Repeat(layout),
            _ => Rectangle.Empty
        };
        if (mode is "full" or "monitor" or "workarea" or "active" or "last")
        {
            var area = Rectangle.Intersect(direct, bounds);
            if (area.Width <= 0 || area.Height <= 0)
                throw new InvalidOperationException("目标窗口不可见，请切换到需要捕获的窗口再试。");
            area=layout.Clip(area);
            using var image = read(area, cursor);
            if (mode == "last") return Extract(image, area, last! with { Area = area });
            last = Remember(new Selection(area),layout,mode);
            return Convert(image);
        }
        if (mode is not ("rect" or "pin" or "free" or "fixed" or "window" or "multi" or "scroll"))
            throw new ArgumentException($"未知截图模式 {mode}");
        Selection? selection;
        using (var bitmap = read(bounds, cursor && mode != "scroll"))
        using (var overlay = new CaptureOverlay(mode, bitmap, bounds, new Size(width, height)))
        {
            overlay.ShowDialog();
            if(overlay.PastedImage!=null)return overlay.PastedImage;
            selection = overlay.Result;
            if (selection is null) return null;
            last = Remember(selection,layout,mode);
            if (mode != "scroll") return Extract(bitmap, bounds, selection);
        }
        await Task.Delay(180);
        return await LongShot.Run(selection.Area, selection.Manual);
    }

    internal static Rectangle? PlanArea(ScreenLayout layout,string mode,int width,int height,
        Func<string,Size,Selection?>? select=null)
    {
        if(mode is "full" or "monitor" or "workarea")return layout.Clip(layout.Direct(mode));
        if(mode=="last")return Repeat(layout);
        if(mode is not ("rect" or "fixed" or "window"))throw new InvalidOperationException("未知的屏幕范围。");
        Selection? selected;
        if(select==null){
            using var bitmap=Desktop.Read(layout.All,false);
            using var overlay=new CaptureOverlay(mode,bitmap,layout.All,new Size(width,height));
            overlay.ShowDialog();selected=overlay.Result;
        }else selected=select(mode,new Size(width,height));
        if(selected==null)return null;
        var area=layout.Clip(selected.Area);
        last=Remember(selected with{Area=area},layout,mode);
        return area;
    }
    public static Task<Wpf.Rect?> Region(string mode="rect",int width=0,int height=0)
    {
        var bounds = Desktop.Bounds;
        using var bitmap = Desktop.Read(bounds, false);
        using var overlay = new CaptureOverlay(mode,bitmap,bounds,mode=="fixed"?new Size(width,height):Size.Empty);
        overlay.ShowDialog();
        var r = overlay.Result?.Area;
        return Task.FromResult<Wpf.Rect?>(r.HasValue
            ? new Wpf.Rect(r.Value.X, r.Value.Y, r.Value.Width, r.Value.Height) : null);
    }

    static FloatingRule? rule;
    internal static void CloseTools(){if(rule is {IsDisposed:false})rule.Close();rule=null;}
    internal static void MeasureOverlay(string measurement)
    {
        using var image=Desktop.Read(Desktop.Bounds,false);
        using var overlay=new CaptureOverlay(measurement=="area"?"ruler":measurement,image,Desktop.Bounds,Size.Empty);
        if(measurement=="area")overlay.RectangleMode();
        currentTool=overlay;
        try{overlay.ShowDialog();}
        finally{currentTool=null;}
        if(!string.IsNullOrEmpty(overlay.ClipboardResult))Forms.Clipboard.SetDataObject(overlay.ClipboardResult,true,6,45);
    }
    static CaptureOverlay? currentTool;
    internal static bool TriggerTool(string mode)=>currentTool?.Retrigger(mode)==true;
    internal static Func<Color?>? PickColorSource {get;set;}
    internal static Color? SampleScreenColor()
    {
        if(PickColorSource!=null)return PickColorSource();
        var bounds=Desktop.Bounds;
        using var bitmap=Desktop.Read(bounds,false);
        using var overlay=new CaptureOverlay("picker",bitmap,bounds,Size.Empty);
        overlay.ShowDialog();return overlay.SampledColor;
    }
    public static Task Utility(string mode)
    {
        if(mode=="ruler"){
            if(rule is not {IsDisposed:false}){rule=new FloatingRule(Instruments);rule.Show();}
            else if(rule.WindowState==Forms.FormWindowState.Minimized){rule.WindowState=Forms.FormWindowState.Normal;rule.Activate();}
            else CloseTools();
            return Task.CompletedTask;
        }
        if (mode is not ("picker" or "magnifier" or "crosshair" or "ruler" or "focus" or "angle"))
            throw new ArgumentException($"未知工具 {mode}");
        var bounds = Desktop.Bounds;
        bool again;
        do{
            again=false;
            using var bitmap = Desktop.Read(bounds,false);
            using var overlay = new CaptureOverlay(mode,bitmap,bounds,Size.Empty);
            currentTool=overlay;try{overlay.ShowDialog();}finally{currentTool=null;}
            if(overlay.PickedColor is {} c&&OnColor!=null)again=OnColor(c);
            else if(!string.IsNullOrEmpty(overlay.ClipboardResult))Forms.Clipboard.SetDataObject(overlay.ClipboardResult,true,6,45);
        }while(again);
        return Task.CompletedTask;
    }

    internal static BitmapSource Extract(Bitmap bitmap, Rectangle source, Selection result)
    {
        var area = result.Area;
        if (result.Outline == null && result.Islands == null)
        {
            if (area == source) return Convert(bitmap);
            using var crop = bitmap.Clone(new Rectangle(area.X - source.X, area.Y - source.Y, area.Width, area.Height), PixelFormat.Format32bppRgb);
            return Convert(crop);
        }
        using var masked = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(masked))
        {
            g.Clear(Color.Transparent);
            g.TranslateTransform(-area.X, -area.Y);
            if (result.Outline != null)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var tex = new TextureBrush(bitmap);
                tex.TranslateTransform(source.X, source.Y);
                g.FillPolygon(tex, result.Outline, FillMode.Winding);
            }
            else foreach (var part in result.Islands!)
                {
                    Rectangle r = Rectangle.Intersect(area, part);
                    if (r.Width <= 0 || r.Height <= 0) continue;
                    g.DrawImage(bitmap, r, new Rectangle(r.X - source.X, r.Y - source.Y, r.Width, r.Height), GraphicsUnit.Pixel);
                }
        }
        return Convert(masked, true);
    }

    internal static BitmapSource Convert(Bitmap bitmap, bool alpha = false)
    {
        var data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.ReadOnly, bitmap.PixelFormat);
        try
        {
            var output = BitmapSource.Create(bitmap.Width, bitmap.Height, 96, 96,
                alpha ? WpfPixels.Pbgra32 : WpfPixels.Bgr32, null, data.Scan0, data.Stride * data.Height, data.Stride);
            output.Freeze();
            return output;
        }
        finally { bitmap.UnlockBits(data); }
    }
}

internal static partial class Desktop
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RectI { public int L, T, R, B; public Rectangle Value => Rectangle.FromLTRB(L, T, R, B); }
    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo { public int Size, Flags; public IntPtr Cursor; public Point Position; }
    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo { public int IsIcon, X, Y; public IntPtr Mask, Color; }
    private delegate bool EnumCallback(IntPtr h, IntPtr param);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, int type);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RectI r);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback cb, IntPtr param);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr h, ref Point p);
    [DllImport("user32.dll")] private static extern IntPtr ChildWindowFromPointEx(IntPtr h, Point p, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RectI rect, int size);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr h, out IconInfo info);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, int frame, IntPtr bg, int flags);
    [DllImport("user32.dll")] public static extern bool SetWindowDisplayAffinity(IntPtr h, int affinity);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int width, int height, int flags);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    public static Rectangle Bounds => Forms.SystemInformation.VirtualScreen;
    public static Bitmap Read(Rectangle rect, bool cursor)
    {
        var image = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppRgb);
        try
        {
            using (var g = Graphics.FromImage(image))
                ScreenFrame.Draw(ScreenLayout.Current(),g,rect);
            CursorInfo ci = new() { Size = Marshal.SizeOf<CursorInfo>() };
            if (cursor && GetCursorInfo(ref ci))PaintCursor(image,rect,ci.Cursor,ci.Position,(ci.Flags&1)!=0);
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    internal static Rectangle WindowBounds(IntPtr h)
    {
        if (h == IntPtr.Zero || !IsWindowVisible(h) || IsIconic(h)) return Rectangle.Empty;
        if (DwmGetWindowAttribute(h, 9, out var r, 16) == 0 && r.Value.Width > 0) return r.Value;
        return GetWindowRect(h, out r) ? r.Value : Rectangle.Empty;
    }

    [DllImport("user32.dll",EntryPoint="GetWindowLongW",ExactSpelling=true)]
    static extern int WindowStyleBits(IntPtr h,int index);
    [DllImport("user32.dll")]static extern bool GetLayeredWindowAttributes(IntPtr h,out uint colorKey,out byte alpha,out uint flags);
    static bool PassesThrough(IntPtr h)
    {
        const int ExLayered=0x80000,ExTransparent=0x20;
        int style=WindowStyleBits(h,-20); // GWL_EXSTYLE
        if((style&ExLayered)==0)return false;
        if((style&ExTransparent)!=0)return true;
        return GetLayeredWindowAttributes(h,out _,out var alpha,out var flags)&&(flags&2)!=0&&alpha==0;
    }
    // Cache the top-level Z order before displaying the opaque selection window.
    internal static List<(IntPtr h, Rectangle box)> WindowStack()
    {
        var stack = new List<(IntPtr, Rectangle)>();
        EnumWindows((h, _) =>
        {
            var rect = WindowBounds(h);
            if (rect.Width > 0 && rect.Height > 0 && !PassesThrough(h) &&
                (DwmGetWindowAttribute(h, 14, out var cloaked, 4) != 0 || cloaked.L == 0))
                stack.Add((h, rect));
            return true;
        }, IntPtr.Zero);
        return stack;
    }

    internal static Rectangle Hit(List<(IntPtr h, Rectangle box)> stack, Point p, bool whole)
    {
        foreach (var (h, box) in stack)
        {
            if (!box.Contains(p)) continue;
            var result = Rectangle.Intersect(box, Bounds);
            if (whole) return result;
            var parent = h;
            for (var n = 0; n < 24; n++)
            {
                var q = p;
                if (!ScreenToClient(parent, ref q)) break;
                var child = ChildWindowFromPointEx(parent, q, 5);
                if (child == IntPtr.Zero || child == parent || !GetWindowRect(child, out var childRect)) break;
                var clipped = Rectangle.Intersect(result, childRect.Value);
                if (!clipped.Contains(p)) break;
                result = clipped;
                parent = child;
            }
            return result;
        }
        return Forms.Screen.FromPoint(p).Bounds;
    }
}
