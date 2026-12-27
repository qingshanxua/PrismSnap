using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ComData=System.Runtime.InteropServices.ComTypes.IDataObject;

namespace PrismSnap;
internal static class ClipboardNativeProof
{
    [DllImport("ole32.dll")]static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    [DllImport("kernel32.dll")]static extern nuint GlobalSize(IntPtr memory);
    [DllImport("kernel32.dll")]static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")]static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("gdi32.dll",EntryPoint="GetObjectW")]static extern int ReadBitmap(IntPtr handle,int length,[Out]byte[] result);
    // A second OLE client requests each native format by ID. No access to the interactive clipboard.
    static byte[] Request(ComData data,int id,TYMED type=TYMED.TYMED_HGLOBAL)
    {
        var fmt=new FORMATETC{cfFormat=unchecked((short)id),dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=type};
        int hr=data.QueryGetData(ref fmt);
        if(hr!=0)throw new InvalidDataException($"OLE query for {id}: {hr:X8}");
        data.GetData(ref fmt,out var medium);
        try{
            if(medium.tymed!=type||medium.unionmember==IntPtr.Zero)throw new InvalidDataException("Wrong OLE storage");
            if(type==TYMED.TYMED_GDI){
                var info=new byte[32];
                if(ReadBitmap(medium.unionmember,info.Length,info)==0)throw new InvalidDataException("GDI bitmap");
                return info;
            }
            int length=checked((int)GlobalSize(medium.unionmember));
            if(length<1||length>1000000)throw new InvalidDataException($"OLE length {length}");
            var address=GlobalLock(medium.unionmember);
            if(address==IntPtr.Zero)throw new InvalidDataException("OLE lock");
            try{var bytes=new byte[length];Marshal.Copy(address,bytes,0,length);return bytes;}
            finally{GlobalUnlock(medium.unionmember);}
        }finally{ReleaseStgMedium(ref medium);}
    }
    static BitmapSource Card()
    {
        var bytes=new byte[89*53*4];
        for(int y=0;y<53;y++)for(int x=0;x<89;x++){
            int offset=(y*89+x)*4;
            bytes[offset]=(byte)(2*y);bytes[offset+1]=(byte)(x+y);
            bytes[offset+2]=(byte)(2*x);bytes[offset+3]=(byte)(x<17?0:y<29?127:255);
        }
        var frame=BitmapSource.Create(89,53,144,120,PixelFormats.Bgra32,null,bytes,89*4);
        frame.Freeze();return frame;
    }
    internal static void Verify(string root)
    {
        var dir=Directory.CreateDirectory(Path.Combine(root,"native-clip")).FullName;
        using var log=new StreamWriter(Path.Combine(dir,"native.tsv")){AutoFlush=true};
        void Check(string key,bool pass,string detail){
            log.WriteLine($"ole.{key}\t{(pass?"PASS":"FAIL")}\t{detail}");
            if(!pass)throw new InvalidDataException(key+" "+detail);
        }
        if(!App.Testing||Images.LocalClipboard==null)throw new InvalidOperationException("Expected an isolated data object");
        var previous=Images.LocalClipboard;
        var prepare=Images.PrepareClipboard;
        try{
            Images.PrepareClipboard=null;
            var card=Card();
            Images.Copy(card);
            ComData obj=(ComData)Images.LocalClipboard;
            var png=Request(obj,DataFormats.GetDataFormat("PNG").Id);
            var mime=Request(obj,DataFormats.GetDataFormat("image/png").Id);
            var dib=Request(obj,17);
            var bmp=Request(obj,2,TYMED.TYMED_GDI);
            Check("png",png.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10})&&DialogProof.Same(Images.Decode(new MemoryStream(png)),card),
                "从 OLE HGLOBAL 解码 PNG，逐像素校验透明、半透明和不透明颜色");
            Check("mime",mime.AsSpan(0,png.Length).SequenceEqual(png),"image/png 和 PNG 两种名称的原生数据一致");
            Check("v5",dib.Length>=124+89*53*4&&BitConverter.ToInt32(dib,0)==124&&BitConverter.ToInt32(dib,8)==-53,"CF_DIBV5 返回带符号高度、124 字节头和像素数据");
            Check("bitmap",BitConverter.ToInt32(bmp,4)==89&&Math.Abs(BitConverter.ToInt32(bmp,8))==53,"CF_BITMAP 实际返回 89 × 53 的 GDI 位图句柄");
            File.WriteAllBytes(Path.Combine(dir,"ole.png"),png);
            File.WriteAllBytes(Path.Combine(dir,"ole.dib"),dib);
            DataObject Store(){var fresh=new DataObject();Images.LocalClipboard=fresh;return fresh;}
            var data=Store();data.SetData("PNG",new MemoryStream(new byte[92]),false);
            data.SetData("image/png",new MemoryStream(png),false);
            Check("badPng",DialogProof.Same(Images.Paste()!,card),"损坏的主 PNG 条目自动回退到有效 MIME 图像");
            data=Store();data.SetData("PNG",new MemoryStream(png[..47]),false);
            data.SetData("image/png",new MemoryStream(png),false);
            Check("truncatedPng",DialogProof.Same(Images.Paste()!,card),"含有效文件头但图像数据不完整时仍能粘贴 MIME 副本");
            data=Store();data.SetData(ClipboardBitmap.V5,new MemoryStream(dib),false);
            var read=Images.Paste();
            Check("v5only",read!=null&&Math.Abs(read.DpiX-144)<.05&&Math.Abs(read.DpiY-120)<.05&&DialogProof.Same(card,read),"仅提供 V5 数据时，读回横纵不同的 DPI 和透明图像");
            var flipped=(byte[])dib.Clone();BitConverter.GetBytes(53).CopyTo(flipped,8);
            for(int y=0;y<53;y++)Buffer.BlockCopy(dib,124+(52-y)*89*4,flipped,124+y*89*4,89*4);
            data=Store();data.SetData(ClipboardBitmap.V5,new MemoryStream(flipped),false);
            Check("bottom",DialogProof.Same(Images.Paste()!,card),"正高度的自下而上位图也能正向粘贴");
            data=Store();data.SetImage(card);data.SetData(ClipboardBitmap.V5,new MemoryStream(dib[..333]),false);
            Check("short",DialogProof.Same(Images.Paste()!,card),"V5 数据截断时保留普通位图的回退路径");
            data=Store();BitConverter.GetBytes(int.MinValue).CopyTo(flipped,8);
            data.SetData(ClipboardBitmap.V5,new MemoryStream(flipped),false);
            Check("dimensions",Images.Paste()==null,"高度溢出的无效 V5 条目不分配像素");
            Images.DeliverText("示例 42\r\nΩ");
            var text=Request((ComData)Images.LocalClipboard!,13);
            Check("text",Encoding.Unicode.GetString(text).TrimEnd('\0')=="示例 42\r\nΩ","CF_UNICODETEXT 双语、多行及换行原样获取");
        }finally{Images.LocalClipboard=previous;Images.PrepareClipboard=prepare;}
    }
}