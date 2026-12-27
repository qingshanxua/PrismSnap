using System;
using System.Linq;
using System.Text;
using System.Globalization;
using System.Collections.Generic;

namespace PrismSnap;

// LOGFONTA places a 32-byte face name after the 28-byte metrics and flags.
// Font names are never URLs or font files. Preserve leading @ for vertical faces.
internal static class FontFamilyRecord
{
    static bool IsName(string value)=>value.Length is >=1 and <=31&&value.Trim().Length>0&&
        value.All(c=>char.IsLetterOrDigit(c)||char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark||
                      c is ' ' or '-' or '.' or '_' or '(' or ')' or '@' or '\'' or '+' or '&' or '\u3000');
    static readonly (byte flag,int cp)[] scripts={
        (134,936),(136,950),(128,932),(129,949),
        (204,1251),(161,1253),(177,1255),(178,1256),(162,1254),
        (222,874),(186,1257),(238,1250),(163,1258),(0,1252)
    };
    static Encoding? EncodingOf(int cp)=>CodePagesEncodingProvider.Instance.GetEncoding(cp,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
    internal static string? Read(ReadOnlySpan<byte> record)
    {
        if(record.Length<60)return null;
        var face=record.Slice(28,32);
        int end=face.IndexOf((byte)0);
        if(end<=0)return null;
        face=face[..end];
        var charset=record[23];
        int page=charset==1?0:scripts.FirstOrDefault(p=>p.flag==charset,(flag:(byte)1,cp:-1)).cp;
        string? result;
        try{
            result=page<0?Encoding.ASCII.GetString(face):EncodingOf(page)?.GetString(face);
            if(result==null||!IsName(result))return null;
        }catch(DecoderFallbackException){return null;}
        return result.Trim();
    }
    // A 255-byte Pascal string in IEVB uses the active ANSI character set.
    // Rebuild only when the local conversion is reversible and the name is safe.
    internal static string? Pascal(ReadOnlySpan<byte> field)
    {
        if(field.Length<256||field[0]==0)return null;
        try{
            var name=EncodingOf(0)?.GetString(field.Slice(1,field[0]));
            return name!=null&&IsName(name)?name.Trim():null;
        }catch(DecoderFallbackException){return null;}
    }
    internal static bool Pascal(Span<byte> field,string name)
    {
        if(!IsName(name)||field.Length<256||EncodingOf(0) is not {} local)return false;
        field[..256].Clear();
        try{
            int size=local.GetByteCount(name);
            if(size>255)return false;
            field[0]=(byte)size;local.GetBytes(name,field[1..256]);
            return Pascal(field)==name;
        }catch(EncoderFallbackException){return false;}
    }
    internal static bool Write(Span<byte> record,string family)
    {
        var face=record.Slice(28,32);face.Clear();
        record[23]=1;
        if(IsName(family)){
            if(family.All(char.IsAscii)){
                Encoding.ASCII.GetBytes(family,face);return true;
            }
            int prefer=family.Any(c=>c is >= '\u3040' and <= '\u30FF')?932:
                family.Any(c=>c is >= '\uAC00' and <= '\uD7AF')?949:
                family.Any(c=>c is >= '\u4E00' and <= '\u9FFF')?
                    (UiLanguage.Readable("zh-TW",family)==family?950:936):
                family.Any(c=>c is >= '\u0400' and <= '\u052F')?1251:
                family.Any(c=>c is >= '\u0370' and <= '\u03FF')?1253:1252;
            foreach(var (flag,cp) in scripts.OrderByDescending(x=>x.cp==prefer)){
                var enc=EncodingOf(cp);if(enc==null)continue;
                try{
                    byte[] bytes=enc.GetBytes(family);
                    if(bytes.Length<=31&&enc.GetString(bytes)==family){
                        bytes.CopyTo(face);record[23]=flag;return true;
                    }
                }catch(EncoderFallbackException){ }catch(DecoderFallbackException){ }
            }
        }
        Encoding.ASCII.GetBytes("Microsoft YaHei UI",face);return false;
    }
}
