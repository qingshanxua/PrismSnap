using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using NAudio.CoreAudioApi;
using static PrismSnap.MovieTools;

namespace PrismSnap;

internal record CapturePlan(int X, int Y, int W, int H, int Fps, int Quality, bool Pointer, string Camera,
    bool Speaker, bool Mic, string Extension, string Folder, string? SpeakerId = null, string? MicId = null,RecordingPrefs? Settings=null);

/// <summary>WASAPI shared-mode input. Silence gaps in loopback packets are preserved on the timeline.</summary>
internal sealed class SoundTrack
{
    private readonly WasapiCapture input;
    private readonly MMDevice? selected;
    private readonly AudioPackets wave;
    private readonly TaskCompletionSource<Exception?> finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Stopwatch time = new();
    internal long Began {get;private set;}
    internal string WavePath {get;}
    public float Level=>wave.Level(time.Elapsed);
    public bool Ended => finished.Task.IsCompleted;

    internal SoundTrack(string path, bool playback, string? endpoint)
    {
        WavePath=path;
        // Start on a worker thread to avoid delivering audio callbacks to the UI dispatcher.
        try
        {
            if (!string.IsNullOrWhiteSpace(endpoint))
            {
                using var devices = new MMDeviceEnumerator();
                selected = devices.GetDevice(endpoint);
                input = playback ? new WasapiLoopbackCapture(selected) : new WasapiCapture(selected);
            }
            else input = playback ? new WasapiLoopbackCapture() : new WasapiCapture();
            wave = new AudioPackets(path,input.WaveFormat);
            input.DataAvailable += (_,e)=>wave.Write(e.Buffer,e.BytesRecorded,time.Elapsed);
            input.RecordingStopped += (_, e) => finished.TrySetResult(e.Exception);
            Began=Stopwatch.GetTimestamp();time.Start();
            input.StartRecording();
        }
        catch { input?.Dispose(); selected?.Dispose(); wave?.Dispose(); throw; }
    }
    internal async Task Stop()
    {
        time.Stop();
        try
        {
            input.StopRecording();
            var failed = await finished.Task.WaitAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(false);
            if (failed != null) throw failed;
            wave.Complete(time.Elapsed);
        }
        finally { input.Dispose(); selected?.Dispose(); wave.Dispose(); }
    }
}

internal sealed partial class CaptureEngine
{
    CapturePlan plan;
    readonly string cameraName;
    internal bool CameraOnly {get;}
    internal bool CameraOn=>plan.Camera.Length!=0;
    readonly string folder;
    readonly List<SoundTrack> tracks = new();
    readonly List<string> pieces = new();
    Process? video;
    Task<string>? log;
    string stem = "";
    int number;
    double priorDuration;
    readonly List<ZoomSpan> timeline=new();
    public string Folder => folder;
    public float Level => tracks.Select(t => t.Level).DefaultIfEmpty().Max();
    public bool Broken => video?.HasExited == true || sourceJob?.IsCompleted==true || tracks.Any(t => t.Ended);

    readonly Func<CapturePlan,string,List<string>> captureArguments;
    internal CaptureEngine(CapturePlan options,Func<CapturePlan,string,List<string>>? input=null)
    {
        deviceInput=input==null;
        captureArguments=input??GrabArgs;
        plan = options;cameraName=plan.Camera;
        CameraOnly=CameraOn&&plan.Settings?.CameraCorner==4;
        folder = Path.Combine(options.Folder, ".prismsnap-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
    }

    internal static List<string> GrabArgs(CapturePlan p, string file)
    {
        var args = Moves(p)?RawInput(p):new List<string>{"-hide_banner","-loglevel","info","-f","gdigrab","-framerate",N(p.Fps),
            "-draw_mouse",p.Pointer ? "1":"0","-offset_x",N(p.X),"-offset_y",N(p.Y),"-video_size",$"{p.W}x{p.H}","-i","desktop"};
        if (p.Camera != "")
        {
            if(p.Settings?.CameraCorner==4){args.RemoveRange(3,args.Count-3);args.AddRange(new[]{"-use_wallclock_as_timestamps","1"});}
            args.AddRange(new[]{"-thread_queue_size","16","-f","dshow","-rtbufsize","128M","-i","video="+p.Camera,
                "-filter_complex",CameraFilter(p),"-map","[v]"});
        }
        args.AddRange(new[]{"-nostats","-an","-c:v","libx264","-preset","ultrafast","-crf",N(p.Quality),"-pix_fmt","yuv420p","-r",N(p.Fps),
            "-fps_mode","cfr","-g",N(2*p.Fps),"-cluster_time_limit","1500","-flush_packets","1","-n",file});
        return args;
    }

    public async Task Start()
    {
        clicks.Clear();zooms.Clear();zoom=null;firstInput=null;LastVideoDelay=0;
        stem = Path.Combine(folder, (++number).ToString("D5"));
        try
        {
            if (plan.Speaker) tracks.Add(await Task.Run(() => new SoundTrack(stem + "-speaker.wav", true, plan.SpeakerId)));
            if (plan.Mic) tracks.Add(await Task.Run(() => new SoundTrack(stem + "-mic.wav", false, plan.MicId)));
            if (plan.Extension != ".mp3")
            {
                mover=Moves(plan)?MovingSource.For(plan):null;
                video = Launch("ffmpeg", captureArguments(plan, stem + ".mkv"));
                if(mover!=null){
                    var feed=mover;var input=video.StandardInput.BaseStream;
                    sourceJob=Task.Run(()=>feed.Send(input));
                }
                log = ReadCaptureLog(video.StandardError);
            }
            StartClock();
        }
        catch
        {
            foreach (var track in tracks) { try { await track.Stop(); } catch { } }
            tracks.Clear(); throw;
        }
    }

    public async Task EndSegment()
    {
        try
        {
            if(zoom!=null)ChangeZoom(0,0);clock.Stop();
            mover?.Stop();
            if (video != null && !video.HasExited&&mover==null)
            {
                try { await video.StandardInput.WriteLineAsync("q"); } catch (IOException) { }
            }
            var audio = Task.WhenAll(tracks.Select(t => t.Stop()));
            try{
                if (video != null)
                {
                    try { await video.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(18)); }
                    catch (TimeoutException) { video.Kill(true); throw new IOException("视频编码器未能正常结束，已保留临时片段。"); }
                    if(sourceJob!=null)await sourceJob;
                    var captureLog=await log!;
                    if (video.ExitCode != 0) throw new IOException(Error(captureLog));
                }
            }finally{await audio;}
            string segment = stem + "-mix.mkv";
            if(Prefs.AudioClicks&&clock.Elapsed.TotalSeconds>.001)
                ClickTrack(stem+"-click.wav",clicks,clock.Elapsed.TotalSeconds,Prefs.ClickVolume);
            double lag=LastVideoDelay=deviceInput?DelayFromTimestamp(firstInput,signalEpoch):0;
            var trim=tracks.ToDictionary(t=>t.WavePath,t=>Stopwatch.GetElapsedTime(t.Began,signalStart).TotalSeconds+lag);
            trim[stem+"-click.wav"]=lag;
            double duration=deviceInput?Math.Max(1d/Math.Max(1,plan.Fps),clock.Elapsed.TotalSeconds-lag):0;
            if(deviceInput)SegmentTiming.Capture(stem,trim,duration,Prefs).Write(stem);
            await Mix(plan.Extension == ".mp3" ? null : stem + ".mkv",
                new[] { stem + "-speaker.wav", stem + "-mic.wav",stem+"-click.wav" }.Where(File.Exists).ToArray(), segment,Prefs,trim,duration,forJoin:true);
            var meta=await Inspect(segment);
            timeline.AddRange(zooms.Where(z=>z.End>lag&&z.Start-lag<meta.Duration)
                .Select(z=>z with{Start=Math.Max(0,z.Start-lag)+priorDuration,End=Math.Min(z.End-lag,meta.Duration)+priorDuration}));
            priorDuration+=meta.Duration;
            pieces.Add(segment);
        }
        finally
        {
            video?.Dispose(); video = null; tracks.Clear();mover=null;sourceJob=null;
        }
    }

    internal static async Task Mix(string? source, string[] audio, string output,RecordingPrefs? options=null,
        IReadOnlyDictionary<string,double>? trim=null,double maximum=0,bool forJoin=false)
    {
        if (source == null && audio.Length == 0) throw new IOException("没有音频输入。");
        var a = new List<string> { "-loglevel", "error" };
        if (source != null) a.AddRange(new[] { "-i", source });
        foreach (var sound in audio) a.AddRange(new[] { "-i", sound });
        if (source != null) a.AddRange(new[] { "-map", "0:v:0", "-c:v", "copy" });
        if (audio.Length > 0)
        {
            int start = source == null ? 0 : 1;
            var af = MixFilters(start,audio,options??new(),source!=null,trim);
            a.AddRange(new[] { "-filter_complex", af + "[sound]", "-map", "[sound]", "-ac", "2", "-ar", "48000" });
            // Streaming AAC priming per pause would introduce padding repeatedly.
            // Keep stop/resume pieces lossless and encode audio once on final save.
            if (forJoin) a.AddRange(new[]{"-c:a","flac","-sample_fmt","s16","-compression_level","1","-frame_size","480"});
            else a.AddRange(new[]{"-c:a","aac","-b:a",N(options?.AudioBitrate??192)+"k"});
            if (source != null && (!forJoin || maximum<=0)) a.Add("-shortest");
        }
        if(maximum>0)a.AddRange(new[]{"-t",N(maximum)});
        a.AddRange(new[] { "-n", output });
        await Run("ffmpeg", a);
    }

    internal static async Task Join(string folder, IEnumerable<string> parts, string output, int quality,int audioRate=192,CancellationToken token=default,Action<double>? progress=null)
    {
        var list = Path.Combine(folder, "concat.txt");
        var sources=parts.ToArray();
        if(sources.Length==0)throw new IOException("未生成有效片段。");
        var first=await Inspect(Path.Combine(folder,Path.GetFileName(sources[0])),token);
        bool timedAudio=first.AudioCodec=="flac";
        File.WriteAllLines(list,sources.Select(path => "file '" + Path.GetFileName(path) + "'"), new UTF8Encoding(false));
        string temp = TemporaryOutput(output);
        var args = new List<string> { "-hide_banner", "-loglevel", "error","-xerror","-nostats","-progress","pipe:1", "-f", "concat", "-safe", "1", "-i", list };
        if (Path.GetExtension(output) == ".mp3") args.AddRange(new[] { "-vn", "-c:a", "libmp3lame", "-b:a", N(audioRate)+"k" });
        else if (Path.GetExtension(output) == ".wmv") args.AddRange(new[] { "-c:v", "wmv2", "-q:v", N(Math.Clamp(quality - 16, 2, 12)), "-c:a", "wmav2", "-b:a", N(Math.Min(192,audioRate))+"k" });
        else if(timedAudio) args.AddRange(new[]{"-c:v","copy","-c:a","aac","-b:a",N(audioRate)+"k","-movflags","+faststart"});
        else args.AddRange(new[] { "-c", "copy", "-movflags", "+faststart" });
        if(timedAudio)args.AddRange(new[]{"-af","aresample=async=1:min_hard_comp=0.005:first_pts=0"});
        args.AddRange(new[] { "-n", temp });
        try
        {
            await Run("ffmpeg", args,token,progress);
            var check = await Inspect(temp,token);
            if (check.Duration <= 0 || (Path.GetExtension(output) == ".mp3" ? !check.Sound : check.Width < 1)) throw new IOException("录制片段过短或设备未提供有效数据。");
            if(first.Sound && (!check.Sound || (check.AudioDuration>0 && check.VideoDuration>0 &&
                    check.VideoDuration-check.AudioDuration>Math.Max(.15,2/first.Fps))))
                throw new IOException("保存后音轨短于画面。已保留原片段，请检查音频来源并重试。");
            token.ThrowIfCancellationRequested();File.Move(temp, output);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public async Task<string> Finish(string? explicitFile=null,CancellationToken token=default,Action<double>? progress=null,bool wmv=false)
    {
        if (pieces.Count == 0) throw new IOException("未生成有效片段。");
        token.ThrowIfCancellationRequested();
        var writing=wmv&&plan.Extension==".mp4"?plan with{Extension=".wmv"}:plan;
        var output=explicitFile==null?UniqueName(writing,DateTime.Now):Path.GetFullPath(explicitFile);
        if(!Path.GetExtension(output).Equals(writing.Extension,StringComparison.OrdinalIgnoreCase))throw new IOException("保存格式与录制计划不一致。");
        if(File.Exists(output)||Directory.Exists(output))throw new IOException("目标已存在，请换一个文件名。");
        if(plan.Extension!=".mp3"&&((Prefs.Title&&!prepended)||Prefs.Sharpen||Prefs.MaxWidth>0||timeline.Count>0)){
            var source=Path.Combine(folder,"assembled-"+Guid.NewGuid().ToString("N")+".mp4");
            var ready=TemporaryOutput(output);
            try{
                await Join(folder,pieces,source,plan.Quality,Prefs.AudioBitrate,token,t=>progress?.Invoke(t*.18));
                await ApplyVideoEffects(source,ready,Prefs,timeline,!prepended,token,t=>progress?.Invoke(priorDuration*.18+t*.82));
                token.ThrowIfCancellationRequested();
                File.Move(ready,output);
            }finally{if(File.Exists(source))File.Delete(source);if(File.Exists(ready))File.Delete(ready);}
        }else await Join(folder,pieces,output,plan.Quality,Prefs.AudioBitrate,token,progress);
        // Remove only the exact temporary tracks belonging to this recording.
        try
        {
            ClearOwnedTracks();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return output;
    }
}
