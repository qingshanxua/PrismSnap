using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;

namespace PrismSnap;

// Independent interchange implementation for the PNG + IEV family of captures.
// All length and version fields come from the file. Never invoke an installed
// application, deserialize native objects or resolve paths supplied by a drawing.
internal sealed record CaptureFile(BitmapSource Background,IReadOnlyList<CaptureShape> Objects)
{
    internal byte[]? EditPacket {get;init;}
    internal bool HadPacket {get;init;}
    internal bool WritePacket {get;init;}
    internal const int MaxImagePixels=100_000_000;
    internal const int MaxData=384*1024*1024;
    internal const int MaxVector=32*1024*1024;
    internal const int MaxShapes=4096;
    const uint Tail1=0x0475b003,Tail2=0x03790d5f;
    const uint Layer1=0x04ab2a39,Layer2=0x025a5048;
    const uint Metadata1=0x04f56b62,Metadata2=0x0193a79d;
    const uint Stamp1=0x0414dc45,Stamp2=0x0316cf41;
    internal static bool Supports(string? path)=>path!=null&&Path.GetExtension(path).ToLowerInvariant() is ".fsc" or ".fscx";
    internal static InvalidDataException Bad(string part)=>new("FSC / FSCX  "+part);
    internal static BitmapSource Png(BinaryReader input,ref long budget,EditableBlock.Reader? extra=null)
    {
        Stream s=input.BaseStream;long origin=s.Position;
        if(s.Length-origin<45||input.ReadUInt64()!=0x0a1a0a0d474e5089UL)throw Bad("缺少 PNG 图像");
        bool first=true,done=false,body=false;
        int width=0,height=0;
        for(int n=0;n<100_000&&s.Length-s.Position>=12;n++){
            uint length=BinaryPrimitives.ReverseEndianness(input.ReadUInt32());
            uint tag=BinaryPrimitives.ReverseEndianness(input.ReadUInt32());
            if(length>MaxData||s.Length-s.Position-4<length)throw Bad("PNG 分段越界");
            long next=s.Position+length+4;
            if(first){
                if(tag!=0x49484452||length!=13)throw Bad("PNG 首段错误");
                width=BinaryPrimitives.ReverseEndianness(input.ReadInt32());
                height=BinaryPrimitives.ReverseEndianness(input.ReadInt32());
                if(width<1||height<1||width>100000||height>100000||(budget-=(long)width*height)<0)throw Bad("图片尺寸超限");
                first=false;
            }else if(tag==0x49444154)body=true;
            else if(tag==EditableBlock.Tag)extra?.Found(checked((int)(s.Position-origin-8)),checked((int)length+12));
            else if(tag==0x49454e44){
                if(length!=0||input.ReadUInt32()!=0x826042aeU)throw Bad("PNG 尾段损坏");
                done=true;break;
            }else if(tag==0x49484452||tag==0x6163544c)throw Bad("不支持多幅底图");
            s.Position=next;
        }
        long size=s.Position-origin;
        if(!body||!done||size>MaxData)throw Bad("PNG 数据不完整");
        s.Position=origin;
        var raw=input.ReadBytes(checked((int)size));
        if(raw.Length!=size)throw Bad("PNG 数据不完整");
        using var copy=new MemoryStream(raw,0,extra?.Strip(raw)??raw.Length,false);
        var bmp=Images.Decode(copy);
        if(bmp.PixelWidth!=width||bmp.PixelHeight!=height)throw Bad("PNG 长宽不一致");
        return bmp;
    }
    internal static CaptureFile Open(string path,bool backgroundOnly=false)
    {
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        return Read(file,backgroundOnly);
    }
    internal static CaptureFile Read(Stream file,bool backgroundOnly=false)
    {
        if(file.Length>MaxData||file.Length<45)throw Bad("文件长度超限或内容不完整");
        using var r=new BinaryReader(file,Encoding.UTF8,true);
        long budget=MaxImagePixels;
        var edits=new EditableBlock.Reader();
        BitmapSource bg=Png(r,ref budget,edits);
        long pngEnd=file.Position;
        if(backgroundOnly)return new(bg,Array.Empty<CaptureShape>());
        if(file.Length-pngEnd<12)throw Bad("未找到受支持的工程尾段");
        file.Position=file.Length-12;int offset=r.ReadInt32();
        if(r.ReadUInt32()!=Tail1||r.ReadUInt32()!=Tail2)throw Bad("工程结束标记与预期不符");
        if(offset==0)return new(bg,Array.Empty<CaptureShape>());
        if(offset!=pngEnd||file.Length-12-offset<8)throw Bad("标注位置越界");
        file.Position=offset;
        CaptureShape[]? objects=null;
        for(int n=0;file.Position<file.Length-12&&n<3;n++){
            long left=file.Length-12-file.Position;
            if(left<8)throw Bad("分段长度无效");
            uint first=r.ReadUInt32(),second=r.ReadUInt32();
            if(first==Layer1&&second==Layer2){
                if(objects!=null||left<28)throw Bad("绘图段重复或不完整");
                int format=r.ReadInt32(),version=r.ReadInt32();
                int originalWidth=r.ReadInt32(),originalHeight=r.ReadInt32();
                int bytes=r.ReadInt32();
                if(format!=1||version is <65 or >66)throw Bad($"尚未支持绘图版本 {format}.{version}");
                if(originalWidth is <0 or >100000||originalHeight is <0 or >100000)throw Bad("画布标记错误");
                if(bytes<22||bytes>MaxData||bytes>left-28)throw Bad("绘图分段越界");
                objects=ReadObjects(r,bytes,version,ref budget);
                if(originalWidth>0&&originalHeight>0&&(originalWidth!=bg.PixelWidth||originalHeight!=bg.PixelHeight)){
                    double kx=bg.PixelWidth/(double)originalWidth,ky=bg.PixelHeight/(double)originalHeight;
                    foreach(var item in objects)item.Scale(kx,ky);
                }
            }else if(first==Metadata1&&second==Metadata2){
                // The optional EXIF/settings block is the last variable segment.
                // It can contain camera identifiers. Neither import nor re-emit it.
                if(left<12)throw Bad("元数据缺失");
                int bytes=r.ReadInt32();if(bytes<0||bytes>left-12)throw Bad("元数据长度无效");
                file.Position=file.Length-12;
            }else if(first==Stamp1&&second==Stamp2&&left==16)file.Position+=8;
            else throw Bad("未知的附加分段");
        }
        if(file.Position!=file.Length-12)throw Bad("附加分段未结束");
        return new(bg,objects??Array.Empty<CaptureShape>()){HadPacket=edits.Seen,EditPacket=edits.Read(file,offset)};
    }

    static CaptureShape[] ReadObjects(BinaryReader file,int length,int version,ref long budget)
    {
        using var src=new MemoryStream(file.ReadBytes(length),false);
        using var r=new BinaryReader(src,Encoding.UTF8,true);
        if(src.Length!=length||r.ReadByte()!='I'||r.ReadByte()!='E'||r.ReadByte()!='V'||r.ReadByte()!=version||r.ReadInt32()!=length)throw Bad("绘图头不匹配");
        if(!double.IsFinite(r.ReadDouble()))throw Bad("无效比例");
        int count=r.ReadInt32();
        if(count<0||count>MaxShapes)throw Bad("图层数量超限");
        var images=new BitmapSource?[count];
        for(int i=0;i<count;i++){
            var uses=r.ReadInt32();if(uses>0)images[i]=Png(r,ref budget);
        }
        if(src.Position+6>length)throw Bad("缺少标注");
        using var z=new ZLibStream(src,CompressionMode.Decompress,true);
        using var plain=new MemoryStream();
        byte[] block=new byte[32768];int got;
        while((got=z.Read(block))>0){
            if(plain.Length+got>MaxVector)throw Bad("标注解压后过大");
            plain.Write(block,0,got);
        }
        plain.Position=0;
        using var objects=new BinaryReader(plain,Encoding.UTF8,true);
        int number=objects.ReadInt32();if(number<0||number>MaxShapes)throw Bad("标注数量超限");
        var result=new CaptureShape[number];
        int points=0,ranges=65536;
        for(int i=0;i<number;i++)
            result[i]=CaptureShape.Read(objects,images,version,ref points,ref ranges);
        if(plain.Position!=plain.Length)throw Bad("标注长度与版本不符");
        return result;
    }

    internal byte[] Bytes()
    {
        if(Objects.Count>MaxShapes)throw Bad("标注数量超限");
        using var data=new MemoryStream();
        using var writer=new BinaryWriter(data,Encoding.UTF8,true);
        long budget=MaxImagePixels;
        void Bitmap(BitmapSource b){
            if((budget-=(long)b.PixelWidth*b.PixelHeight)<0)throw Bad("累计图像像素超限");
            writer.Write(Images.Bytes(b));if(data.Length>MaxData)throw Bad("图片过大");
        }
        Bitmap(Background);
        int offset=0;
        if(Objects.Count!=0){
            offset=checked((int)data.Position);
            writer.Write(Layer1);writer.Write(Layer2);writer.Write(1);writer.Write(66);
            writer.Write(0);writer.Write(0);writer.Write(0);
            long start=data.Position;
            writer.Write("IEVB"u8);writer.Write(0);writer.Write(96d);
            var images=Objects.Where(x=>x.Picture!=null).Select(x=>x.Picture!).Distinct().ToList();
            writer.Write(images.Count);
            foreach(var pic in images){
                writer.Write(Objects.Count(x=>ReferenceEquals(x.Picture,pic)));Bitmap(pic);
            }
            using(var packed=new ZLibStream(data,CompressionLevel.Optimal,true))
            using(var fields=new BinaryWriter(packed,Encoding.UTF8,true)){
                fields.Write(Objects.Count);
                long total=4;
                for(int i=0;i<Objects.Count;i++){
                    var obj=Objects[i];
                    obj.Write(fields,i,obj.Picture==null?-1:images.IndexOf(obj.Picture),ref total);
                }
            }
            long end=data.Position;int length=checked((int)(end-start));
            data.Position=start-4;writer.Write(length);
            data.Position=start+4;writer.Write(length);data.Position=end;
        }
        writer.Write(offset);writer.Write(Tail1);writer.Write(Tail2);
        if(data.Length>MaxData)throw Bad("工程过大");
        var plain=data.ToArray();
        return WritePacket&&EditPacket!=null&&offset!=0?EditableBlock.Add(plain,offset,EditPacket):plain;
    }
    internal void Save(string path)
    {
        if(!Supports(path))throw Bad("请选择 .fsc 或 .fscx");
        var bytes=Bytes();
        Images.Write(path,temp=>{
            File.WriteAllBytes(temp,bytes);
            var copy=Open(temp);
            if(WritePacket&&EditPacket!=null&&(copy.EditPacket==null||!EditPacket.AsSpan().SequenceEqual(copy.EditPacket)))throw Bad("写入后复核失败");
            if(copy.Objects.Count!=Objects.Count||copy.Background.PixelWidth!=Background.PixelWidth||copy.Background.PixelHeight!=Background.PixelHeight)
                throw Bad("写入后复核失败");
        });
    }
}
