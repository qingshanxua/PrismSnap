using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using static PrismSnap.MovieTools;

namespace PrismSnap;

internal sealed record RecordingPrefs
{
    public int CameraCorner {get;set;}=3;
    public int Shape {get;set;}=1;
    public int CameraPct {get;set;}=22;
    public int Stroke {get;set;}=2;
    public string StrokeColor {get;set;}="#FFFFFF";
    public bool Shadow {get;set;}=true;
    public bool Flush {get;set;}
    public bool CameraControls {get;set;}=true;
    public bool FlipCamera {get;set;}
    public int CursorSize {get;set;}=46;
    public string Highlight {get;set;}="#FFBE00";
    public bool Follow {get;set;}
    public bool TrackRegion {get;set;}
    public bool AcrossScreens {get;set;}
    public bool Star {get;set;}
    public int Zoom {get;set;}=2;
    public bool AudioClicks {get;set;}
    public bool ReviewStart {get;set;}=true;
    public bool ReviewEnd {get;set;}=true;
    public int AudioBitrate {get;set;}=192;
    public int ClickVolume {get;set;}=50;
    public int MicGain {get;set;}=100;
    public int LoopGain {get;set;}=100;
    public bool Boost {get;set;}
    public bool Meter {get;set;}=true;
    public bool Boundary {get;set;}=true;
    public string BoundaryColor {get;set;}="#E95D48";
    public bool Blink {get;set;}
    public bool Thin {get;set;}=true;
    public bool Compact {get;set;}
    public string PanelColor {get;set;}="#F5F7FB";
    public bool Beep {get;set;}
    public bool Esc {get;set;}=true;
    public string Pause {get;set;}="Ctrl+Alt+F8";
    public string Stop {get;set;}="Ctrl+Alt+F9";
    public string ToggleZoom {get;set;}="Ctrl+Alt+F7";
    public System.Collections.Generic.List<string> Templates {get;set;}=new(){"录制_$Y$M$D_$H$N$S_###","演示_{date}_{time}_@@@","课件_#####","{width}x{height}_$Y-$M-$D_###"};
    public string Template {get;set;}="录制_$Y$M$D_$H$N$S_###";
    public int Count {get;set;}=1;
    public int After {get;set;}
    public int MaxWidth {get;set;}
    public bool Sharpen {get;set;}
    public int FixedWidth {get;set;}=1280;
    public int FixedHeight {get;set;}=720;
    public int LastX {get;set;}
    public int LastY {get;set;}
    public int LastW {get;set;}
    public int LastH {get;set;}
    public string LastFile {get;set;}="";
    public bool Title {get;set;}
    public bool ManualTitle {get;set;}
    public bool NarrateTitle {get;set;}
    public CardStyle Cover {get;set;}=new();
    public string Heading {get;set;}="";
    public string Description {get;set;}="";
    public int TitleLength {get;set;}=3;
    public int Format {get;set;}
    public int Fps {get;set;}=2;
    public int Quality {get;set;}=1;
    public bool Cursor {get;set;}=true;
    public bool ClickHalo {get;set;}
    public string Folder {get;set;}="";
    public string SelectedMic {get;set;}="";
    public string SelectedSpeaker {get;set;}="";
    public static string Hex(string value)
    {
        if(!Regex.IsMatch(value??"","^#[0-9a-fA-F]{6}$"))throw new ArgumentException("颜色请填写如 #197562 的十六进制值。");
        return value!;
    }
}
internal sealed partial class CaptureEngine
{
    RecordingPrefs Prefs=>plan.Settings??new();
    readonly List<double> clicks=new();
    readonly List<ZoomSpan> zooms=new();
    readonly Stopwatch clock=new();
    (double start,double x,double y)? zoom;
    internal bool IsZoomed=>zoom!=null;
    internal void ClickAtCursor(){if(Prefs.AudioClicks&&clock.IsRunning)clicks.Add(clock.Elapsed.TotalSeconds);}
    internal bool ZoomFull=>timeline.Count+zooms.Count>=MaxZooms;
    internal void ChangeZoom(int x,int y)
    {
        if(!clock.IsRunning||plan.Extension==".mp3")return;
        double at=clock.Elapsed.TotalSeconds;
        if(zoom is {} z){
            if(at-z.start>.04)zooms.Add(new(z.start,at,Prefs.Zoom,z.x,z.y,.2));zoom=null;
        }else if(!ZoomFull){
            var source=Bounds;
            zoom=(at,Math.Clamp((x-source.X)/(double)source.Width,0,1),Math.Clamp((y-source.Y)/(double)source.Height,0,1));
        }
    }
    internal static string CameraFilter(CapturePlan plan)
    {
        var opt=plan.Settings??new RecordingPrefs();
        string mirror=opt.FlipCamera?",hflip":"";
        if(opt.CameraCorner==4)
            return $"[0:v]setpts=PTS-STARTPTS{mirror},scale={plan.W}:{plan.H}:force_original_aspect_ratio=increase,crop={plan.W}:{plan.H},setsar=1[v]";
        int gap=opt.Flush?0:Math.Min(12,Math.Min(plan.W,plan.H)/16);
        int w=Math.Max(4,Math.Min(Math.Min(plan.W*opt.CameraPct/100,plan.W-gap*2),plan.H-gap*2)&~1);
        int h=opt.Shape is 2 or 3 or 4?w:Math.Max(4,(w*9/16)&~1);
        int edge=Math.Clamp(opt.Stroke,0,Math.Max(0,Math.Min(w,h)/4-1));
        int x=opt.CameraCorner%2==1?plan.W-w-gap:gap,y=opt.CameraCorner>=2?plan.H-h-gap:gap;
        var color="0x"+RecordingPrefs.Hex(opt.StrokeColor)[1..];
        string Mask(int d)
        {
            int rx=Math.Max(1,w/2-d),ry=Math.Max(1,h/2-d);
            if(opt.Shape is 4 or 5)return $"lte(pow((X-{w/2}+.5)/{rx},2)+pow((Y-{h/2}+.5)/{ry},2),1)";
            if(opt.Shape is 1 or 3){
                int r=Math.Max(1,h/7-d);
                return $"lte(pow(max(abs(X-{w/2}+.5)-{rx-r},0),2)+pow(max(abs(Y-{h/2}+.5)-{ry-r},0),2),{r*r})";
            }
            return $"between(X,{d},{w-1-d})*between(Y,{d},{h-1-d})";
        }
        var g=new List<string>{
            "[0:v]setpts=PTS-STARTPTS[desktop]",
            $"[1:v]setpts=PTS-STARTPTS{mirror},scale={w}:{h}:force_original_aspect_ratio=increase,crop={w}:{h},setsar=1,format=yuv444p[camera]",
            $"nullsrc=s={w}x{h}:r={plan.Fps}:d=0.1,format=gray,geq=lum='255*{Mask(edge)}',trim=end_frame=1[inside]",
            "[camera][inside]alphamerge=eof_action=repeat[cam]",
            $"color=c={color}:s={w}x{h}:r={plan.Fps},format=yuv444p[rim]",
            $"nullsrc=s={w}x{h}:r={plan.Fps}:d=0.1,format=gray,geq=lum='255*{Mask(0)}',trim=end_frame=1[outside]",
            "[rim][outside]alphamerge=eof_action=repeat[outline]",
            "[outline][cam]overlay=shortest=1:format=auto,format=yuva420p[feed]"
        };
        if(opt.Shadow){
            g.Add("[feed]split[face][sx]");g.Add("[sx]format=rgba,colorchannelmixer=rr=0:gg=0:bb=0:aa=0.46,gblur=sigma=2[shadow]");
            g.Add($"[desktop][shadow]overlay={x+3}:{y+4}:shortest=1[screen]");
            g.Add($"[screen][face]overlay={x}:{y}:shortest=1[v]");
        }else g.Add($"[desktop][feed]overlay={x}:{y}:shortest=1[v]");
        return string.Join(";",g);
    }

    // The optional click track is synthesized locally, without touching system audio settings.
    internal static void ClickTrack(string file,IReadOnlyList<double> points,double duration,int volume)
    {
        const int rate=48000;
        int samples=checked((int)Math.Ceiling(duration*rate));
        if(samples<1||samples>int.MaxValue/2-24)throw new ArgumentException("声音片段过长，请暂停录制再继续。");
        using var fs=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        using var b=new BinaryWriter(fs,Encoding.ASCII);
        b.Write("RIFF"u8);b.Write(36+2*samples);b.Write("WAVEfmt "u8);b.Write(16);b.Write((short)1);b.Write((short)1);
        b.Write(rate);b.Write(rate*2);b.Write((short)2);b.Write((short)16);b.Write("data"u8);b.Write(samples*2);
        fs.SetLength(44L+samples*2L);
        foreach(var t in points)
        {
            int i=(int)Math.Round(t*rate);if(i<0||i>=samples)continue;
            fs.Position=44L+2L*i;
            for(int j=0;j<Math.Min(samples-i,1450);j++)
                b.Write((short)(25000*Math.Clamp(volume,0,100)/100d*Math.Exp(-j/245d)*Math.Sin(.58*j+.00006*j*j)));
        }
    }
    internal static string MixFilters(int start,string[] inputs,RecordingPrefs opt,bool video,IReadOnlyDictionary<string,double>? trim=null)
    {
        var filters=new List<string>();var suffix="";
        for(int i=0;i<inputs.Length;i++)
        {
            string name=Path.GetFileNameWithoutExtension(inputs[i]);
            bool speaker=name.EndsWith("-speaker",StringComparison.OrdinalIgnoreCase);
            double gain=speaker?opt.LoopGain/100d:name.EndsWith("-mic",StringComparison.OrdinalIgnoreCase)?opt.MicGain/100d:1d;
            string compressor=speaker&&opt.Boost?",acompressor=threshold=0.12:ratio=3:attack=10:release=160:makeup=2":"";
            double offset=trim!=null&&trim.TryGetValue(inputs[i],out var cut)?cut:0;
            string sync=offset>.00001?$"atrim=start={N(offset)},asetpts=PTS-STARTPTS,":
                offset<-.00001?$"adelay=delays={N(Math.Round(-offset*1000))}:all=1,":"";
            filters.Add($"[{start+i}:a]{sync}aresample=48000,aformat=channel_layouts=stereo,volume={N(Math.Clamp(gain,0,4))}{compressor}[s{i}]");
            suffix+=$"[s{i}]";
        }
        filters.Add(suffix+(inputs.Length>1?$"amix=inputs={inputs.Length}:duration=longest:normalize=0,":"")+"alimiter=limit=0.96:latency=1"+(video?",apad":""));
        return string.Join(";",filters);
    }

    internal static Func<string,DateTime,int,int,int,string>? FileName{get;set;}
    internal static string UniqueName(CapturePlan p,DateTime now)
    {
        var opt=p.Settings??new();
        for(int i=0;i<9999;i++)
        {
            int n=Math.Max(1,opt.Count);
            string text=FileName?.Invoke(opt.Template,now,n,p.W,p.H)??$"录制_{now:yyyyMMdd_HHmmss_fff}_{n:D3}";
            if(i>0&&!opt.Template.Contains('#')&&!opt.Template.Contains("{n"))text+="_"+(i+1);
            if(Path.GetFileName(text)!=text||string.IsNullOrWhiteSpace(text))throw new InvalidDataException("请检查录制文件名。");
            var result=Path.Combine(p.Folder,text+p.Extension);
            opt.Count=n==int.MaxValue?1:n+1;
            if(!File.Exists(result)&&!Directory.Exists(result))return result;
        }
        throw new IOException("文件名重复次数过多，请调整模板或计数器。");
    }
    internal static async Task ApplyVideoEffects(string input,string output,RecordingPrefs opt,List<ZoomSpan> regions,bool first,System.Threading.CancellationToken token=default,Action<double>? progress=null)
    {
        var info=await Inspect(input,token);
        var filtered=regions.Where(z=>z.Start<info.Duration-1/info.Fps).Select(z=>z with{End=Math.Min(z.End,info.Duration)}).ToList();
        TitlePage? page=null;
        string cover=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output))!,".cover-"+Guid.NewGuid().ToString("N")+".png");
        if(first&&opt.Title&&!string.IsNullOrWhiteSpace(opt.Heading))
        {
            var image=TimelineWindow.DesignCard(info.Width,info.Height,new Slide(opt.Heading,opt.Description,0,opt.TitleLength,opt.Cover));
            var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
            using(var file=File.Create(cover))png.Save(file);
            page=new TitlePage(cover,0,opt.TitleLength);
        }
        try{
            await Render(new(input,output,0,info.Duration,0,0,1,.5,.5,opt.MaxWidth,new[]{18,22,28,15,32}[opt.Quality],
                false,new(),null,filtered,page,null,new(Sharpen:opt.Sharpen,Bitrate:opt.AudioBitrate)),info,progress,token);
        }finally{if(File.Exists(cover))File.Delete(cover);}
    }
}
