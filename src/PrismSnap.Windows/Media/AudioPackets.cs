using System;
using System.IO;
using System.Threading;
using NAudio.Wave;

namespace PrismSnap;

// Shared by microphone and loopback capture. WASAPI may omit packets while silent.
// The time of delivery marks the end of the chunk. Never pad inside an audio frame.
internal sealed class AudioPackets : IDisposable
{
    readonly WaveFileWriter output;
    readonly int block,rate;
    readonly WaveFormat format;
    readonly byte[] quiet;
    long bytes,flushed;
    long lastTicks=-1;
    volatile float peak;
    internal AudioPackets(string path,WaveFormat input)
    {
        format=input;
        rate=format.AverageBytesPerSecond;block=format.BlockAlign;
        if(rate<1||block<1||block>65536||rate%block!=0)throw new InvalidDataException("音频数据的帧格式有误。");
        quiet=new byte[65536-65536%block];
        if(input.BitsPerSample==8)Array.Fill(quiet,(byte)128);
        output=new WaveFileWriter(path,format);
    }
    internal static float Peak(WaveFormat format,ReadOnlySpan<byte> buffer)
    {
        var encoding=format is WaveFormatExtensible ext?ext.ToStandardWaveFormat().Encoding:format.Encoding;
        bool floating=encoding==WaveFormatEncoding.IeeeFloat;
        if(!floating&&encoding!=WaveFormatEncoding.Pcm)return 0;
        int sample=format.BitsPerSample/8;
        if(sample<1||sample>8)return 0;
        double amplitude=0;
        // All channels and all samples, including a single trailing sample on the right.
        for(int i=0;i<=buffer.Length-sample;i+=sample){
            var s=buffer.Slice(i,sample);
            double level=floating?sample switch{
                4=>BitConverter.ToSingle(s),8=>BitConverter.ToDouble(s),_=>0
            }:sample switch{
                1=>(s[0]-128)/128d,
                2=>BitConverter.ToInt16(s)/32768d,
                3=>((s[2]<<24)|(s[1]<<16)|(s[0]<<8))/2147483648d,
                4=>BitConverter.ToInt32(s)/2147483648d,
                _=>0
            };
            if(!double.IsFinite(level))continue;
            amplitude=Math.Max(amplitude,Math.Abs(level));
            if(amplitude>=1)return 1;
        }
        return (float)amplitude;
    }
    internal float Level(TimeSpan now)
    {
        var then=Interlocked.Read(ref lastTicks);
        return then<0||now.Ticks-then>TimeSpan.TicksPerMillisecond*230?0:peak;
    }
    long Elapsed(TimeSpan elapsed)=>(long)Math.Round(elapsed.TotalSeconds*rate/block)*block;
    void Pad(long amount)
    {
        while(amount>0){
            int length=(int)Math.Min(quiet.Length,amount);
            output.Write(quiet,0,length);bytes+=length;amount-=length;
        }
    }
    internal void Write(byte[] buffer,int count,TimeSpan time)
    {
        if(count==0)return;
        if(count<0||count>buffer.Length||count%block!=0)throw new InvalidDataException("音频数据的帧格式有误。");
        long missing=Elapsed(time)-bytes-count;
        if(missing>rate/8)Pad(missing);
        output.Write(buffer,0,count);bytes+=count;
        if(bytes-flushed>=rate*3L){output.Flush();flushed=bytes;}
        peak=Peak(format,buffer.AsSpan(0,count));
        Interlocked.Exchange(ref lastTicks,time.Ticks);
    }
    internal void Complete(TimeSpan elapsed)=>Pad(Elapsed(elapsed)-bytes);
    public void Dispose()=>output.Dispose();
}