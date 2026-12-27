using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace PrismSnap;

internal record MediaInfo(int Width, int Height, double Duration, bool Sound, double Fps = 30)
{
    // Source dimensions never change. Marks, masks and titles share the working canvas.
    internal string? AudioCodec { get; init; }
    internal double AudioDuration {get; init;}
    internal double VideoDuration {get; init;}
    internal int VariableRate { get; init; }
    internal FrameTimes? PacketClock { get; init; }
    internal double Cadence=>VariableRate>0?VariableRate:Fps;
    internal int SourceWidth { get; private init; }
    internal int SourceHeight { get; private init; }
    internal int OriginalWidth => SourceWidth==0?Width:SourceWidth;
    internal int OriginalHeight => SourceHeight==0?Height:SourceHeight;
    internal bool Reduced => SourceWidth!=0;
    internal MediaInfo WithCanvas(int w,int h)
    {
        if(w==OriginalWidth&&h==OriginalHeight)return this with{Width=w,Height=h,SourceWidth=0,SourceHeight=0};
        if(w<2||h<2||w>OriginalWidth||h>OriginalHeight||w>16384||h>16384||(w&1)!=0||(h&1)!=0||(long)w*h>66000000)
            throw new InvalidDataException("编辑宽高须为偶数，并且不能大于原片。");
        return this with{Width=w,Height=h,SourceWidth=OriginalWidth,SourceHeight=OriginalHeight};
    }
}
internal record MovieMask(int X,int Y,int Width,int Height,int Amount,bool Mosaic);
internal record TimedLayer(string File,double From,double To,List<MovieMask>? Masks=null);
internal record CutSpan(double Start, double End);
internal record ZoomSpan(double Start, double End, double Factor, double X, double Y, double Ease = 0);
internal record TitlePage(string File, double At, double Length);
internal record MovieEdit(string Input, string Output, double Start, double End, double CutFrom, double CutTo,
    double Zoom, double CenterX, double CenterY, int MaxWidth, int Quality, bool Mute, List<TimedLayer> Layers,
    List<CutSpan>? Cuts = null, List<ZoomSpan>? Zooms = null, TitlePage? Title = null,
    List<TitlePage>? MoreTitles = null, EncodeOptions? Options = null);
internal sealed record EncodeOptions(int GifColors=256, int GifFps=12, int Dither=1, bool Sharpen=false,
    double Volume=1, int Height=0, bool Exact=false, int Bitrate=192);


/// <summary>FFmpeg adapter. File paths and device names are passed as individual arguments without a shell.</summary>
internal static partial class MovieTools
{
    internal static string N(double n) => n.ToString("0.######", CultureInfo.InvariantCulture);
    internal static string Clock(double seconds) => TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(@"hh\:mm\:ss\.f");
    internal static string Locate(string name)=>ToolPaths.Resolve(name);
    internal static Process Launch(string tool, IEnumerable<string> args,string? toolDirectory=null)
    {
        var options = new ProcessStartInfo(ToolPaths.Resolve(tool,toolDirectory))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var arg in args) options.ArgumentList.Add(arg);
        var child = Process.Start(options) ?? throw new IOException($"启动 {tool} 失败。");
        MediaJob.Attach(child);
        return child;
    }

    internal static string Error(string message)
    {
        message = message.Trim();
        return string.IsNullOrEmpty(message) ? "媒体处理失败，请检查输入文件、设备和磁盘空间。" :
            message.Length > 900 ? message[^900..] : message;
    }

    internal static bool IdleStartup(bool outputSeen,int threads,TimeSpan first,TimeSpan second)=>
        !outputSeen&&threads==1&&first==second&&first<=TimeSpan.FromMilliseconds(32);

    internal static async Task<string> Run(string tool, IEnumerable<string> args, CancellationToken token = default, Action<double>? progress = null,bool graceful=false,string? toolDirectory=null)
    {
        // Batch conversion and probing never read the console. Interactive recording uses Launch separately.
        var argv=args.ToArray();
        for(int attempt=0;;attempt++){
            token.ThrowIfCancellationRequested();
            using var p=Launch(tool,argv,toolDirectory);
            using var cancel=token.Register(()=>{
                try{
                    if(!graceful){p.Kill(true);return;}
                    // Give the encoder time to flush the last packet and write the container trailer.
                    _=Task.Run(async()=>{
                        try{
                            if(!p.HasExited)await p.StandardInput.WriteLineAsync("q");
                            await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(12));
                        }catch{try{if(!p.HasExited)p.Kill(true);}catch{}}
                    });
                }catch{}
            });
            if(!graceful)p.StandardInput.Close();
            int wrote=0,stalled=0;
            using var watch=new CancellationTokenSource();
            async Task CheckStartup(){
                try{
                    await Task.Delay(10000,watch.Token).ConfigureAwait(false);
                    if(p.HasExited||Volatile.Read(ref wrote)>0)return;
                    var start=p.TotalProcessorTime;
                    await Task.Delay(20000,watch.Token).ConfigureAwait(false);
                    if(p.HasExited||watch.IsCancellationRequested)return;
                    p.Refresh();
                    if(IdleStartup(Volatile.Read(ref wrote)>0,p.Threads.Count,start,p.TotalProcessorTime)){
                        Interlocked.Exchange(ref stalled,1);
                        p.Kill(true);
                    }
                }catch(OperationCanceledException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            }
            var checker=CheckStartup();
            var errors=new StringBuilder();
            async Task DrainError()
            {
                while(await p.StandardError.ReadLineAsync().ConfigureAwait(false) is string msg){
                    Interlocked.Exchange(ref wrote,1);
                    if(errors.Length>32000)errors.Remove(0,16000);errors.AppendLine(msg);
                }
            }
            var err=DrainError();
            var output=new StringBuilder();
            try{
                while(await p.StandardOutput.ReadLineAsync() is string line){
                    Interlocked.Exchange(ref wrote,1);
                    if(progress!=null){
                        if(line.StartsWith("out_time_us=")&&long.TryParse(line[12..],out var us))progress(us/1e6);
                    }else output.AppendLine(line);
                }
                await p.WaitForExitAsync();
                await err;
                token.ThrowIfCancellationRequested();
            }finally{watch.Cancel();await checker;}
            if(stalled!=0){
                if(attempt==0)continue;
                throw new TimeoutException(tool+" 两次未能启动。请检查本地媒体工具路径及磁盘状态。");
            }
            if(p.ExitCode!=0)throw new IOException(Error(errors.ToString()));
            return output.ToString();
        }
    }

    public static async Task<string[]> Devices()
    {
        // DirectShow lists devices without opening an input stream.
        using var p = Launch("ffmpeg", new[] { "-hide_banner", "-list_devices", "true", "-f", "dshow", "-i", "dummy" });
        var err = await p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        return Regex.Matches(err, "\"([^\"]+)\"\\s+\\(video\\)").Select(m => m.Groups[1].Value).Distinct().ToArray();
    }

    internal static async Task<MediaInfo> Inspect(string file, CancellationToken token = default)
    {
        var raw = await Run("ffprobe", new[] { "-v", "error", "-of", "json", "-show_entries", "format=duration:stream=codec_type,codec_name,width,height,avg_frame_rate,duration:stream_side_data=rotation", file }, token);
        using var doc = JsonDocument.Parse(raw);
        int w = 0, h = 0; bool a = false; double fps = 30; string? audioCodec=null;
        double audioSeconds=0,videoSeconds=0;
        foreach (var st in doc.RootElement.GetProperty("streams").EnumerateArray())
        {
            double length=0;
            if(st.TryGetProperty("duration",out var field))
                double.TryParse(field.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out length);
            if (st.GetProperty("codec_type").GetString() == "audio") {
                if(!a)audioSeconds=length;
                a=true;
                if (st.TryGetProperty("codec_name",out var name)) audioCodec??=name.GetString();
            }
            if (w == 0 && st.GetProperty("codec_type").GetString() == "video")
            {
                videoSeconds=length;
                w = st.GetProperty("width").GetInt32(); h = st.GetProperty("height").GetInt32();
                if (st.TryGetProperty("avg_frame_rate", out var rate) && rate.GetString()?.Split('/') is [string n, string d]
                    && int.TryParse(n, out int top) && int.TryParse(d, out int bottom) && bottom > 0 && top > 0)
                    fps = Math.Clamp((double)top / bottom, 1, 240);
                if (st.TryGetProperty("side_data_list", out var side))
                    foreach (var item in side.EnumerateArray())
                        if (item.TryGetProperty("rotation", out var turn) && turn.GetInt32() % 180 != 0) (w, h) = (h, w);
            }
        }
        double duration = 0;
        if (doc.RootElement.GetProperty("format").TryGetProperty("duration", out var prop))
            double.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out duration);
        return new MediaInfo(w,h,duration,a,fps){AudioCodec=audioCodec,AudioDuration=audioSeconds,VideoDuration=videoSeconds};
    }

    internal static string TemporaryOutput(string file) =>
        Path.Combine(Path.GetDirectoryName(file)!, ".ps-" + Guid.NewGuid().ToString("N") + Path.GetExtension(file));

    internal static async Task Render(MovieEdit e, MediaInfo info, Action<double>? progress, CancellationToken token,Func<string,MediaInfo,string?>? partial=null)
    {
        if (Path.GetFullPath(e.Input).Equals(Path.GetFullPath(e.Output),StringComparison.OrdinalIgnoreCase))
            throw new IOException("请使用新文件名，保留源文件。");
        var ext=Path.GetExtension(e.Output).ToLowerInvariant();
        var args=BuildTimeline(e, info, ext, out var filters);
        int rate = Math.Clamp(e.Options?.Bitrate??192,64,320);
        if (filters.Length<=12000) args.AddRange(new[]{"-filter_complex",filters});
        else args.AddRange(new[]{"-filter_complex_script","@graph"});
        if (ext is not (".mp3" or ".m4a")) args.AddRange(new[]{"-map","[v]"});
        if (ext!=".gif" && info.Sound && (!e.Mute || ext is ".mp3" or ".m4a"))
            args.AddRange(new[]{"-map","[a]","-ac","2","-ar","48000"});
        switch (ext)
        {
            case ".mp4": args.AddRange(new[] { "-c:v", "libx264", "-preset", "veryfast", "-crf", N(e.Quality), "-movflags", "+faststart", "-c:a", "aac", "-b:a", rate+"k" }); break;
            case ".wmv": args.AddRange(new[] { "-c:v", "wmv2", "-q:v", N(Math.Clamp(e.Quality - 16, 2, 14)), "-c:a", "wmav2", "-b:a", "160k" }); break;
            case ".mp3": args.AddRange(new[] { "-c:a", "libmp3lame", "-b:a", rate+"k" }); break;
            case ".m4a": args.AddRange(new[] { "-c:a", "aac", "-b:a", rate+"k" }); break;
            case ".gif": args.AddRange(new[] { "-loop", "0" }); break;
            default: throw new ArgumentException("未支持该导出格式。");
        }
        var temp = TemporaryOutput(e.Output);
        args.AddRange(new[] { "-n", temp });
        string? script=null;
        try
        {
            if (args.IndexOf("-filter_complex_script") is int k && k>=0)
            {
                script=Path.Combine(Path.GetTempPath(),"prism-"+Guid.NewGuid().ToString("N")+".txt");
                File.WriteAllText(script,filters,new UTF8Encoding(false));args[k+1]=script;
            }
            if (args.Sum(a=>a.Length+3)>32000)throw new ArgumentException("图层单独区间数量过多，请分段导出。");
            try{await Run("ffmpeg",args,token,progress,partial!=null);}
            catch(OperationCanceledException) when(partial!=null){
                await KeepInterrupted(temp,e.Input,e.Output,partial);
                throw;
            }
            if (new FileInfo(temp).Length < 64) throw new IOException("未生成有效的媒体内容。");
            token.ThrowIfCancellationRequested();File.Move(temp, e.Output, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); if (script!=null && File.Exists(script)) File.Delete(script); }
    }

}
