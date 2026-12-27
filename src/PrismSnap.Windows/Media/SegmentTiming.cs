using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace PrismSnap;

// Written only for a stopped segment before muxing. No paths or device names.
// If the muxer is interrupted, recovery reuses the same trims, gains and end time.
internal sealed record SegmentTiming(int Version,double Maximum,double Speaker,double Microphone,double Click,int LoopGain,int MicGain,int AudioBitrate,bool Boost)
{
    internal static SegmentTiming Capture(string stem,IReadOnlyDictionary<string,double> offsets,double duration,RecordingPrefs prefs)
    {
        double Get(string name)=>offsets.TryGetValue(stem+name+".wav",out var t)?t:0;
        return new(1,duration,Get("-speaker"),Get("-mic"),Get("-click"),prefs.LoopGain,prefs.MicGain,prefs.AudioBitrate,prefs.Boost);
    }
    internal Dictionary<string,double> Adjustments(string stem)=>new(){
        [stem+"-speaker.wav"]=Speaker,[stem+"-mic.wav"]=Microphone,[stem+"-click.wav"]=Click};
    internal RecordingPrefs Settings()=>new(){LoopGain=LoopGain,MicGain=MicGain,AudioBitrate=AudioBitrate,Boost=Boost};
    bool Valid()=>Version==1&&Maximum is >0 and <=604800&&Speaker is >=-1 and <=60&&
        Microphone is >=-1 and <=60&&Click is >=-1 and <=60&&LoopGain is >=0 and <=400&&MicGain is >=0 and <=400&&AudioBitrate is >=64 and <=320;
    internal void Write(string stem)
    {
        if(!Valid())return;
        try{
            using var output=new FileStream(stem+".sync.json",FileMode.CreateNew,FileAccess.Write,FileShare.None);
            JsonSerializer.Serialize(output,this);
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
    }
    internal static SegmentTiming? Read(string stem)
    {
        try{
            var file=new FileInfo(stem+".sync.json");
            if(!file.Exists||file.Length>4096||file.Attributes.HasFlag(FileAttributes.ReparsePoint))return null;
            using var stream=file.OpenRead();
            var result=JsonSerializer.Deserialize<SegmentTiming>(stream);
            return result?.Valid()==true?result:null;
        }catch(Exception e)when(e is JsonException or IOException or UnauthorizedAccessException){return null;}
    }
}
