using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismSnap;

// The WPF image format is still available to ordinary Windows consumers.
// PNG and image/png retain alpha when the target does not support DIBV5.
// https://learn.microsoft.com/windows/win32/dataxchg/standard-clipboard-formats
// https://learn.microsoft.com/windows/win32/api/wingdi/ns-wingdi-bitmapv5header
internal static class ClipboardBitmap
{
    const int MaxV5=24000000,Header=124;
    internal static string V5=>DataFormats.GetDataFormat(17).Name;
    internal static DataObject Pack(BitmapSource source)
    {
        var data=new DataObject();
        data.SetImage(source);
        using var output=new MemoryStream();
        var enc=new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(PngSource.Exact(source)));
        enc.Save(output);
        var bytes=output.ToArray();
        data.SetData("PNG",new MemoryStream(bytes,false),false);
        data.SetData("image/png",new MemoryStream(bytes,false),false);
        if((long)source.PixelWidth*source.PixelHeight<=MaxV5)
            data.SetData(V5,new MemoryStream(EncodeV5(source),false),false);
        return data;
    }
    static byte[] EncodeV5(BitmapSource source)
    {
        var bitmap=source.Format==PixelFormats.Bgra32?source:new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);
        int w=source.PixelWidth,h=source.PixelHeight,size=checked(w*h*4);
        var packed=new byte[checked(Header+size)];
        int Ppm(double dpi)=>(int)Math.Round(double.IsFinite(dpi)&&dpi>0&&dpi<100000?dpi/.0254:96/.0254);
        void I(int offset,int value)=>BinaryPrimitives.WriteInt32LittleEndian(packed.AsSpan(offset,4),value);
        I(0,Header);I(4,w);I(8,-h); // top-down scan lines, straight BGRA
        I(12,1|(32<<16));I(16,3);I(20,size);I(24,Ppm(source.DpiX));I(28,Ppm(source.DpiY));
        I(40,0xff0000);I(44,0xff00);I(48,0xff);I(52,unchecked((int)0xff000000));
        I(56,0x73524742);I(108,4); // LCS_sRGB, LCS_GM_IMAGES
        bitmap.CopyPixels(packed,checked(w*4),Header);
        return packed;
    }
    internal static BitmapSource? ReadV5(Stream input)
    {
        if(!input.CanRead||!input.CanSeek||input.Length<Header)return null;
        input.Position=0;
        var header=new byte[Header];input.ReadExactly(header);
        int I(int offset)=>BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(offset,4));
        int w=I(4),lines=I(8);
        if(I(0)!=Header||w<=0||lines==0||lines==int.MinValue||I(12)!=(1|(32<<16))||I(16)!=3
            ||I(32)!=0||I(40)!=0xff0000||I(44)!=0xff00||I(48)!=0xff||I(52)!=unchecked((int)0xff000000)
            ||I(112)!=0||I(116)!=0)return null;
        int h=Math.Abs(lines);
        if((long)w*h>MaxV5||input.Length<Header+4L*w*h)return null;
        int stride=checked(4*w);
        var pixels=new byte[stride*h];input.ReadExactly(pixels);
        if(lines>0){
            var swap=new byte[stride];
            for(int y=0;y<h/2;y++){
                int a=y*stride,b=(h-y-1)*stride;
                Buffer.BlockCopy(pixels,a,swap,0,stride);
                Buffer.BlockCopy(pixels,b,pixels,a,stride);
                Buffer.BlockCopy(swap,0,pixels,b,stride);
            }
        }
        double Dpi(int at)=>I(at) is >0 and <=3900000?I(at)*.0254:96;
        var result=BitmapSource.Create(w,h,Dpi(24),Dpi(28),PixelFormats.Bgra32,null,pixels,stride);
        result.Freeze();return result;
    }
    static bool Complete(Stream png)
    {
        long remaining=png.Length;
        png.Position=8;
        bool data=false;
        Span<byte> chunk=stackalloc byte[8];
        for(int count=0;count<65536&&png.Position<=remaining-12;count++){
            png.ReadExactly(chunk);
            uint size=BinaryPrimitives.ReadUInt32BigEndian(chunk[..4]);
            if(size>remaining-png.Position-4)return false;
            if(chunk[4..].SequenceEqual("IDAT"u8)&&size>0)data=true;
            if(chunk[4..].SequenceEqual("IEND"u8))return data&&size==0;
            png.Seek(size+4L,SeekOrigin.Current);
        }
        return false;
    }
    internal static BitmapSource? Read(Func<string,object?> data,Func<BitmapSource?> native)
    {
        foreach(var name in new[]{"PNG","image/png",V5})
        {
            try{
                object? raw=data(name);
                var stream=raw switch{byte[] bytes=>new MemoryStream(bytes,false),Stream s=>s,_=>null};
                if(stream==null||!stream.CanRead)continue;
                if(name==V5){if(ReadV5(stream) is {} exact)return exact;continue;}
                if(!stream.CanSeek||stream.Length<45||stream.Length>400000000)continue;
                stream.Position=0;
                var header=new byte[24];stream.ReadExactly(header);
                if(!header.AsSpan(0,16).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10,0,0,0,13,73,72,68,82}))continue;
                int w=BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(16,4)),h=BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(20,4));
                if(w<=0||h<=0||(long)w*h>100000000||!Complete(stream))continue;
                stream.Position=0;
                BitmapFrame image;
                try{image=BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);}
                // WPF 9 SetupDecoderFromUriOrStream can also report an invalid datastream as a null decoder.
                catch(NullReferenceException){continue;}
                if(image.CanFreeze)image.Freeze();
                return image;
            }catch(Exception ex)when(ex is IOException or FormatException or NotSupportedException or ArgumentException or ExternalException or InvalidOperationException){
                // A producer can advertise PNG while the only usable representation is an HBITMAP.
            }
        }
        return native();
    }
}