using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NAudio.Wave;
using PrismSnap;

// Offline data only. Exercises the same packet sink, gain stages and encoder as a recording.
internal static class SignalProof
{
    const int Rate=48000;
    static TimeSpan At(double seconds)=>TimeSpan.FromSeconds(seconds);
    static byte[] Noise(int frames,int channel,int seed)
    {
        var data=new byte[frames*4];
        uint state=(uint)seed;
        short v=0;
        for(int i=0;i<frames;i++){
            if(i%8==0){
                state=state*1664525u+1013904223u;
                v=(short)((int)(state>>20)-2048);
            }
            BitConverter.TryWriteBytes(data.AsSpan(4*i+channel*2,2),v);
        }
        return data;
    }
    internal static async Task Run()
    {
        using var log=new StreamWriter("signals.tsv"){AutoFlush=true};
        void Test(string key,bool pass,string message){
            log.WriteLine($"signal.{key}\t{(pass?"PASS":"FAIL")}\t{message}");if(!pass)throw new InvalidDataException(message);
        }
        var pcm=new WaveFormat(Rate,16,2);
        var right=new byte[40];BitConverter.GetBytes((short)-26214).CopyTo(right,38);
        Test("right",Math.Abs(AudioPackets.Peak(pcm,right)-.8)<.0001,"仅在最后一个右声道样本出现峰值，负幅度按绝对值读取");
        var peaks=new (WaveFormat Format,byte[] Bytes,float Value)[]{
            (new WaveFormat(Rate,8,1),new byte[]{128,192},.5f),
            (new WaveFormat(Rate,16,1),new byte[]{0,128},1),
            (new WaveFormat(Rate,24,2),new byte[]{0,0,0,0,0,192},.5f),
            (new WaveFormat(Rate,32,1),BitConverter.GetBytes(536870912),.25f),
            (WaveFormat.CreateIeeeFloatWaveFormat(Rate,2),new float[]{0,-.875f}.SelectMany(v=>BitConverter.GetBytes(v)).ToArray(),.875f),
            (new WaveFormatExtensible(Rate,32,6),new float[]{0,0,0,0,0,.625f}.SelectMany(v=>BitConverter.GetBytes(v)).ToArray(),.625f),
            (WaveFormat.CreateIeeeFloatWaveFormat(Rate,2),new float[]{float.NaN,float.PositiveInfinity,0,1.1f}.SelectMany(v=>BitConverter.GetBytes(v)).ToArray(),1)
        };
        int item=0;
        foreach(var p in peaks){
            var v=AudioPackets.Peak(p.Format,p.Bytes);
            Test("peak"+(++item),Math.Abs(v-p.Value)<.00001,$"{p.Format.Encoding} · {p.Format.BitsPerSample} 位 · {p.Format.Channels} 声道，峰值 {v:0.####}");
        }
        using(var eight=new AudioPackets("quiet-u8.wav",new WaveFormat(8000,8,1))){
            eight.Complete(At(.25));
        }
        using(var wav=new WaveFileReader("quiet-u8.wav")){
            var raw=new byte[2000];Test("u8",wav.Read(raw,0,2000)==2000&&raw.All(b=>b==128),"无符号 8 位静音居中在 128，时长 0.25 秒");
        }
        using(var channels=new AudioPackets("quiet-24.wav",new WaveFormat(Rate,24,2))){
            bool guarded=false;
            try{channels.Write(new byte[7],7,At(0));}catch(InvalidDataException){guarded=true;}
            Test("alignment",guarded,"丢弃未按帧对齐的数据，避免左右通道交换");
            channels.Complete(At(.75));
        }
        using(var wav=new WaveFileReader("quiet-24.wav"))
            Test("quiet24",wav.Length==Rate*6*.75,"跨 64 KiB 缓冲区补入 36,000 个 24 位立体声帧，边界完整");
        string[] inputs={"fixture-speaker.wav","fixture-mic.wav"};
        for(int channel=0;channel<2;channel++){
            using var sink=new AudioPackets(inputs[channel],pcm);
            var samples=Noise(Rate/2,channel,157+channel);
            var at=channel==0?.5:1.5;
            sink.Write(samples,samples.Length,At(at));
            Test("active"+channel,sink.Level(At(at+.04))>.05f&&sink.Level(At(at+.04))<.063f,$"第 {channel+1} 路有效信号维持短时电平");
            Test("decay"+channel,sink.Level(At(at+.34))==0,"数据停止后自动归零");
            sink.Write(samples,samples.Length,At(2.5));
            sink.Complete(At(3));
        }
        foreach(var name in inputs){
            using var wav=new WaveFileReader(name);
            Test(name.EndsWith("mic.wav")?"mic":"system",wav.Length==Rate*4*3,"按时钟补齐开头、两段之间与结束时的静音，总时长 3 秒");
        }
        var sampleTime=CaptureEngine.StreamStart("  Duration: N/A, start: 1798284827.814431, bitrate: 35402 kb/s");
        Test("inputClock",sampleTime.HasValue&&Math.Abs(CaptureEngine.DelayFromTimestamp(sampleTime,1798284827.743)-.071431)<.000001&&
            CaptureEngine.StreamStart("Duration: N/A, start: N/A")==null&&CaptureEngine.StreamStart("Duration: N/A, start: NaN")==null&&
            CaptureEngine.DelayFromTimestamp(0,1798284827.743)==0&&CaptureEngine.DelayFromTimestamp(1798284927.75,1798284827.74)==0,
            "识别输入首帧时间，排除相对时间、无效值与系统时间大幅变化");
        var delayed=new[]{"delay-speaker.wav","delay-mic.wav"};
        var offsets=new System.Collections.Generic.Dictionary<string,double>{{delayed[0],.375},{delayed[1],-.125}};
        for(int channel=0;channel<2;channel++){
            var filename=delayed[channel];
            using var sink=new AudioPackets(filename,pcm);
            foreach(double at in new[]{.4,1.1,1.8}){
                var samples=Noise(Rate/20,channel,735+channel);
                sink.Write(samples,samples.Length,At(at+offsets[filename]+.05));
            }
            sink.Complete(At(2.5));
        }
        await CaptureEngine.Mix(null,delayed,"offsets.mkv",new RecordingPrefs{AudioBitrate=256},offsets,1.45);
        var clip=await MovieTools.Inspect("offsets.mkv");
        Test("stop",Math.Abs(clip.Duration-1.45)<.08&&clip.Sound,"限制音频片尾，第三个脉冲在停止之后，成片时长 "+MovieTools.N(clip.Duration));
        await MovieTools.Run("ffmpeg",new[]{"-v","error","-i","offsets.mkv","-f","s16le","-ar","48000","-ac","2","-y","offsets.pcm"});
        var restored=File.ReadAllBytes("offsets.pcm");
        int[] Starts(int ch){
            var result=new System.Collections.Generic.List<int>();
            for(int i=0;i<restored.Length/4;i++){
                int value=BitConverter.ToInt16(restored,i*4+ch*2);
                if(Math.Abs(value)>450&&(result.Count==0||i-result[^1]>Rate/6))result.Add(i);
            }
            return result.ToArray();
        }
        var left=Starts(0);var rightRestored=Starts(1);
        Test("offset",left.Length==2&&rightRestored.Length==2&&left.Zip(rightRestored,(l,r)=>Math.Abs(l-r)).Max()<Rate*.01&&
            Math.Abs(left[0]/(double)Rate-.4)<.04&&Math.Abs(left[1]/(double)Rate-1.1)<.04,
            "两路输入相差 500 毫秒，校正后首个信号位置相差 "+MovieTools.N(Math.Abs(left.FirstOrDefault()-rightRestored.FirstOrDefault())/48d)+" 毫秒");
        foreach(var mix in new[]{("normal",100,100,false),("adjusted",50,200,false),("mute",0,100,false),("boost",100,100,true)}){
            var output="signal-"+mix.Item1+".mkv";
            await CaptureEngine.Mix(null,inputs,output,new RecordingPrefs{LoopGain=mix.Item2,MicGain=mix.Item3,Boost=mix.Item4});
            var meta=await MovieTools.Inspect(output);
            Test(mix.Item1,meta.Sound&&Math.Abs(meta.Duration-3)<.08,$"导出 AAC，扬声器 {mix.Item2}%，麦克风 {mix.Item3}%，轻声增强 {(mix.Item4?"开":"关")}，{meta.Duration:0.000} 秒");
        }
    }
}