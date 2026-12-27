using System;
using System.Buffers.Binary;
using System.Globalization;

namespace PrismSnap;

// An explicit allow-list of independent, fixed-width IEVB fields. Never alter
// variable-length text, auxiliary notes or an unknown run of rich-text styles.
internal sealed record SourceChanges(
    double? Width,int? Dash,double? Opacity,string? Stroke,string? Fill,bool? Solid,
    bool? Shadow,int? Blur,int? Horizontal,int? Vertical,int? Strength,
    string? Face,double? Size,bool? Bold,bool? Italic,bool? Underline,bool? Strike)
{
    internal bool FontChange=>Face!=null||Size.HasValue||Bold.HasValue||Italic.HasValue||Underline.HasValue||Strike.HasValue;
}
internal sealed partial class SourceRecord
{
    // A record has five optional fields before the common paint section. Count
    // from the end of that section, so Unicode notes never shift the wrong byte.
    int Extra=>detail-(Kind==11?172:166);
    int FontStart
    {
        get{
            if(Kind is not (6 or 11)||fields.Length<detail+7)return -1;
            int length=Integer(detail+2);
            if(length<0||length>100000)return -1;
            int entry=detail+6+2*length;
            if(entry+65!=fields.Length||fields[entry]!=1||Integer(entry+61)!=0)return -1;
            return entry+1;
        }
    }
    internal bool CanUpdate(SourceChanges edits)
    {
        if(Extra<0)return false;
        if(!edits.FontChange)return true;
        if(FontStart<0)return false;
        if(edits.Face==null)return true;
        Span<byte> check=stackalloc byte[60];
        return FontFamilyRecord.Write(check,edits.Face)&&FontFamilyRecord.Read(check)==edits.Face;
    }
    void Apply(byte[] data,SourceChanges edits)
    {
        if(!CanUpdate(edits))throw CaptureFile.Bad("该原始对象的样式需要重建");
        void Number(int at,int value)=>BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(at),value);
        void Switch(int at,bool value)=>data[at]=(byte)(value?1:0);
        int p=Extra;
        if(edits.Shadow is {} drop)Switch(25,drop);
        if(edits.Blur is {} blur)BinaryPrimitives.WriteDoubleLittleEndian(data.AsSpan(26),blur);
        if(edits.Horizontal is {} dx)Number(34,dx);
        if(edits.Vertical is {} dy)Number(38,dy);
        if(edits.Strength is {} strength)Number(42,strength);
        if(edits.Stroke is {} stroke)Number(p+89,CaptureShape.Channel(stroke));
        if(edits.Dash is {} dash)data[p+93]=(byte)dash;
        if(edits.Width is {} width)Number(p+94,(int)width);
        if(edits.Fill is {} fill)Number(p+(Kind==11?156:102),CaptureShape.Channel(fill));
        if(edits.Solid is {} solid)Switch(p+106,!solid);
        if(edits.Opacity is {} opacity)Number(p+108,(int)Math.Round(opacity*255));
        if(!edits.FontChange)return;
        int pos=FontStart;
        if(edits.Face is {} name)FontFamilyRecord.Write(data.AsSpan(pos,60),name);
        if(edits.Size is {} size)Number(pos,-(int)size);
        if(edits.Bold is {} bold)Number(pos+16,bold?700:400);
        if(edits.Italic is {} italic)Switch(pos+20,italic);
        if(edits.Underline is {} underline)Switch(pos+21,underline);
        if(edits.Strike is {} strike)Switch(pos+22,strike);
    }
}

public partial class Artboard
{
    sealed partial class ImportedObject
    {
        internal bool TryChanges(Mark now,out SourceChanges? changes)
        {
            changes=null;
            byte type=Record.Kind;
            var was=before.Style;var current=now.Style;
            bool graphic=type is 1 or 2 or 3 or 4 or 8 or 9;
            bool enclosed=type is 2 or 3 or 4;
            bool simpleText=type is 6 or 11;
            bool step=type==11;
            // Compare a normalized mark so any new feature or an unlisted property
            // defaults to an ordinary rebuild. Never silently discard that edit.
            var same=current with{Shadow=was.Shadow,Depth=was.Depth,ShadeX=was.ShadeX,
                ShadowBlur=was.ShadowBlur,ShadowStrength=was.ShadowStrength};
            if(graphic)same=same with{Dash=was.Dash};
            if(enclosed||type==8&&before.Kind=="polygon")same=same with{Border=was.Border,Background=was.Background};
            if(step)same=same with{Background=was.Background};
            if(simpleText)same=same with{Italic=was.Italic,Underline=was.Underline,Strike=was.Strike};
            var normalized=now with{
                Ink=(graphic||simpleText)?before.Ink:now.Ink,
                Alpha=before.Alpha,Solid=enclosed?before.Solid:now.Solid,
                Line=graphic?before.Line:now.Line,
                Font=simpleText?before.Font:now.Font,Size=simpleText?before.Size:now.Size,
                Bold=simpleText?before.Bold:now.Bold,Style=same};
            if(normalized!=before)return false;
            if(now.Line!=Math.Truncate(now.Line)||now.Size!=Math.Truncate(now.Size)||now.Line is <0 or >5000||
                now.Size is <1 or >2048||!(now.Alpha>=0&&now.Alpha<=1)||current.Dash is <0 or >4||
                current.ShadowBlur is <0 or >64||current.ShadowStrength is <0 or >100||
                current.ShadeX is < -100 or >100||current.Depth is < -100 or >100)return false;
            static string? Paint(string next,string previous)=>next==previous?null:next;
            static bool ColorOK(string? c)=>c==null||c.StartsWith('#')&&(c.Length==7||c.Length==9&&c.StartsWith("#FF",StringComparison.OrdinalIgnoreCase))&&
                int.TryParse(c.AsSpan(c.Length-6),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out _);
            string? stroke=null,fill=null;
            if(enclosed||type==8&&before.Kind=="polygon"){
                stroke=Paint(current.Border,was.Border);
                fill=Paint(current.Background,was.Background);
                if(now.Ink!=before.Ink&&now.Ink!=current.Border)return false;
            }else if(step){
                fill=Paint(current.Background,was.Background);
                if(now.Ink!=before.Ink&&now.Ink!=current.Background)return false;
                if(fill!=null&&(was.Fore!=was.Border||fill==current.Border))return false;
            }else if(graphic||type==6)stroke=Paint(now.Ink,before.Ink);
            if(!ColorOK(stroke)||!ColorOK(fill))return false;
            T? Delta<T>(T x,T y)where T:struct=>x.Equals(y)?null:x;
            var patch=new SourceChanges(
                Delta(now.Line,before.Line),Delta(current.Dash,was.Dash),Delta(now.Alpha,before.Alpha),stroke,fill,
                Delta(now.Solid,before.Solid),Delta(current.Shadow,was.Shadow),Delta(current.ShadowBlur,was.ShadowBlur),
                Delta(current.ShadeX??current.Depth,was.ShadeX??was.Depth),Delta(current.Depth,was.Depth),Delta(current.ShadowStrength,was.ShadowStrength),
                Paint(now.Font,before.Font),Delta(now.Size,before.Size),Delta(now.Bold,before.Bold),
                Delta(current.Italic,was.Italic),Delta(current.Underline,was.Underline),Delta(current.Strike,was.Strike));
            if(!Record.CanUpdate(patch))return false;
            changes=patch;return true;
        }
    }
}
