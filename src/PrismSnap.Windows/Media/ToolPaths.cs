using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PrismSnap;

internal static class ToolPaths
{
    internal static string Selected {get;set;}="";
    internal static string Resolve(string name,string? choice=null)=>Find(name,choice??Selected,
        AppContext.BaseDirectory,Environment.GetEnvironmentVariable("PATH")??"");

    // Never search a document's working directory. A user-selected directory is
    // exclusive, so one operation cannot mix executables from two different kits.
    internal static string Find(string name,string choice,string beside,string path)
    {
        if(name is not ("ffmpeg" or "ffprobe"))throw new ArgumentException(nameof(name));
        string? match=null;
        bool custom=!string.IsNullOrWhiteSpace(choice);
        IEnumerable<string> directories=custom?new[]{choice}:
            new[]{beside,Path.Combine(beside,"tools")}.Concat(path.Split(';'));
        foreach(var part in directories){
            var dir=part.Trim().Trim('"');
            if(!Path.IsPathFullyQualified(dir)||dir.IndexOfAny(Path.GetInvalidPathChars())>=0)continue;
            var selected=Path.Combine(dir,name+".exe");
            if(!File.Exists(selected))continue;
            var current=Path.GetFullPath(selected);
            if(custom||File.Exists(Path.Combine(dir,name=="ffmpeg"?"ffprobe.exe":"ffmpeg.exe")))return current;
            match??=current;
        }
        if(match!=null)return match;
        throw new FileNotFoundException($"未找到 {name}.exe。请在“关于棱镜截图”中检查组件，或把完整 FFmpeg 的 bin 目录内容放在程序旁的 tools 文件夹。");
    }
}
