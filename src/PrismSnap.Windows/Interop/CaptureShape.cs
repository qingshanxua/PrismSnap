using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using static PrismSnap.CaptureFile;

namespace PrismSnap;

// Only the on-disk fields used by the editor are projected into this model.
// Coordinates use the source pixels. Classic colors use Windows COLORREF order.
internal sealed partial class CaptureShape
{
    public byte Kind;
    public Point A,B;
    public string Stroke="#172F3E",Fill="#FFFFFF",Font="Segoe UI",Text="";
    public int Width=1,Alpha=255,Size=24,Dash,ShadowBlur=3,ShadowX,ShadowY,ShadowOpacity=32;
    public bool Bold,Italic,Underline,Strike,Solid,Shadow,AtStart,AtEnd,Closed;
    public BitmapSource? Picture;
    public List<Point>? Points;
    public bool Approximate;
    internal SourceRecord? Parsed;
    internal SourceRecord? Reuse;
    internal SourceChanges? Changes;
    internal Vector Shift;
    public void Scale(double sx,double sy)
    {
        Point Fix(Point p){
            double x=p.X*sx,y=p.Y*sy;
            if(Math.Abs(x)>1_000_000||Math.Abs(y)>1_000_000)throw Bad("标注坐标越界");
            return new Point(x,y);
        }
        Parsed=null;A=Fix(A);B=Fix(B);
        if(Points!=null)Points=Points.Select(Fix).ToList();
        if(Sections!=null)Sections=Sections.Select(q=>q with{Face=q.Face with{Pixels=Math.Clamp((int)Math.Round(q.Face.Pixels*sy),1,2048)}}).ToArray();
        Width=Math.Clamp((int)Math.Round(Width*sx),0,5000);Size=Math.Clamp((int)Math.Round(Size*sy),1,2048);
    }
    internal static int Channel(string hex)
    {
        uint value=Convert.ToUInt32(hex[^6..],16);
        return (int)(((value&255)<<16)|(value&0xff00)|((value>>16)&255));
    }
    static string Html(int value)=>$"#{value&255:X2}{(value>>8)&255:X2}{(value>>16)&255:X2}";
    static int Coordinate(BinaryReader reader)
    {
        var x=reader.ReadInt32();
        if(x is < -1000000 or >1000000)throw Bad("坐标超出范围");
        return x;
    }
    static int Count(BinaryReader r,int maximum)
    {
        int n=r.ReadInt32();if(n<0||n>maximum)throw Bad("标注长度超限");return n;
    }
    static void Skip(BinaryReader r,int bytes)
    {
        if(bytes<0||bytes>r.BaseStream.Length-r.BaseStream.Position)throw Bad("标注截断");
        r.BaseStream.Position+=bytes;
    }
    static string Label(BinaryReader r)
    {
        int n=Count(r,100000);byte[] bytes=r.ReadBytes(checked(n*2));
        if(bytes.Length!=n*2)throw Bad("文字不完整");
        return Encoding.Unicode.GetString(bytes);
    }
    void FontRecord(BinaryReader r)
    {
        if(r.ReadByte()==0)return;
        byte[] b=r.ReadBytes(60);
        if(b.Length!=60)throw Bad("字体记录不完整");
        int height=BinaryPrimitives.ReadInt32LittleEndian(b);
        if(height!=0)Size=(int)Math.Clamp(Math.Abs((long)height),1,2048);
        Bold=BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(16))>=600;
        Italic=b[20]!=0;Underline=b[21]!=0;Strike=b[22]!=0;
        if(FontFamilyRecord.Read(b) is {} family)Font=family;
        else Approximate=true;
    }
    internal static CaptureShape Read(BinaryReader r,BitmapSource?[] images,int version,ref int pathBudget,ref int rangeBudget)
    {
        long origin=r.BaseStream.Position;
        Point Pt()=>new(Coordinate(r),Coordinate(r));
        _=r.ReadInt32(); // object number, not a memory address
        var s=new CaptureShape{A=Pt(),B=Pt(),Kind=r.ReadByte()};
        if(s.Kind is 0 or >11)throw Bad($"暂未支持对象 {s.Kind}");
        _=r.ReadInt32();
        s.Shadow=r.ReadByte()!=0;
        double radius=r.ReadDouble();
        if(!double.IsFinite(radius))throw Bad("非数值阴影");
        s.ShadowBlur=(int)Math.Clamp(radius,0,64);
        s.ShadowX=Math.Clamp(r.ReadInt32(),-100,100);s.ShadowY=Math.Clamp(r.ReadInt32(),-100,100);
        s.ShadowOpacity=Math.Clamp(r.ReadInt32(),0,100);
        // Five length-prefixed comment, label and auxiliary fields.
        foreach(int unit in new[]{1,2,2,1,2})Skip(r,checked(unit*Count(r,1_000_000)));
        Skip(r,23);
        s.Stroke=Html(r.ReadInt32());s.Dash=Math.Clamp((int)r.ReadByte(),0,4);
        s.Width=Math.Clamp(r.ReadInt32(),0,5000);Skip(r,4);
        s.Fill=Html(r.ReadInt32());s.Solid=r.ReadByte()!=1;Skip(r,1);
        s.Alpha=Math.Clamp(r.ReadInt32(),0,255);
        Skip(r,44);
        if(s.Kind==11){s.Fill=Html(r.ReadInt32());Skip(r,2);}
        s.AtStart=r.ReadByte()!=0;s.AtEnd=r.ReadByte()!=0;Skip(r,8);
        int detail=checked((int)(r.BaseStream.Position-origin));
        switch(s.Kind){
            case 1:Skip(r,18);break;
            case 2:case 3:Skip(r,67);break;
            case 4:Skip(r,16);s.Approximate=true;break;
            case 5:
                int index=r.ReadInt32();
                if(index<0||index>=images.Length||images[index]==null)throw Bad("缺少图像对象的 PNG 图层");
                s.Picture=images[index];Skip(r,version>=66?31:30);break;
            case 6:case 11:
                Skip(r,2);s.Text=Label(r);s.FontRecord(r);
                int count=Count(r,100000);
                if(count!=0){Skip(r,count*16+4);s.Approximate=true;}
                break;
            case 7:Skip(r,2);s.FontRecord(r);s.Approximate=true;break;
            case 8:
                int size=Count(r,1_000_000);
                if((pathBudget+=size)>1_000_000)throw Bad("折线顶点过多");
                var path=new List<Point>(size);for(int i=0;i<size;i++)path.Add(Pt());
                Skip(r,16);s.Closed=r.ReadByte()!=0;Skip(r,20);
                if(path.Count>1)s.Points=path;else throw Bad("无效折线");
                break;
            case 9:s.Points=new(){Pt(),Pt(),Pt()};s.Approximate=true;break;
            case 10:
                s.ReadSections(r,ref rangeBudget);
                s.Approximate=true;break;
        }
        if(s.keepParsed&&version==66&&r.BaseStream is MemoryStream mem&&mem.TryGetBuffer(out var segment)){
            var slice=segment.AsSpan(checked((int)origin),checked((int)(mem.Position-origin)));
            s.Parsed=new SourceRecord(slice,detail,s.Points?.Count??0);
        }
        return s;
    }
    static int Pixel(double value)
    {
        if(!double.IsFinite(value)||Math.Abs(value)>1_000_000)throw Bad("坐标超出范围");
        return (int)Math.Round(value);
    }
    void WriteFont(BinaryWriter w)
    {
        w.Write((byte)1);
        var bytes=new byte[60];
        BinaryPrimitives.WriteInt32LittleEndian(bytes,-Math.Clamp(Size,1,2048));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16),Bold?700:400);
        bytes[20]=(byte)(Italic?1:0);bytes[21]=(byte)(Underline?1:0);bytes[22]=(byte)(Strike?1:0);bytes[23]=1;
        FontFamilyRecord.Write(bytes,Font);w.Write(bytes);
    }
    internal void Write(BinaryWriter w,int id,int imageIndex,ref long total)
    {
        if(Reuse!=null){
            total+=Reuse.Length;
            if(total>MaxVector)throw Bad("标注数据过大");
            Reuse.Emit(w,id,imageIndex,Shift,Changes);
            return;
        }
        void Pt(Point p){w.Write(Pixel(p.X));w.Write(Pixel(p.Y));}
        void Bit(bool value)=>w.Write((byte)(value?1:0));
        if(Text.Length>100_000||Points is { Count:>1_000_000 })throw Bad("标注长度超限");
        total+=300+Text.Length*2+(Points?.Count??0)*8;
        if(total>MaxVector)throw Bad("标注数据过大");
        w.Write(id);Pt(A);Pt(B);w.Write(Kind);w.Write(0);
        Bit(Shadow);w.Write((double)ShadowBlur);w.Write(ShadowX);w.Write(ShadowY);w.Write(ShadowOpacity);
        for(int i=0;i<5;i++)w.Write(0); // empty auxiliary text
        w.Write(0);w.Write(0);w.Write(0);Bit(false);w.Write(1);Bit(false);w.Write(0);Bit(true);
        w.Write(Channel(Stroke));w.Write((byte)Math.Clamp(Dash,0,4));w.Write(Width);w.Write(0);
        w.Write(Channel(Fill));Bit(!Solid);Bit(false);w.Write(Alpha);
        w.Write(new byte[11]);w.Write(0);w.Write(0xffffff);Bit(false);
        w.Write(5);w.Write(-27);w.Write(0);w.Write(1);w.Write(0);w.Write(0);
        if(Kind==11){w.Write(Channel(Fill));Bit(false);Bit(true);}
        Bit(AtStart);Bit(AtEnd);w.Write(Math.Max(10,Width*3));w.Write(Math.Max(20,Width*5));
        switch(Kind){
            case 1:w.Write(new byte[18]);break;
            case 10:WriteSections(w,ref total);goto case 2;
            case 2:case 3:
                w.Write(new byte[12]);w.Write(70d);w.Write(80d);w.Write(92d);Bit(false);Bit(true);
                w.Write(new byte[12]);w.Write(20d);w.Write(30d);Bit(false);break;
            case 5:
                if(imageIndex<0)throw Bad("图片对象未关联");
                w.Write(imageIndex);w.Write(new byte[12]);w.Write(1);w.Write(0xffffff);w.Write(new byte[11]);break;
            case 6:case 11:
                Bit(false);Bit(false);w.Write(Text.Length);w.Write(Encoding.Unicode.GetBytes(Text));WriteFont(w);
                w.Write(0);break;
            case 8:
                if(Points==null||Points.Count<2)throw Bad("折线至少需要两个顶点");
                w.Write(Points.Count);foreach(var p in Points)Pt(p);
                w.Write(new byte[16]);Bit(Closed);w.Write(new byte[20]);break;
            default:throw Bad("对象需要转换为图片层");
        }
    }
}
