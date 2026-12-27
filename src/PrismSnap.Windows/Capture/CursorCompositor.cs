using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PrismSnap;

internal static partial class Desktop
{
    // A graphics context returned by Graphics.FromImage().GetHdc() may not contain
    // the captured pixels. Monochrome XOR masks and translucent edges need the
    // actual destination underneath. Use a small top-down DIB for the overlap.
    // https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-drawiconex
    // https://learn.microsoft.com/windows/win32/api/winuser/ns-winuser-iconinfo
    // https://learn.microsoft.com/windows/win32/api/wingdi/nf-wingdi-createdibsection
    [StructLayout(LayoutKind.Sequential)]
    struct NativeBitmap
    {
        public int Type,Width,Height,Pitch;
        public ushort Planes,Depth;
        public IntPtr Bits;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct DibInfo
    {
        public uint Header;
        public int Width,Height;
        public ushort Planes,Depth;
        public uint Compression,Size;
        public int Xppm,Yppm;
        public uint Used,Important,FirstColor;
    }
    [DllImport("gdi32.dll",EntryPoint="GetObjectW",ExactSpelling=true)]
    static extern int BitmapDetails(IntPtr obj,int size,out NativeBitmap dimensions);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr device);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc,ref DibInfo info,uint usage,out IntPtr bits,IntPtr section,uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr value);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);

    internal static bool PaintCurrentCursor(byte[] frame,Rectangle bounds)
    {
        var info=new CursorInfo{Size=Marshal.SizeOf<CursorInfo>()};
        return GetCursorInfo(ref info)&&PaintCursor(null,bounds,info.Cursor,info.Position,(info.Flags&1)!=0,frame);
    }

    internal static bool PaintCursor(Bitmap? image,Rectangle rect,IntPtr cursor,Point position,bool visible,byte[]? frame=null)
    {
        if(!visible||cursor==IntPtr.Zero||rect.Width<=0||rect.Height<=0)return false;
        if(frame!=null){
            if((long)rect.Width*rect.Height>frame.Length/4)return false;
        }else if(image==null||image.Size!=rect.Size||image.PixelFormat!=PixelFormat.Format32bppRgb)return false;
        if(!GetIconInfo(cursor,out IconInfo icon))return false;
        IntPtr dc=IntPtr.Zero,dib=IntPtr.Zero,original=IntPtr.Zero;
        BitmapData? data=null;
        try{
            bool mono=icon.Color==IntPtr.Zero;
            if(BitmapDetails(mono?icon.Mask:icon.Color,Marshal.SizeOf<NativeBitmap>(),out var bmp)==0)return false;
            int cw=bmp.Width,ch=mono?bmp.Height/2:bmp.Height;
            if(cw is <1 or >4096||ch is <1 or >4096)return false;
            var local=new Rectangle(position.X-rect.Left-icon.X,position.Y-rect.Top-icon.Y,cw,ch);
            var clip=Rectangle.Intersect(new Rectangle(Point.Empty,rect.Size),local);
            if(clip.Width<=0||clip.Height<=0)return true;
            dc=CreateCompatibleDC(IntPtr.Zero);
            if(dc==IntPtr.Zero)return false;
            int pitch=clip.Width*4;
            var info=new DibInfo{Header=40,Width=clip.Width,Height=-clip.Height,Planes=1,Depth=32};
            dib=CreateDIBSection(dc,ref info,0,out var bits,IntPtr.Zero,0);
            if(dib==IntPtr.Zero||bits==IntPtr.Zero)return false;
            original=SelectObject(dc,dib);
            if(original==IntPtr.Zero||original==new IntPtr(-1))return false;
            byte[] buffer=frame??new byte[pitch];
            if(frame==null)data=image!.LockBits(clip,ImageLockMode.ReadWrite,PixelFormat.Format32bppRgb);
            int Offset(int i)=>frame==null?0:checked(((clip.Top+i)*rect.Width+clip.Left)*4);
            for(int i=0;i<clip.Height;i++){
                if(data!=null)Marshal.Copy(data.Scan0+i*data.Stride,buffer,0,pitch);
                Marshal.Copy(buffer,Offset(i),bits+i*pitch,pitch);
            }
            if(!DrawIconEx(dc,local.Left-clip.Left,local.Top-clip.Top,cursor,0,0,0,IntPtr.Zero,3)||!GdiFlush())return false;
            for(int i=0;i<clip.Height;i++){
                Marshal.Copy(bits+i*pitch,buffer,Offset(i),pitch);
                if(data!=null)Marshal.Copy(buffer,0,data.Scan0+i*data.Stride,pitch);
            }
            return true;
        }finally{
            if(original!=IntPtr.Zero&&original!=new IntPtr(-1))SelectObject(dc,original);
            if(dc!=IntPtr.Zero)DeleteDC(dc);
            if(dib!=IntPtr.Zero)DeleteObject(dib);
            if(icon.Mask!=IntPtr.Zero)DeleteObject(icon.Mask);
            if(icon.Color!=IntPtr.Zero)DeleteObject(icon.Color);
            if(data!=null)image!.UnlockBits(data);
        }
    }
}
