using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using static PrismSnap.MovieTools;

namespace PrismSnap;

internal static class Recovery
{
    static bool Regular(string path) => File.Exists(path) && !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
    static IEnumerable<string> Pieces(string dir) =>
        Directory.EnumerateFiles(dir)
            .Where(f => Regex.IsMatch(Path.GetFileName(f), @"^[0-9]{5,9}(\.mkv|-mix\.mkv|-speaker\.wav|-mic\.wav|-click\.wav)$") && Regular(f))
            .Select(f => Path.GetFileName(f).Split('-', '.')[0]).Distinct().OrderBy(n => n);

    internal static string[] Sessions(string folder)
    {
        if (!Directory.Exists(folder)) return Array.Empty<string>();
        return Directory.EnumerateDirectories(folder, ".prismsnap-*")
            .Where(dir => Regex.IsMatch(Path.GetFileName(dir), @"^\.prismsnap-\d{8}-\d{6}-[a-f0-9]{6}$") &&
                !File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint) && Pieces(dir).Any())
            .OrderByDescending(Path.GetFileName).ToArray();
    }

    internal static async Task<(List<string> Files, int Skipped,int Incomplete)> Save(string dir)
    {
        string prefix = "恢复_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_";
        var output = Directory.GetParent(dir)!.FullName;
        var files = new List<string>();
        int skipped = 0,incomplete=0;
        foreach (string id in Pieces(dir))
        {
            var stem = Path.Combine(dir, id);
            var raw = stem + ".mkv";
            var cached = stem + "-mix.mkv";
            string[] tracks = new[] { stem + "-speaker.wav", stem + "-mic.wav",stem+"-click.wav" }.Where(Regular).ToArray();
            async Task<string?> Salvage(string input,double maximum=0)
            {
                string? target = null;
                try
                {
                    var info = await Inspect(input);
                    var name = Path.Combine(output, prefix + id + (info.Width > 0 ? ".mp4" : ".mp3"));
                    target = TemporaryOutput(name);
                    var args = new List<string> { "-loglevel", "error", "-fflags", "+discardcorrupt+genpts", "-i", input };
                    if (info.Width>0 && info.AudioCodec=="flac")
                        args.AddRange(new[]{"-c:v","copy","-c:a","aac","-b:a",N(SegmentTiming.Read(stem)?.AudioBitrate??192)+"k","-movflags","+faststart"});
                    else if (info.Width > 0) args.AddRange(new[] { "-c", "copy", "-movflags", "+faststart" });
                    else args.AddRange(new[] { "-vn", "-c:a", "libmp3lame", "-b:a", "192k" });
                    if(maximum>0)args.AddRange(new[]{"-t",N(maximum)});
                    args.AddRange(new[] { "-n", target });
                    await Run("ffmpeg", args);
                    var result = await Inspect(target);
                    if (result.Duration <= 0 || (result.Width == 0 && !result.Sound)) return null;
                    File.Move(target, name);
                    return name;
                }
                catch (Exception e)when(e is IOException or InvalidDataException or System.Text.Json.JsonException) { return null; }
                finally { if (target != null && File.Exists(target)) File.Delete(target); }
            }
            var timing=SegmentTiming.Read(stem);
            string? recovered=Regular(cached)?await Salvage(cached):null;
            if(recovered==null)
            {
                // A single bad source must not silence a good microphone or discard
                // intact audio when a video file was truncated before its first packet.
                bool hasSource=Regular(raw);
                bool videoOk=false;
                async Task<bool> Usable(string path,bool video)
                {
                    try{
                        var meta=await Inspect(path);
                        return video?meta.Width>0:meta.Sound;
                    }catch(Exception e)when(e is IOException or InvalidDataException or System.Text.Json.JsonException){return false;}
                }
                if(hasSource)videoOk=await Usable(raw,true);
                var valid=new List<string>();
                foreach(var track in tracks)
                    if(await Usable(track,false))valid.Add(track);
                async Task<string?> Rebuild(bool useVideo,string[] sound)
                {
                    string temp=Path.Combine(dir,Guid.NewGuid().ToString("N")+".mkv");
                    try{
                        await CaptureEngine.Mix(useVideo?raw:null,sound,temp,timing?.Settings(),timing?.Adjustments(stem),timing?.Maximum??0);
                        return await Salvage(temp);
                    }
                    catch(Exception e)when(e is IOException or InvalidDataException or System.Text.Json.JsonException){return null;}
                    finally{if(File.Exists(temp))File.Delete(temp);}
                }
                int kept=0;bool picture=false;
                foreach(bool withPicture in videoOk?new[]{true,false}:new[]{false}){
                    if(recovered!=null)break;
                    // Preferred order is all usable tracks, then the largest subset.
                    // There are at most three tracks, with the click track last.
                    foreach(int mask in Enumerable.Range(1,(1<<valid.Count)-1).OrderByDescending(m=>System.Numerics.BitOperations.PopCount((uint)m))){
                        var candidate=valid.Where((_,i)=>(mask&(1<<i))!=0).ToArray();
                        recovered=await Rebuild(withPicture,candidate);
                        if(recovered!=null){kept=candidate.Length;picture=withPicture;break;}
                    }
                    if(recovered==null&&withPicture){
                        recovered=await Salvage(raw,timing?.Maximum??0);
                        picture=recovered!=null;
                    }
                }
                if(recovered!=null&&((hasSource&&!picture)||kept!=tracks.Length))incomplete++;
            }
            if(recovered!=null)files.Add(recovered);else skipped++;
        }
        if (files.Count == 0) throw new IOException("未能恢复有效片段，已保留原文件。");
        return (files, skipped,incomplete);
    }
}
