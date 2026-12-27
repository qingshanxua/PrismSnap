using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
namespace PrismSnap;
partial class Test
{
    [DllImport("user32.dll",EntryPoint="DrawIconEx")]
    static extern bool ReferenceCursor(IntPtr context,int x,int y,IntPtr icon,int width,int height,int frame,IntPtr background,int flags);

    [DllImport("user32.dll",EntryPoint="LoadCursorFromFileW",CharSet=CharSet.Unicode)]
    static extern IntPtr LoadSampleCursor(string name);
    [DllImport("user32.dll",EntryPoint="DestroyCursor")]
    static extern bool ReleaseSampleCursor(IntPtr cursor);
    [StructLayout(LayoutKind.Sequential)]
    struct CanvasRect{public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")] static extern int FillRect(IntPtr dc,ref CanvasRect rect,IntPtr brush);
    [DllImport("gdi32.dll")] static extern IntPtr GetStockObject(int index);
    [DllImport("gdi32.dll")] static extern uint SetDCBrushColor(IntPtr dc,uint color);
    static void CursorProof()
    {
        const int width=256,height=200;
        var area=new Rectangle(-182,-50,width,height);
        var location=new Point(-85,41);
        int[] Render(IntPtr handle,bool shown,Point? knownOrigin=null)
        {
            using var image=new Bitmap(width,height,PixelFormat.Format32bppRgb);
            using(var g=Graphics.FromImage(image)){
                g.Clear(Color.FromArgb(39,136,174));
                if(knownOrigin is Point p){
                    var dc=g.GetHdc();
                    try{var rect=new CanvasRect{Right=width,Bottom=height};SetDCBrushColor(dc,0xae8827);
                        if(FillRect(dc,ref rect,GetStockObject(18))==0)throw new Exception("reference fill failed");
                        if(!ReferenceCursor(dc,p.X,p.Y,handle,0,0,0,IntPtr.Zero,3))throw new Exception("reference render failed");}
                    finally{g.ReleaseHdc(dc);}
                }
            }
            if(knownOrigin==null&&Desktop.PaintCursor(image,area,handle,location,shown)!=(shown&&handle!=IntPtr.Zero))
                throw new Exception("cursor visibility mismatch");
            return Pixels(image).Select(v=>v&0xffffff).ToArray();
        }
        var background=Render(IntPtr.Zero,true);
        Check(background.All(x=>x==0x2788ae)&&Render(Cursors.Arrow.Handle,false).SequenceEqual(background),"null/hidden cursor leaves every RGB pixel unchanged");
        foreach(var (name,c) in new[]{("arrow",Cursors.Arrow),("hand",Cursors.Hand),("text",Cursors.IBeam),("cross",Cursors.Cross),("busy",Cursors.WaitCursor)}){
            var actual=Render(c.Handle,true);
            var expected=Render(c.Handle,true,new Point(location.X-area.Left-c.HotSpot.X,location.Y-area.Top-c.HotSpot.Y));
            if(!actual.SequenceEqual(expected)){
                string BoundsOf(int[] data){
                    var pts=Enumerable.Range(0,data.Length).Where(i=>data[i]!=0x2788ae).ToArray();
                    return pts.Length==0?"none":$"{pts.Length} at {pts.Min(p=>p%width)},{pts.Min(p=>p/width)}..{pts.Max(p=>p%width)},{pts.Max(p=>p/width)}";
                }
                var delta=Enumerable.Range(0,actual.Length).Where(i=>actual[i]!=expected[i]).ToArray();
                Console.WriteLine($"cursor {name} size {c.Size} hot {c.HotSpot}, actual {BoundsOf(actual)}, expected {BoundsOf(expected)}, differences {delta.Length}");
                Console.WriteLine(string.Join(" ",delta.Take(10).Select(i=>$"{i%width},{i/width}: {actual[i]:X6}/{expected[i]:X6}")));
            }
            bool ok=actual.SequenceEqual(expected);
            var different=actual.Count(v=>v!=0x2788ae);
            string extra=$" ({different} visible system pixels)";
            string sample=name switch{"arrow"=>"aero_arrow.cur","hand"=>"aero_link.cur","busy"=>"aero_busy.ani","text"=>"beam_r.cur",_=>"cross_r.cur"};
            var path=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Cursors",sample);
            if(System.IO.File.Exists(path)){
                var handle=LoadSampleCursor(path);
                if(handle==IntPtr.Zero)throw new Exception("Load "+sample);
                try{
                    using var loaded=new Cursor(handle);
                    var hotspot=loaded.HotSpot;
                    var original=Render(handle,true,new Point(location.X-area.Left-hotspot.X,location.Y-area.Top-hotspot.Y));
                    var captured=Render(handle,true);
                    int count=captured.Count(v=>v!=0x2788ae);
                    extra+=$" ({sample} {count} pixels at {hotspot.X},{hotspot.Y})";
                    ok&=count>=10&&original.SequenceEqual(captured);
                    if(!ok)Console.WriteLine(extra);
                }finally{ReleaseSampleCursor(handle);}
            }else ok&=different>=10;
            Check(ok,"cursor "+name+" aligned with Windows hotspot in negative coordinates"+extra);
        }
    }
}
