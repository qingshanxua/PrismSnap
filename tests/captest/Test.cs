using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Reflection;

using Point = System.Drawing.Point;
using Size = System.Drawing.Size;
namespace PrismSnap;
partial class Test {
    [DllImport("user32.dll")]static extern uint GetGuiResources(IntPtr process,uint flags);
    static int count;
    static void Check(bool ok, string tag) { if(!ok) throw new Exception(tag); Console.WriteLine($"PASS {tag}"); count++; }
    static int[] Pixels(BitmapSource b) { var data=new int[b.PixelWidth*b.PixelHeight]; b.CopyPixels(data,b.PixelWidth*4,0); return data; }
    static int[] Pixels(Bitmap b) { var data=new int[b.Width*b.Height]; var bits=b.LockBits(new Rectangle(0,0,b.Width,b.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb); Marshal.Copy(bits.Scan0,data,0,data.Length); b.UnlockBits(bits); return data; }
    static LongShot.Frame Frame(int[] data,int w,int h,int offset,int head,int foot) {
        int[] buffer=new int[w*h]; Array.Copy(data,w*offset,buffer,0,buffer.Length);
        Array.Fill(buffer,0xbc5fae,0,head*w); Array.Fill(buffer,0x45be93,(h-foot)*w,foot*w);
        return new LongShot.Frame(w,h,buffer);
    }
    [STAThread] static void Main(string[] args) { if(args.Contains("live")){ Actual();return;}
        if(args.Length==2&&args[0]=="cursor"){
            int n=int.Parse(args[1]);using var process=System.Diagnostics.Process.GetCurrentProcess();
            uint firstGdi=0,firstUser=0;
            for(int i=0;i<n;i++){
                Console.WriteLine("Case "+i);CursorProof();PatternCursor();
                if(i==0){firstGdi=GetGuiResources(process.Handle,0);firstUser=GetGuiResources(process.Handle,1);}
            }
            uint lastGdi=GetGuiResources(process.Handle,0),lastUser=GetGuiResources(process.Handle,1);
            Console.WriteLine($"Resources first/last GDI {firstGdi}/{lastGdi}, USER {firstUser}/{lastUser}");
            if(lastGdi>firstGdi+3||lastUser>firstUser+3)throw new Exception("Cursor resource growth");
            return;
        }
        int w=780,h=600;
        using var page=new Bitmap(w,4000,PixelFormat.Format32bppRgb);
        using(var g=Graphics.FromImage(page)) {
            g.Clear(Color.White);
            for(int i=0;i<125;i++){
               g.DrawString($"Test No. {i}  这是一段测试文字， 样例编号 {i} 的页面内容" + new string((char)(65+i%26),i%10),SystemFonts.DefaultFont!,Brushes.Black,22+i%3*5,i*31);
               g.FillRectangle(Brushes.Brown,455+i%12, i*31+4, 15+(i%4), 10);
            }
        }
        var px = Pixels(page);
        var stack=new LongShot.Stitch(Frame(px,w,h,0,72,36));
        int offset=0;
        foreach(int d in new[]{111,175,190,230,200,180,90,27,5}) {
           offset+=d;
           var frame=Frame(px,w,h,offset,72,36);
           int actual=LongShot.Offset(stack.Previous,frame);
           Check(actual==d,$"Text page w/header+footer, displacement {d}, got {actual}");
           stack.Add(frame,d);
        }
        var built=stack.Finish();
        Check(built.PixelHeight==offset+h,"height");
        Check(Pixels(built).SequenceEqual(Frame(px,w,h+offset,0,72,36).Pixels),"pixel integrity with floating header and footer");
        Check(LongShot.Offset(stack.Previous,stack.Previous)==0,"unchanged frame");
        var rnd=new Random(1337);
        for(int i=0;i<px.Length;i++) px[i]=rnd.Next(0xffffff);
        var a=Frame(px,w,h,0,0,0);
        foreach(int d in new[] {1,64,221,300,424,500}) {
            var b=Frame(px,w,h,d,0,0);
            var actual=LongShot.Offset(a,b);
            Check(actual==d,$"Random content offset {d}, got {actual}");
        }
        Check(LongShot.Offset(a,Frame(px,w,h,800,0,0)) == -1, "reject unrelated content");
        Rectangle virtualScreen = new Rectangle(-221,-135,780,4000);
        var cropped=Snip.Extract(page,virtualScreen,new Snip.Selection(new Rectangle(-216,-120,20,30)));
        Check(cropped.PixelWidth==20 && cropped.PixelHeight==30,"negative coordinates crop");
        var island=new Rectangle(-211, -130,36,20);
        var r=Snip.Extract(page,virtualScreen,new Snip.Selection(new Rectangle(-221,-135,70,40),null,new[] {island}));
        Check(Pixels(r)[0]==0 && (uint)Pixels(r)[8*70+13]>>24==255, "multi mask alpha");
        var triangle=new Point[] {new Point(-211,-130),new Point(-191,-30),new Point(-131,-130)};
        var t=Snip.Extract(page,virtualScreen,new Snip.Selection(new Rectangle(-211,-130,81,101), triangle));
        Check(Pixels(t)[99*81+70]==0 && (uint)Pixels(t)[8*81+20]>>24==255,"free mask alpha");
        Check(Pixels(t).Select((v,i)=>(v,i)).Where(x=>(uint)x.v>>24==255).All(x=>(x.v&0xffffff)==(page.GetPixel(10+(x.i % 81), 5+(x.i/81)).ToArgb()&0xffffff)),"texture positioning");
        SelectionTests(); var source=Demo(); PixelsCached=Pixels(source); TestPin(source); RuleTests(); AreaTests(); CursorProof(); ScrollEdges(); PatternCursor(); WindowPreviews(); PointReadings(); LensProof(); Console.WriteLine($"Total {count} passed");
    }
}





