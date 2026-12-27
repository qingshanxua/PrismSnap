using System;
using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
namespace PrismSnap;
public partial class Artboard
{
    // Offsets use the .NET UTF-16 string. Unset fields inherit the object's
    // regular appearance. Relative sizes follow the parent when the user scales it.
    sealed record SpanFace(string? Family=null,double? Scale=null,string? Ink=null,bool? Bold=null,
        bool? Italic=null,bool? Underline=null,bool? Strike=null,string? Paper=null);
    sealed record StyledRange(int At,int Length,SpanFace Face);
    static bool RichType(string kind)=>kind is "text" or "boxtext" or "ovaltext" or "callout";
    static TextAlignment TextAlign(int value)=>value switch{1=>TextAlignment.Center,2=>TextAlignment.Right,3=>TextAlignment.Justify,_=>TextAlignment.Left};
    static void CheckRanges(Mark m)
    {
        if(m.Runs==null)return;
        static InvalidDataException Invalid()=>new("分段文字样式或字符范围无效。");
        if(!RichType(m.Kind)||m.Runs.Length>4096)throw Invalid();
        bool Inside(int offset)=>offset>0&&offset<m.Text.Length&&char.IsSurrogatePair(m.Text,offset-1);
        int end=0;
        foreach(var part in m.Runs){
            if(part==null||part.Face==null||part.Length<=0||part.At<end||part.At>m.Text.Length-part.Length||
                Inside(part.At)||Inside(part.At+part.Length))throw Invalid();
            var f=part.Face;
            if(f.Family is {} name&&(string.IsNullOrWhiteSpace(name)||name.Length>128||name.IndexOfAny(new[]{':','/','\\','#',',','\0','\r','\n'})>=0))throw Invalid();
            static bool Paint(string? value)=>value==null||value.Length==7&&value[0]=='#'&&int.TryParse(value.AsSpan(1),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out _);
            if(!Paint(f.Ink)||!Paint(f.Paper))throw Invalid();
            if(f.Scale is {} factor&&(!double.IsFinite(factor)||factor<1d/2048||factor>2048d))throw Invalid();
            end=part.At+part.Length;
        }
    }
    static TextDecorationCollection Decorations(bool underline,bool strike)
    {
        var result=new TextDecorationCollection();
        if(underline)result.Add(TextDecorations.Underline[0]);
        if(strike)result.Add(TextDecorations.Strikethrough[0]);
        result.Freeze();return result;
    }
    static void FormatRanges(FormattedText text,Mark m,double size)
    {
        foreach(var part in m.Runs!){
            var f=part.Face;int i=part.At,n=part.Length;
            if(f.Family is {} family)text.SetFontFamily(new FontFamily(family),i,n);
            if(f.Scale is {} scale)text.SetFontSize(Math.Clamp(scale*size,1,2048),i,n);
            if(f.Ink is {} ink)text.SetForegroundBrush(Brush(ink),i,n);
            if(f.Bold is {} boldFace)text.SetFontWeight(boldFace?FontWeights.SemiBold:FontWeights.Normal,i,n);
            if(f.Italic is {} italic)text.SetFontStyle(italic?FontStyles.Italic:FontStyles.Normal,i,n);
            if(f.Underline!=null||f.Strike!=null)
                text.SetTextDecorations(Decorations(f.Underline??m.Style.Underline,f.Strike??m.Style.Strike),i,n);
        }
    }
}
