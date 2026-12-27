using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using static PrismSnap.CaptureFile;

namespace PrismSnap;

// Composite text (IEVB 10). Character positions are UTF-16 units, including
// both halves of an emoji. Indices are zero based. The first word of each
// 280-byte entry is a use count, not the style's index or a native pointer.
internal sealed record NativeFace(string Family,int Pixels,int Flags,string Ink,string? Paper)
{
    internal bool Bold=>(Flags&1)!=0;
    internal bool Italic=>(Flags&2)!=0;
    internal bool Underline=>(Flags&4)!=0;
    internal bool Strike=>(Flags&8)!=0;
}
internal sealed record NativeSection(int At,int Length,NativeFace Face);

internal sealed partial class CaptureShape
{
    internal NativeSection[]? Sections;
    internal int Alignment;
    bool keepParsed=true;
    internal static int SwapAlign(int n)=>n switch{1=>2,2=>1,3=>3,_=>0};

    void ReadSections(BinaryReader r,ref int available)
    {
        Text=Label(r);FontRecord(r);
        int[] ids=new int[Text.Length];
        for(int i=0;i<ids.Length;i++)ids[i]=r.ReadInt32();
        int count=Count(r,100000);
        const int stride=280;
        if(count>4096||Text.Length==0||count==0||available==0||ids.Any(x=>x<0||x>=count)){
            if(count!=0&&ids.Any(x=>x<0||x>=count))keepParsed=false;
            Skip(r,checked(count*stride+16+67));
            return;
        }
        static int Number(ReadOnlySpan<byte> b,int i)=>BinaryPrimitives.ReadInt32LittleEndian(b[i..]);
        var faces=new NativeFace?[count];
        byte[] entry=new byte[stride];
        for(int i=0;i<count;i++){
            r.BaseStream.ReadExactly(entry);
            int size=Number(entry,260),color=Number(entry,268),back=Number(entry,272);
            if(size is < -2048 or >2048 or 0||entry[264]>15||FontFamilyRecord.Pascal(entry.AsSpan(4,256)) is not {} name)continue;
            faces[i]=new NativeFace(name,Math.Abs(size),entry[264],
                color is >=0 and <=0xffffff?Html(color):Stroke,
                entry[276]==0&&back is >=0 and <=0xffffff?Html(back):null);
        }
        Skip(r,6);int border=r.ReadInt32();byte pen=r.ReadByte();
        if(pen==0&&border is >=0 and <=0xffffff)TextBorder=Html(border);
        Alignment=SwapAlign(r.ReadByte());Skip(r,4+67);
        var result=new List<NativeSection>();
        for(int i=0;i<ids.Length;){
            if(faces[ids[i]] is not {} face||result.Count>=Math.Min(available,4096))return;
            int j=i+1;
            while(j<ids.Length&&(ids[j]==ids[i]||faces[ids[j]]==face))j++;
            if(j<ids.Length&&char.IsSurrogatePair(Text,j-1))return;
            result.Add(new(i,j-i,face));i=j;
        }
        Sections=result.ToArray();available-=Sections.Length;
    }
}
public partial class Artboard
{
    static StyledRange[]? NativeRanges(CaptureShape item,string ink)
    {
        if(item.Sections==null)return null;
        static bool? Change(bool next,bool original)=>next==original?null:next;
        List<StyledRange> result=new();
        foreach(var s in item.Sections){
            var f=s.Face;
            var face=new SpanFace(f.Family==item.Font?null:f.Family,
                f.Pixels==item.Size?null:f.Pixels/(double)item.Size,
                f.Ink==ink?null:f.Ink,Change(f.Bold,item.Bold),Change(f.Italic,item.Italic),
                Change(f.Underline,item.Underline),Change(f.Strike,item.Strike),f.Paper);
            if(face!=new SpanFace())result.Add(new(s.At,s.Length,face));
        }
        return result.Count==0?null:result.ToArray();
    }
}
