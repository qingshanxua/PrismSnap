using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PrismSnap;

// One read-only request per connection. No shell commands, options, or object
// deserialization. Only the same Windows account in this desktop session uses it.
internal sealed class FileRelay : IDisposable
{
    const int MaxBytes=524288,MaxFiles=512;
    static readonly HashSet<string> ImagesExt=new(Images.OpenFilter.Split('|')[1].Split(';').Select(x=>x.TrimStart('*')),StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> MediaExt=new(".mp4 .wmv .avi .mkv .mov .webm .mp3 .m4a .wav .flac .psvideo".Split(' '),StringComparer.OrdinalIgnoreCase);
    internal static bool Media(string file)=>MediaExt.Contains(Path.GetExtension(file));
    static string DefaultName()
    {
        using var id=WindowsIdentity.GetCurrent();
        using var current=Process.GetCurrentProcess();
        return $"PrismSnap2Release{ProfileStore.Current.Instance}.{current.SessionId}.{id.User!.Value}";
    }
    internal static string[] Paths(IEnumerable<string> input)
    {
        var result=new List<string>();
        foreach(string file in input){
            if(string.IsNullOrWhiteSpace(file)||file.Length>32767||file.StartsWith("--",StringComparison.Ordinal))continue;
            try{
                string path=Path.GetFullPath(file);
                if(!ImagesExt.Contains(Path.GetExtension(path))&&!Media(path))continue;
                if(!File.Exists(path))continue;
                if(result.Count>=MaxFiles)throw new InvalidDataException("单次打开的文件太多。");
                result.Add(path);
            }catch(Exception e)when(e is ArgumentException or PathTooLongException or NotSupportedException){}
        }
        return result.ToArray();
    }
    readonly CancellationTokenSource stop=new();
    readonly Task server;
    internal FileRelay(Action<string[]> open,string? name=null)=>server=Serve(name??DefaultName(),open,stop.Token);

    static async Task Serve(string name,Action<string[]> open,CancellationToken stop)
    {
        while(!stop.IsCancellationRequested){
            try{
                await using var pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using var wait=CancellationTokenSource.CreateLinkedTokenSource(stop);
                wait.CancelAfter(4000);
                var header=new byte[4];
                await pipe.ReadExactlyAsync(header,wait.Token).ConfigureAwait(false);
                int count=BinaryPrimitives.ReadInt32LittleEndian(header);
                if(count<=0||count>MaxBytes)continue;
                var bytes=new byte[count];
                await pipe.ReadExactlyAsync(bytes,wait.Token).ConfigureAwait(false);
                var paths=JsonSerializer.Deserialize<string[]>(bytes);
                if(paths==null||paths.Length is 0 or >MaxFiles||paths.Any(p=>string.IsNullOrEmpty(p)||!Path.IsPathFullyQualified(p)))continue;
                var checkedFiles=Paths(paths);
                if(checkedFiles.Length!=paths.Length||stop.IsCancellationRequested)continue;
                open(checkedFiles);
                await pipe.WriteAsync(new byte[]{1},wait.Token).ConfigureAwait(false);
            }catch(OperationCanceledException){}
            catch(Exception ex)when(ex is IOException or ArgumentException or JsonException or UnauthorizedAccessException or InvalidOperationException){
                if(!stop.IsCancellationRequested)await Task.Delay(80).ConfigureAwait(false);
            }
        }
    }

    internal static async Task<bool> Forward(string[] files,string? name=null,int timeout=4500)
    {
        try{
            if(files.Length is 0 or >MaxFiles)return false;
            var bytes=JsonSerializer.SerializeToUtf8Bytes(files);
            if(bytes.Length>MaxBytes)return false;
            using var wait=new CancellationTokenSource(timeout);
            await using var pipe=new NamedPipeClientStream(".",name??DefaultName(),PipeDirection.InOut,
                PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(timeout,wait.Token).ConfigureAwait(false);
            var header=new byte[4];BinaryPrimitives.WriteInt32LittleEndian(header,bytes.Length);
            await pipe.WriteAsync(header,wait.Token).ConfigureAwait(false);
            await pipe.WriteAsync(bytes,wait.Token).ConfigureAwait(false);
            await pipe.ReadExactlyAsync(header.AsMemory(0,1),wait.Token).ConfigureAwait(false);
            return header[0]==1;
        }catch(Exception e)when(e is TimeoutException or OperationCanceledException or IOException or UnauthorizedAccessException or ArgumentException){
            return false;
        }
    }
    public void Dispose()
    {
        stop.Cancel();
        _=server.ContinueWith(_=>stop.Dispose(),TaskScheduler.Default);
    }
}

internal sealed partial class App
{
    internal void OpenRequested(string[] files)
    {
        if(quitting)return;
        var pics=files.Where(f=>!FileRelay.Media(f)).ToArray();
        if(pics.Length!=0)Editor().OpenPaths(pics);
        foreach(var path in files.Where(FileRelay.Media)){
            var movie=new TimelineWindow(P.OutputFolder,path);
            if(Testing){movie.Opacity=0;movie.ShowInTaskbar=false;movie.ShowActivated=false;}
            movie.Show();
        }
    }
}
