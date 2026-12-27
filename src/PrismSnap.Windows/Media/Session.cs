using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Globalization;

namespace PrismSnap;
internal sealed record Session(DateTime Due,DateTime? End,int Seconds,bool ClockStart)
{
    public bool Timed=>ClockStart||End!=null;
    public DateTime? Until=>End??(Seconds==0?null:Due.AddSeconds(Seconds));
    public string Duration=>Seconds==0?"手动停止":TimeSpan.FromSeconds(Seconds).ToString(Seconds>=86400?@"d\.hh\:mm\:ss":@"hh\:mm\:ss");
    internal static Session Parse(string start,string end,DateTime now,bool requireTime=false)
    {
        var (wait,at)=RecorderWindow.ParseWhen(start,now);
        var due=at??now.AddSeconds(wait);
        var (length,stop)=RecorderWindow.ParseWhen(end,due);
        var result=new Session(due,stop,length,at.HasValue);
        if(requireTime&&length<10)throw new ArgumentException("定时录制时长必须至少为 10 秒。");
        return result;
    }
    internal static string Folder(string path)
    {
        if(string.IsNullOrWhiteSpace(path))throw new ArgumentException("请选择保存录制文件的文件夹。");
        string absolute=Path.GetFullPath(path.Trim());
        if(File.Exists(absolute)||absolute.Length>28000)throw new ArgumentException("请选择有效的输出文件夹。");
        return absolute;
    }
    internal static string FileTarget(string folder,string stem,string suffix)
    {
        string name=stem.Trim();
        if(name.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))name=name[..^suffix.Length];
        if(name.Length==0||name.Length>170||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.EndsWith('.')||
           Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
           throw new ArgumentException("请检查文件名，避开空名、保留名、路径符号或过长的名称。");
        string path=Path.Combine(Folder(folder),name+suffix);
        if(File.Exists(path)||Directory.Exists(path))throw new IOException("文件名已存在，请使用新名称。");
        return path;
    }
    internal static string Clock(DateTime? when)=>when?.ToString("MM-dd   HH:mm:ss",CultureInfo.InvariantCulture)??"手动停止";
    internal static string Suffix(int i)=>i switch{0=>".mp4",1=>".wmv",2=>".mp3",_=>throw new ArgumentException("请先选择输出格式。")};
    internal static bool Expired(DateTime? end,DateTime now,int limit,double elapsed,bool paused)=>
        end.HasValue?now>=end.Value:!paused&&limit>0&&elapsed>=limit;
    internal static bool PowerAllowed(bool optIn,bool completed,bool abandoned,bool aborted,bool saved)=>
        optIn&&completed&&!abandoned&&!aborted&&saved;
}

internal sealed partial class CaptureEngine
{
    internal long TemporaryBytes=>pieces.Sum(x=>new FileInfo(x).Length);
    internal double Length=>priorDuration;
    internal int Segments=>pieces.Count;
    internal string Suffix=>plan.Extension;
    internal void Discard()
    {
        if(video!=null||tracks.Count>0||clock.IsRunning)throw new InvalidOperationException("请先暂停录制。");
        ClearOwnedTracks();
    }
    // Enumerate only files this instance created. Extra files are preserved.
    void ClearOwnedTracks()
    {
        foreach(var part in pieces){
            var prefix=part[..^8];
            foreach(string suffix in new[]{"-mix.mkv","-speaker.wav","-mic.wav","-click.wav",".mkv",".sync.json"})File.Delete(prefix+suffix);
        }
        File.Delete(Path.Combine(folder,"concat.txt"));
        if(Directory.Exists(folder)&&!Directory.EnumerateFileSystemEntries(folder).Any())Directory.Delete(folder,false);
        pieces.Clear();priorDuration=0;timeline.Clear();
    }
}