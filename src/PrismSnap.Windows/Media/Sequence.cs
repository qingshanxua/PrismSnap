using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PrismSnap;
internal static partial class MovieTools
{
    // The original time axis never moves. Subtract cuts once, then splice still cards
    // using the same ordered source ranges for picture and sound.
    internal sealed record Part(double Start, double End, TitlePage? Card=null)
    {
        public double Length=>Card?.Length??End-Start;
    }
    internal static List<Part> Parts(MovieEdit edit, MediaInfo info, bool picture)
    {
        var cuts = edit.Cuts?.ToList() ?? new();
        if(edit.CutTo>edit.CutFrom) cuts.Add(new(edit.CutFrom,edit.CutTo));
        var cards = picture ? (edit.MoreTitles??new()).ToList() : new();
        if(picture&&edit.Title!=null)cards.Insert(0,edit.Title);
        cuts.Sort((a,b)=>a.Start.CompareTo(b.Start));
        if(!(edit.Start>=0&&edit.End>edit.Start&&edit.End<=info.Duration+.02)||
           cuts.Any(c=>!(c.Start>=edit.Start&&c.End<=edit.End&&c.End>c.Start))||
           cuts.Zip(cuts.Skip(1)).Any(x=>x.First.End>x.Second.Start))
           throw new ArgumentException("删除段需互不重叠，并且完全落在剪辑范围内。");
        if(cards.Count>64||cards.Any(c=>!(c.At>=edit.Start&&c.At<=edit.End&&c.Length>=.1&&c.Length<=600)))
            throw new ArgumentException("标题页需在剪辑范围内，时长 0.1 至 600 秒，最多 64 张。");
        // Rounding to source frame boundaries avoids a frame of audio drift at every cut.
        double Align(double t)=>picture?Math.Round(t*info.Cadence,MidpointRounding.AwayFromZero)/info.Cadence:t;
        double Boundary(double t)=>picture&&info.VariableRate>0?
            Math.Ceiling(t*info.Cadence-.00015)/info.Cadence:Align(t);
        var points=cuts.SelectMany(c=>new[]{c.Start,c.End}).Concat(cards.Select(c=>c.At)).Append(edit.Start).Append(edit.End).Distinct().Order().ToList();
        var parts=new List<Part>();
        for(int i=0;i<points.Count;i++)
        {
            double t=points[i];
            foreach(var card in cards.Where(c=>c.At==t))parts.Add(new(0,0,card with {Length=Math.Max(1/info.Cadence,Align(card.Length))}));
            if(i==points.Count-1||cuts.Any(c=>c.Start<=t&&t<c.End))continue;
            double start=Boundary(t-edit.Start),end=Boundary(points[i+1]-edit.Start);
            if(end>start+.00001)parts.Add(new(start,end));
        }
        if(!parts.Any(p=>p.Card==null))throw new ArgumentException("请至少保留一帧原始内容。");
        return parts;
    }

    internal static (int Width,int Height) OutputSize(MovieEdit e,MediaInfo info)
    {
        var opt=e.Options??new();
        if(info.Width<=0||info.Height<=0)throw new ArgumentException("输入文件没有视频轨道。");
        int w=(opt.Exact&&e.MaxWidth>0)?e.MaxWidth:e.MaxWidth==0?info.Width:Math.Min(e.MaxWidth,info.Width);
        w=Math.Max(2,w&~1);
        int h=opt.Exact&&opt.Height>0?Math.Max(2,opt.Height&~1):Math.Max(2,(int)Math.Round(w*info.Height/(double)info.Width/2)*2);
        if(w>16384||h>16384||(long)w*h>66000000)throw new ArgumentException("目标视频尺寸过大。");
        return (w,h);
    }

    internal const int MaxZooms=512;
    internal const string ZoomLimit="本次录制或剪辑已达到 512 个放大区间。";
    static string ZoomFilter(MovieEdit e,MediaInfo info,int w,int h)
    {
        var zones=e.Zooms?.OrderBy(z=>z.Start).ToList()??new();
        if(zones.Count==0&&e.Zoom>1)zones.Add(new(e.Start,e.End,e.Zoom,e.CenterX,e.CenterY));
        if(zones.Count==0)return $",scale={w}:{h}:flags=lanczos";
        if(zones.Count>MaxZooms||zones.Any(z=>!(z.Start>=0&&z.End>z.Start&&z.End<=info.Duration+.02&&z.Factor>1&&z.Factor<=20&&
            z.X>=0&&z.X<=1&&z.Y>=0&&z.Y<=1&&z.Ease>=0&&z.Ease<=10))||zones.Zip(zones.Skip(1)).Any(p=>p.First.End>p.Second.Start))
            throw new ArgumentException("请检查缩放区间、中心点与倍率。多段缩放请勿重叠。");
        // zoompan supports 1–10x. The second pass covers manual zooms greater than 10x.
        string Pass(bool extra)
        {
            // Select one time range per frame in logarithmic depth. Avoid evaluating every
            // inactive cosine at every pixel transform on long training recordings.
            string SelectRange(List<string> values,int begin,int end)
            {
                if(end==begin+1)return values[begin];
                int mid=(begin+end)/2;
                return $"if(lt(in_time,{N(zones[mid].Start-e.Start)}),{SelectRange(values,begin,mid)},{SelectRange(values,mid,end)})";
            }
            var zs=new List<string>();var xs=new List<string>();var ys=new List<string>();
            foreach(var z in zones)
            {
                var lo=N(z.Start-e.Start);var hi=N(z.End-e.Start);
                string active=$"gte(in_time,{lo})*lt(in_time,{hi})";
                double ease=Math.Min((z.End-z.Start)/2,z.Ease);
                string ramp=ease<.001?"1":$"(0.5-0.5*cos(PI*clip(min(in_time-({lo}),({hi})-in_time)/{N(ease)},0,1)))";
                string factor=$"(1+{N(z.Factor-1)}*{ramp})";
                zs.Add(active+"*("+(extra?$"max(1,{factor}/10)":$"min(10,{factor})")+"-1)");
                string Rel(double x)=>extra?$"clip(({N(x)}-clip({N(x)}-0.05,0,0.9))*10,0,1)":N(x);
                // When z=1 the only legal offset is 0, regardless of the selected center.
                xs.Add(Rel(z.X));ys.Add(Rel(z.Y));
            }
            string xa=SelectRange(xs,0,zones.Count);string ya=SelectRange(ys,0,zones.Count);
            return $",zoompan=z='1+{SelectRange(zs,0,zones.Count)}':x='clip(iw*{xa}-iw/zoom/2,0,iw-iw/zoom)':y='clip(ih*{ya}-ih/zoom/2,0,ih-ih/zoom)':d=1:s={w}x{h}:fps={N(info.Cadence)}";
        }
        return Pass(false)+(zones.Any(z=>z.Factor>10)?Pass(true):"");
    }

    internal static List<string> BuildTimeline(MovieEdit e, MediaInfo info,string ext,out string graphText)
    {
        bool video=ext is not (".m4a" or ".mp3");
        bool audio=ext!=".gif"&&info.Sound&&(!video||!e.Mute);
        if(!video&&!audio)throw new ArgumentException("源文件没有可提取的音轨。");
        var seq=Parts(e,info,video);
        var opt=e.Options??new();
        var graph=new List<string>();
        bool variable=video&&info.VariableRate>0;
        double start=e.Start;
        if(variable&&info.PacketClock is {} clock&&clock.Contains(e.Start))start=Math.Min(e.Start,clock.Stamp[clock.Floor(e.Start)]);
        double lead=e.Start-start;
        var args=new List<string>{"-hide_banner","-loglevel","error","-nostats","-progress","pipe:1","-ss",N(start),"-t",N(e.End-start),"-i",e.Input};
        int count=seq.Count(p=>p.Card==null);
        string FPS=N(info.Cadence);
        int w=0,h=0;
        string StartTrack(string input,bool sound)
        {
            string p=sound?"a":"v",split=sound?"asplit":"split";
            var labels=string.Concat(Enumerable.Range(0,count).Select(i=>$"[{p}src{i}]"));
            graph.Add(input+(count==1?"":$",{split}={count}")+labels);
            return p;
        }
        if(video)
        {
            (w,h)=OutputSize(e,info);
            string input=$"[0:v:0]setpts=PTS-STARTPTS,fps={FPS}";
            if(variable)
            {
                // Preserve the frame visible at the in point. Keep its unrounded timestamp
                // until resampling, then extend the tail only as far as the requested cut.
                int length=checked((int)Math.Max(1,Math.Ceiling((e.End-e.Start)*info.Cadence-.00015)));
                input=$"[0:v:0]setpts=PTS-STARTPTS-{N(lead)}/TB,tpad=stop_mode=clone:stop=2,"+
                    $"fps={FPS}:start_time=0:round=up:eof_action=pass,tpad=stop_mode=clone:stop={length},trim=end_frame={length}";
            }
            if(info.Reduced)input+=$",scale={info.Width}:{info.Height}:flags=lanczos,setsar=1";
            for(int i=0;i<e.Layers.Count;i++)
            {
                var layer=e.Layers[i];args.AddRange(new[]{"-i",layer.File});
                if(layer.Masks is {} masks){
                    int region=0;
                    foreach(var mark in masks){
                        if(mark.Width<=0||mark.Height<=0)continue;
                        int x=Math.Clamp(mark.X,0,info.Width)&~1,y=Math.Clamp(mark.Y,0,info.Height)&~1;
                        int rw=Math.Min(info.Width-x,mark.Width)&~1,rh=Math.Min(info.Height-y,mark.Height)&~1;
                        if(rw<2||rh<2)continue;
                        string key=$"mask{i}_{region++}";
                        int size=Math.Clamp(mark.Amount,2,128);
                        string effect=mark.Mosaic?
                            $"scale={Math.Max(1,rw/size)}:{Math.Max(1,rh/size)}:flags=area,scale={rw}:{rh}:flags=neighbor":
                            $"gblur=sigma={N(size*.53)}:steps=3";
                        graph.Add($"{input},split[{key}a][{key}b]");
                        graph.Add($"[{key}b]crop={rw}:{rh}:{x}:{y},{effect},setsar=1[{key}filtered]");
                        input=$"[{key}a][{key}filtered]overlay={x}:{y}:enable='gte(t,{N(layer.From-e.Start)})*lt(t,{N(layer.To-e.Start)})'";
                    }
                }
                graph.Add($"{input}[base{i}]");
                graph.Add($"[{i+1}:v]scale={info.Width}:{info.Height},format=rgba[ink{i}]");
                input=$"[base{i}][ink{i}]overlay=enable='gte(t,{N(layer.From-e.Start)})*lt(t,{N(layer.To-e.Start)})':eof_action=repeat";
            }
            input+=ZoomFilter(e,info,w,h)+",setsar=1,format=yuv420p";
            if(opt.Sharpen)input+=",unsharp=5:5:0.8:5:5:0";
            StartTrack(input,false);
        }
        if(audio)StartTrack($"[0:a:0]asetpts=PTS-STARTPTS,atrim=start={N(lead)},asetpts=PTS-STARTPTS,aresample=48000,aformat=channel_layouts=stereo,volume={N(Math.Clamp(opt.Volume,0,4))},apad=whole_dur={N(e.End-e.Start)}",true);
        int source=0,png=e.Layers.Count+1;
        var links=new List<string>();
        for(int i=0;i<seq.Count;i++)
        {
            var p=seq[i];
            if(p.Card is {} c)
            {
                args.AddRange(new[]{"-loop","1","-framerate",FPS,"-t",N(c.Length),"-i",c.File});
                graph.Add($"[{png++}:v]scale={w}:{h},setsar=1,format=yuv420p,setpts=PTS-STARTPTS[vs{i}]");
                if(audio)graph.Add($"anullsrc=r=48000:cl=stereo:d={N(c.Length)}[as{i}]");
            }
            else
            {
                if(video)graph.Add($"[vsrc{source}]trim=start={N(p.Start)}:end={N(p.End)},setpts=PTS-STARTPTS[vs{i}]");
                if(audio)graph.Add($"[asrc{source}]atrim=start={N(p.Start)}:end={N(p.End)},asetpts=PTS-STARTPTS[as{i}]");
                source++;
            }
            if(video)links.Add($"[vs{i}]");
            if(audio)links.Add($"[as{i}]");
        }
        graph.Add(string.Concat(links)+$"concat=n={seq.Count}:v={(video?1:0)}:a={(audio?1:0)}"+(video?"[film]":"")+(audio?"[a]":""));
        if(ext==".gif")
        {
            int colors=Math.Clamp(opt.GifColors,8,256);
            string dither=opt.Dither switch{0=>"none",2=>"sierra2_4a",3=>"floyd_steinberg",_=>"bayer:bayer_scale=3"};
            graph.Add($"[film]fps={Math.Clamp(opt.GifFps,1,50)},split[g1][g2]");
            graph.Add($"[g1]palettegen=stats_mode=full:reserve_transparent=0:max_colors={colors}[palette]");
            graph.Add($"[g2][palette]paletteuse=dither={dither}[v]");
        }
        else if(video)graph.Add($"[film]fps={FPS},format=yuv420p[v]");
        graphText=string.Join(";",graph);
        return args;
    }
}
