using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace PrismSnap;

// Read the embedded table only for a regional locale. English is also the
// fallback for newly introduced labels pending a language-pack update.
internal sealed class Regional
{
    readonly Dictionary<string,int> columns=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string[]> entries=new(StringComparer.Ordinal);
    static readonly Lazy<Regional> lazy=new(()=>new());
    static readonly Regex spaces=new(@"\s+",RegexOptions.CultureInvariant);
    static string Key(string text)=>spaces.Replace(text.Trim()," ");
    internal static Regional Instance=>lazy.Value;
    internal int Total=>entries.Count;
    internal int Available(string code)=>columns.TryGetValue(code,out int id)?entries.Count(x=>x.Value[id].Length!=0):0;
    internal string Text(string code,string english)
    {
        if(!columns.TryGetValue(code,out int id)||!entries.TryGetValue(Key(english),out var words)||words[id].Length==0)return english;
        return words[id];
    }
    Regional()
    {
        using var r=new StreamReader(typeof(Regional).Assembly.GetManifestResourceStream("PrismSnap.Regional.tsv")!);
        var header=r.ReadLine()!.Split('\t');
        for(int i=1;i<header.Length;i++)columns.Add(header[i],i);
        if(!CaptureLocale.Codes.Where(c=>c is not ("en" or "zh-CN" or "zh-TW")).ToHashSet().SetEquals(columns.Keys))
            throw new InvalidDataException("地区语言表与界面语言不匹配。");
        while(r.ReadLine() is string row){
            if(row.Length==0)continue;
            string[] fields=row.Split('\t');
            if(fields.Length!=header.Length||fields[0].Length==0||!entries.TryAdd(Key(fields[0]),fields))
                throw new InvalidDataException("无效的地区语言表。");
        }
    }
}
