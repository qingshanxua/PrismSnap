using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace PrismSnap;

internal sealed partial class CaptureEngine
{
    // Each pause/resume starts a new FFmpeg process. Measure its own first input
    // timestamp, not the time the OS accepted the process creation request.
    long signalStart;
    double signalEpoch;
    readonly bool deviceInput;
    internal double LastVideoDelay {get;private set;}
    double? firstInput;
    internal static double? StreamStart(string line)
    {
        int key=line.IndexOf("start: ",StringComparison.Ordinal);
        if(key<0||!line.Contains("Duration:",StringComparison.Ordinal))return null;
        var value=line.AsSpan(key+7);
        int n=value.IndexOf(',');
        if(n>=0)value=value[..n];
        return double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var epoch)&&double.IsFinite(epoch)?epoch:null;
    }
    static double WallSeconds()=>(DateTime.UtcNow.Ticks-DateTime.UnixEpoch.Ticks)/(double)TimeSpan.TicksPerSecond;
    internal static double DelayFromTimestamp(double? start,double signal)
    {
        if(!start.HasValue)return 0;
        var offset=start.Value-signal;
        // Files and some device drivers advertise relative or boot-time stamps.
        // They cannot be interpreted as UTC. Ignore those, and clock jumps.
        return offset>=-.25&&offset<=30?offset:0;
    }
    async Task<string> ReadCaptureLog(StreamReader stream)
    {
        var buffer=new StringBuilder();
        bool first=false;
        while(await stream.ReadLineAsync().ConfigureAwait(false) is string line)
        {
            if(line.StartsWith("Input #",StringComparison.Ordinal))first=line.StartsWith("Input #0,",StringComparison.Ordinal);
            if(first&&!firstInput.HasValue)firstInput=StreamStart(line);
            if(buffer.Length>12000)buffer.Remove(0,6000);
            buffer.AppendLine(line.Length<=4000?line:line[^4000..]);
        }
        return buffer.ToString();
    }
    void StartClock()
    {
        signalStart=Stopwatch.GetTimestamp();signalEpoch=WallSeconds();
        clock.Restart();
    }
}
