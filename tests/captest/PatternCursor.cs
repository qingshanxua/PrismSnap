using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
namespace PrismSnap;

partial class Test
{
    [DllImport("user32.dll",SetLastError=true)]
    static extern IntPtr CreateCursor(IntPtr module,int hotx,int hoty,int width,int height,byte[] and,byte[] xor);

    // Truth table independent of Windows' renderer. Never set a system cursor.
    static void PatternCursor()
    {
        var size=SystemInformation.CursorSize;
        int w=size.Width,h=size.Height,stride=(w+15)/16*2;
        int left=Math.Max(3,w/3-1),top=Math.Max(4,h/4+2);
        var and=new byte[h*stride];var xor=new byte[h*stride];
        int State(int i,int j)=>i<0||j<0||i>=w||j>=h||i+j<2?2:(i/3+5*(j/2)+j%2)%4;
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            byte flag=(byte)(128>>(x%8));int ix=y*stride+x/8,k=State(x,y);
            if((k&2)!=0)and[ix]|=flag;
            if((k&1)!=0)xor[ix]|=flag;
        }
        IntPtr handle=CreateCursor(IntPtr.Zero,left,top,w,h,and,xor);
        if(handle==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
        try{
            var area=new Rectangle(-146,-123,Math.Max(w*3,152),Math.Max(h*3,135));
            foreach(var (where,point) in new[]{("center",new Point(area.Width/2,area.Height/2)),
                ("top-left",new Point(0,0)),("top-right",new Point(area.Width-1,0)),
                ("bottom-right",new Point(area.Width-1,area.Height-1)),("bottom-left",new Point(0,area.Height-1)),
                ("outside",new Point(-w-2,-h-2))}){
                using var bitmap=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppRgb);
                // The center reproduces the solid-background XOR regression.
                // Corner clips use a different RGB triplet at every pixel.
                int Original(int i)=>where=="center"?0x2788ae:(int)((0x2788aeL+i*1000003L)&0xffffff);
                var frame=new byte[area.Width*area.Height*4];
                for(int i=0;i<frame.Length;i+=4){
                    int rgb=Original(i/4);frame[i]=(byte)rgb;frame[i+1]=(byte)(rgb>>8);frame[i+2]=(byte)(rgb>>16);frame[i+3]=255;
                }
                var bits=bitmap.LockBits(new Rectangle(Point.Empty,area.Size),ImageLockMode.WriteOnly,PixelFormat.Format32bppRgb);
                try{Marshal.Copy(frame,0,bits.Scan0,frame.Length);}finally{bitmap.UnlockBits(bits);}
                Point pos=new(area.Left+point.X,area.Top+point.Y);
                if(!Desktop.PaintCursor(bitmap,area,handle,pos,true)||!Desktop.PaintCursor(null,area,handle,pos,true,frame))
                    throw new Exception("Draw cursor");
                var actual=Pixels(bitmap);int changed=0,diff=0;
                for(int i=0;i<actual.Length;i++){
                    int mode=State(i%area.Width-point.X+left,i/area.Width-point.Y+top);
                    int expected=mode switch{0=>0,1=>0xffffff,2=>Original(i),_=>0xffffff^Original(i)};
                    if(expected!=Original(i))changed++;
                    if(expected!=(actual[i]&0xffffff)||expected!=(BitConverter.ToInt32(frame,i*4)&0xffffff)){
                        if(diff==0)Console.WriteLine($"Mismatch {where} {i%area.Width},{i/area.Width} expected {expected:X6}, got {actual[i]&0xffffff:X6}");
                        diff++;
                    }
                }
                Check(diff==0&&(where=="outside"?changed==0:changed>5),
                    $"cursor mask {where} {actual.Length} pixels each on screenshot and video including {changed} painted, hotspot {left},{top}, differences {diff}");
            }
        }finally{ReleaseSampleCursor(handle);}
    }
}
