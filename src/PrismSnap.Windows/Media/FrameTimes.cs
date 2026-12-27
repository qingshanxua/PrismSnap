using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using static PrismSnap.MovieTools;

namespace PrismSnap;

// Presentation stamps are independent of decode order and audio length. Keep a bounded
// page of packet times; long recordings are not decoded or indexed end to end on open.
internal sealed class FrameTimes
{
    const int Limit=16384;
    internal readonly double[] Stamp;
    internal readonly double End;
    readonly bool firstPage,lastPage;
    internal bool Complete=>firstPage&&lastPage;
    internal bool AtStart=>firstPage;
    FrameTimes(double[] values,double end,bool first,bool last) {
        Stamp=values;End=end;firstPage=first;lastPage=last;
    }
    static bool Number(string s,out double value)=>
        double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out value)&&double.IsFinite(value);
    internal static FrameTimes? Parse(string document,double at,double fps,bool first)
    {
        var times=new SortedDictionary<double,double>();double start=0;
        using var reader=new StringReader(document);
        int seen=0;
        while(reader.ReadLine() is string line){
            double time=double.NaN,length=0;
            foreach(var field in line.Split('|')){
                if(field.StartsWith("pts_time=",StringComparison.Ordinal)){
                    ++seen;if(Number(field[9..],out var x))time=x;
                }
                if(field.StartsWith("duration_time=",StringComparison.Ordinal)&&Number(field[14..],out var dt))length=Math.Max(0,dt);
                if(field.StartsWith("start_time=",StringComparison.Ordinal)&&Number(field[11..],out var off))start=off;
            }
            if(double.IsFinite(time))times[time]=length;
        }
        if(times.Count==0)return null;
        var values=times.Keys.Where(x=>x>=start-.000001).Select(x=>Math.Max(0,x-start)).ToArray();
        if(values.Length==0||(!first&&values[0]>at+.000001))return null;
        bool last=seen<Limit;
        if(!last&&values[^1]<at-.000001)return null;
        double tail=times.Last().Value;
        return new(values,values[^1]+(tail>0?tail:1/Math.Max(1,fps)),first,last);
    }
    internal static async Task<FrameTimes?> Read(string source,double at,double fps,CancellationToken token)
    {
        double start=Math.Max(0,at-8);
        try{
            string span=(start<=0?"":N(start))+"%+#"+Limit.ToString(CultureInfo.InvariantCulture);
            var raw=await Run("ffprobe",new[]{"-v","error","-select_streams","v:0","-read_intervals",span,
                "-show_entries","packet=pts_time,duration_time:format=start_time","-of","compact=p=0:nk=0",source},token);
            return Parse(raw,at,fps,start<=0);
        }catch(Exception e)when(e is not OperationCanceledException){
            token.ThrowIfCancellationRequested();
            return null; // Some old formats do not expose presentation stamps.
        }
    }
    internal MediaInfo Measure(MediaInfo source)
    {
        var info=source;
        if(Complete&&Stamp[^1]>=source.Duration&&End>0)
            info=source with{Duration=End,Fps=Math.Clamp(Stamp.Length/End,1,240)};
        if(Stamp.Length<2)return info;
        // Rounded container timestamps can alternate by one millisecond even on a CFR track.
        double min=double.PositiveInfinity,max=0;
        for(int i=1;i<Stamp.Length;i++){
            var gap=Stamp[i]-Stamp[i-1]; min=Math.Min(min,gap);max=Math.Max(max,gap);
        }
        if(max-min<.0015&&Math.Abs(1/info.Fps-(Stamp[^1]-Stamp[0])/(Stamp.Length-1))<.0015)return info;
        if(lastPage&&End-Stamp[^1]>.000001)min=Math.Min(min,End-Stamp[^1]);
        double required=Math.Max(info.Fps,1/min);
        int rate=new[]{30,60,90,120,144,180,240}.FirstOrDefault(f=>f>=required*.9995,240);
        return info with{VariableRate=rate,PacketClock=this};
    }
    internal int Floor(double position)
    {
        int p=Array.BinarySearch(Stamp,position+.0000008);
        if(p<0)p=~p-1;
        return Math.Clamp(p,0,Stamp.Length-1);
    }
    internal bool Contains(double time,int steps=0){
        if(!firstPage&&time<Stamp[0])return false;
        if(!lastPage&&time>Stamp[^1])return false;
        int n=Floor(time)+steps;
        return (firstPage||n>=0)&&(lastPage||n<Stamp.Length-4);
    }
    internal double Step(double time,int move)
    {
        int here=Floor(time);
        if(move<0&&time>Stamp[here]+.000001)here++;
        return Stamp[Math.Clamp(here+move,0,Stamp.Length-1)];
    }
    internal double Nearest(double time,double duration)
    {
        int k=Floor(time);double left=Stamp[k],right=k+1<Stamp.Length?Stamp[k+1]:duration;
        return time-left<right-time?left:right;
    }
}

public partial class TimelineWindow
{
    FrameTimes? imagesAt;
    readonly CancellationTokenSource frameLife=new();
    bool exactStill;
    int pendingMove;
    Task? locating;
    double motionTarget;
    int pageSerial;
    private async Task<FrameTimes?> TimesAt(double target,int move=0)
    {
        if(imagesAt?.Contains(target,move)==true)return imagesAt;
        var origin=file;
        int ticket=++pageSerial;
        var page=await FrameTimes.Read(origin,target,media.Fps,frameLife.Token);
        if(file!=origin||frameLife.IsCancellationRequested)throw new OperationCanceledException();
        if(ticket==pageSerial)imagesAt=page;
        return page;
    }
    internal void StepFrame(int n)
    {
        if(file==""||loading||rendering!=null||n==0)return;
        Pause();
        if(media.Width<=0){Position.Value=Math.Clamp(Position.Value+n/media.Fps,0,media.Duration);return;}
        if(Position.Value!=motionTarget)pendingMove=0;
        motionTarget=Position.Value;
        pendingMove=Math.Clamp(pendingMove+n,-10000,10000);
        if(locating?.IsCompleted!=false)locating=FinishMove();
    }
    async Task FinishMove()
    {
        var origin=file;
        try{
            while(pendingMove!=0){
                double target=motionTarget;
                var times=await TimesAt(target,pendingMove);
                if(origin!=file||playing||loading)return;
                if(target!=motionTarget)continue; // A new drag followed by a key press supersedes the request.
                if(Position.Value!=target||pendingMove==0)return;
                double result=times?.Step(target,pendingMove)??Math.Clamp((Math.Round(target*media.Fps)+pendingMove)/media.Fps,0,Math.Max(0,media.Duration-1/media.Fps));
                exactStill=true;
                Position.Value=Math.Clamp(result,0,media.Duration);
                if(Position.Value==target){seek.Stop();seek.Start();}
                break;
            }
        }catch(OperationCanceledException){}
        catch(Exception e){Info.Text=e.GetBaseException().Message;}
        finally{pendingMove=0;}
    }
    internal static string FrameClock(double position)
    {
        var t=TimeSpan.FromSeconds(Math.Max(0,position));
        return ((int)t.TotalHours).ToString("00",CultureInfo.InvariantCulture)+t.ToString(@"\:mm\:ss\.fff",CultureInfo.InvariantCulture);
    }
    double OnBoundary(double time)=>imagesAt is {} t&&t.Contains(time)?t.Nearest(time,media.Duration):
        Math.Round(time*media.Fps,MidpointRounding.AwayFromZero)/media.Fps;
    async Task<(BitmapSource Frame,double Time,string Id)> SourceFrame(double cursor,CancellationToken token)
    {
        string origin=file;
        var page=await TimesAt(cursor);
        token.ThrowIfCancellationRequested();
        int ordinal=page?.Floor(cursor)??0;
        var time=page?.Stamp[ordinal]??Math.Min(cursor,Math.Max(0,media.Duration-1/media.Fps));
        var id=page is {AtStart:true}?ordinal.ToString(CultureInfo.InvariantCulture):FrameClock(time).Replace(':','-');
        string tmp=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".png");
        try{
            var args=new List<string>{"-v","error","-nostdin","-threads","2"};
            // For short prefixes select by decoded frame ordinal, even if an MP4 edit
            // list reports a duration shorter than its final presentation stamp.
            bool fromStart=page is {AtStart:true}&&ordinal<=180;
            if(!fromStart&&time>0)args.AddRange(new[]{"-ss",N(Math.Max(0,time-.000002))});
            args.AddRange(new[]{"-i",origin,"-map","0:v:0"});
            if(fromStart&&ordinal>0)args.AddRange(new[]{"-vf","select=eq(n\\,"+ordinal.ToString(CultureInfo.InvariantCulture)+")"});
            args.AddRange(new[]{"-frames:v","1","-fps_mode","passthrough",tmp});
            await Run("ffmpeg",args,token);
            token.ThrowIfCancellationRequested();
            if(origin!=file)throw new OperationCanceledException("原片已切换。");
            using var input=File.OpenRead(tmp);
            var bitmap=BitmapFrame.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
            bitmap.Freeze();return (bitmap,time,id);
        }finally{try{File.Delete(tmp);}catch(IOException){}}
    }
}
