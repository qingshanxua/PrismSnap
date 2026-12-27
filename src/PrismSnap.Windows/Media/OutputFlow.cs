using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace PrismSnap;
internal static partial class MovieTools
{
    internal static bool SameFile(string x,string y)=>Path.GetFullPath(x).Equals(Path.GetFullPath(y),StringComparison.OrdinalIgnoreCase);
    internal static string ProgressText(double written,double total,TimeSpan spent)
    {
        string elapsed=Clock(spent.TotalSeconds);
        if(written<=0||total<=0)return $"已用 {elapsed}    ·    正在准备";
        var p=Math.Clamp(written/total,0.0,.999);
        double left=Math.Max(0,Math.Min(86399,spent.TotalSeconds*(1-p)/p));
        return $"{p:P0}    ·    已用 {elapsed}    ·    预计剩余 {Clock(left)}";
    }
    internal static string Summary(long oldSize,long newSize)
    {
        static string Size(long n)=>n>=1048576?$"{n/1048576d:0.##} MB":$"{n/1024d:0.#} KB";
        return $"{Size(oldSize)} → {Size(newSize)}"+(newSize<oldSize?$"    节省 {1-newSize/(double)oldSize:P1}":"");
    }
    internal static async Task<string?> KeepInterrupted(string tmp,string original,string target,Func<string,MediaInfo,string?> choose)
    {
        if(!File.Exists(tmp)||new FileInfo(tmp).Length<64)return null;
        var suffix=Path.GetExtension(target);
        bool sound=suffix.Equals(".mp3",StringComparison.OrdinalIgnoreCase)||suffix.Equals(".m4a",StringComparison.OrdinalIgnoreCase);
        MediaInfo media;
        try{
            media=await Inspect(tmp);
            if(!double.IsFinite(media.Duration)||media.Duration<.005||!(sound?media.Sound:media.Width>0))return null;
            await Run("ffmpeg",new[]{"-v","error","-xerror","-i",tmp,"-map",sound?"0:a:0":"0:v:0","-t","0.15","-f","null","-"});
        }catch(Exception ex) when(ex is IOException or System.Text.Json.JsonException or InvalidOperationException){return null;}
        string? result=choose(target,media);
        if(string.IsNullOrWhiteSpace(result))return null;
        if(!Path.GetExtension(result).Equals(suffix,StringComparison.OrdinalIgnoreCase)||SameFile(original,result)||SameFile(target,result)||SameFile(tmp,result)||File.Exists(result))
            throw new IOException("请使用新的文件名和相同的扩展名来保留已经处理的部分。");
        File.Move(tmp,result,false);return result;
    }
    internal static string? AskPartial(Window owner,string target,MediaInfo m)
    {
        if(!owner.IsLoaded||!owner.IsVisible)return null;
        string ext=Path.GetExtension(target);
        if(MessageBox.Show(owner,$"已生成可以播放的 {Clock(m.Duration)} 片段。要单独保存这一部分吗？","停止处理",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.Yes)!=MessageBoxResult.Yes)return null;
        var dialog=new SaveFileDialog{FileName=Path.GetFileNameWithoutExtension(target)+"_片段"+ext,Filter=ext[1..].ToUpperInvariant()+"|*"+ext,
            InitialDirectory=Path.GetDirectoryName(target),DefaultExt=ext,OverwritePrompt=false};
        while(dialog.ShowDialog(owner)==true){
            if(!SameFile(target,dialog.FileName)&&!File.Exists(dialog.FileName)&&Path.GetExtension(dialog.FileName).Equals(ext,StringComparison.OrdinalIgnoreCase))return dialog.FileName;
            MessageBox.Show(owner,"请使用一个新文件名，保留源文件与原定目标。");
        }
        return null;
    }
    internal static MovieEdit Conversion(string source,string output,MediaInfo info,int quality,int maxWidth,int rate,bool sharpen)
    {
        if(!File.Exists(source))throw new FileNotFoundException("请指定存在的源文件。");
        if(string.IsNullOrWhiteSpace(output)||SameFile(source,output))throw new IOException("请另选目标文件，保留原片。");
        string ext=Path.GetExtension(output).ToLowerInvariant();
        if(ext is not(".mp4" or ".wmv" or ".m4a" or ".mp3" or ".gif"))throw new ArgumentException("请选择有效的输出类型。");
        if((ext==".mp3"||ext==".m4a")&&!info.Sound)throw new ArgumentException("源文件中没有音轨。");
        if(info.Width==0&&ext is not(".mp3" or ".m4a"))throw new ArgumentException("纯音频源需要选择音频格式。");
        if(!double.IsFinite(info.Duration)||info.Duration<=0)throw new ArgumentException("未读取到有效时长。");
        if(quality<0||quality>4||maxWidth<0||maxWidth>16384||(rate<64||rate>320))throw new ArgumentException("请检查输出参数。");
        return new MovieEdit(source,output,0,info.Duration,0,0,1,.5,.5,maxWidth,new[]{15,18,22,28,32}[quality],false,
            new(),Options:new(Sharpen:sharpen,Bitrate:rate));
    }
}