using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Buffers.Binary;
using static PrismSnap.CaptureFile;

namespace PrismSnap;
internal sealed partial class CaptureShape
{
    internal string? TextBorder;
    void WriteSections(BinaryWriter w,ref long budget)
    {
        if(Sections is not {Length:>0 and <=4096}||Text.Length is <=0 or >100000)throw Bad("标注长度超限");
        var keys=new Dictionary<NativeFace,int>();
        var styles=new List<NativeFace>();
        int[] uses=new int[Sections.Length];
        int position=0;
        foreach(var piece in Sections){
            if(piece.At!=position||piece.Length<=0||piece.Length>Text.Length-position||
                position>0&&char.IsSurrogatePair(Text,position-1))throw Bad("分段文字样式或字符范围无效。");
            if(keys.TryAdd(piece.Face,styles.Count))styles.Add(piece.Face);
            uses[keys[piece.Face]]+=piece.Length;position+=piece.Length;
        }
        if(position!=Text.Length)throw Bad("分段文字样式或字符范围无效。");
        budget+=24L+Text.Length*4L+styles.Count*280L;
        if(budget>MaxVector)throw Bad("标注数据过大");
        w.Write(Text.Length);w.Write(Encoding.Unicode.GetBytes(Text));WriteFont(w);
        foreach(var part in Sections){
            int id=keys[part.Face];
            for(int j=0;j<part.Length;j++)w.Write(id);
        }
        w.Write(styles.Count);
        byte[] data=new byte[280];
        void Number(int offset,int value)=>BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset),value);
        byte direction=(byte)SwapAlign(Alignment);
        for(int i=0;i<styles.Count;i++){
            NativeFace face=styles[i];
            Array.Clear(data);
            if(!FontFamilyRecord.Pascal(data.AsSpan(4,256),face.Family))throw Bad("该原始对象的样式需要重建");
            Number(0,uses[i]);Number(260,-face.Pixels);
            data[264]=(byte)face.Flags;
            Number(268,Channel(face.Ink));Number(272,Channel(face.Paper??"#FFFFFF"));
            data[276]=(byte)(face.Paper==null?1:0);data[277]=direction;w.Write(data);
        }
        // No fixed character advance, extra leading or automatic box growth.
        w.Write((byte)0);w.Write((byte)0);w.Write(0);w.Write(Channel(TextBorder??Stroke));
        w.Write((byte)(TextBorder==null?5:0));w.Write(direction);w.Write(0);
    }
}

public partial class Artboard
{
    static CaptureShape? NativeTextLayer(Mark mark)
    {
        var s=mark.Style;
        if(mark.Kind is not ("text" or "boxtext")||mark.Text.Length is <1 or >100000||mark.Text.Contains('\0')||
            mark.Runs is not {Length:>0 and <=4096}||mark.Kind=="text"&&mark.Solid||mark.Kind=="boxtext"&&
            (s.Radius!=0||s.Padding!=7||s.VerticalText!=0||s.Dash!=0)||
            s.Rotation!=0||s.MirrorX||s.MirrorY||s.Feather!=0||s.Gradient||s.Outline!=0||
            s.Leading!=1.2||mark.Size!=Math.Truncate(mark.Size)||mark.Size is <1 or >2048)return null;
        static bool Plain(string c)=>c.Length==7||c.Length==9&&c.StartsWith("#FF",StringComparison.OrdinalIgnoreCase);
        static string RGB(string c)=>"#"+c[^6..].ToUpperInvariant();
        string main=s.SeparateColors?s.Fore:mark.Ink;
        string border=s.SeparateColors?s.Border:mark.Ink;
        bool box=mark.Kind=="boxtext";
        if(!Plain(main)||box&&(!Plain(s.Background)||!Plain(border)))return null;
        var cache=new HashSet<string>();
        byte[] temp=new byte[256];
        bool FontOK(string name)=>cache.Contains(name)||(FontFamilyRecord.Pascal(temp,name)&&cache.Add(name));
        if(!FontOK(mark.Font)||!FontFamilyRecord.Write(temp,mark.Font))return null;
        var runs=new List<NativeSection>();
        int cursor=0;
        bool Add(int length,SpanFace f){
            if(length==0)return true;
            string name=f.Family??mark.Font;
            double size=(f.Scale??1)*mark.Size;
            double pixels=Math.Round(size);
            if(!FontOK(name)||!(pixels>=1&&pixels<=2048)||Math.Abs(size-pixels)>.0001)return false;
            int flags=((f.Bold??mark.Bold)?1:0)|((f.Italic??s.Italic)?2:0)|
                ((f.Underline??s.Underline)?4:0)|((f.Strike??s.Strike)?8:0);
            var face=new NativeFace(name,(int)pixels,flags,RGB(f.Ink??main),f.Paper);
            if(runs.Count>0&&runs[^1].Face==face)runs[^1]=runs[^1] with{Length=runs[^1].Length+length};
            else runs.Add(new(cursor,length,face));
            cursor+=length;
            return runs.Count<=4096;
        }
        var normal=new SpanFace();
        foreach(var piece in mark.Runs)
            if(!Add(piece.At-cursor,normal)||!Add(piece.Length,piece.Face))return null;
        if(!Add(mark.Text.Length-cursor,normal))return null;
        return new CaptureShape{
            Kind=10,A=mark.A,B=mark.B,Stroke=RGB(main),Width=box?(int)Math.Round(mark.Line):0,
            Fill=box?RGB(s.Background):"#FFFFFF",Solid=box,TextBorder=box?RGB(border):null,
            Font=mark.Font,Text=mark.Text,Bold=mark.Bold,Size=(int)mark.Size,Alpha=(int)Math.Round(mark.Alpha*255),
            Italic=s.Italic,Strike=s.Strike,Underline=s.Underline,Alignment=s.Align,Sections=runs.ToArray(),
            Shadow=s.Shadow,ShadowBlur=s.ShadowBlur,ShadowOpacity=s.ShadowStrength,ShadowX=s.ShadeX??s.Depth,ShadowY=s.Depth
        };
    }
    internal int EligibleText(bool reuse)=>marks.Count(m=>(!reuse||!Reusable(m))&&NativeTextLayer(m)!=null);
}
