using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NAudio.CoreAudioApi;

namespace PrismSnap;
public partial class RecorderWindow
{
    static void CameraCheck(string tag,bool ok,string reason)
    {
        File.AppendAllText("lens.tsv",$"lens.{tag}\t{(ok?"PASS":"FAIL")}\t{reason}\n");
        if(!ok)throw new InvalidDataException(tag+" "+reason);
    }
    async Task VerifyDeviceLists()
    {
        VideoDevices=()=>Task.FromResult(new[]{"fixture-a","fixture-b"});
        Webcam.IsChecked=true;await rescan;Camera.SelectedIndex=1;
        CameraCheck("initial",CameraRow.Visibility==Visibility.Visible&&Camera.IsEnabled&&Camera.SelectedIndex==1,"两台模拟摄像头，启用后手动选择第二台");
        VideoDevices=()=>Task.FromResult(new[]{"fixture-b","fixture-a"});
        Cameras(this,new RoutedEventArgs());await rescan;
        CameraCheck("order",Camera.SelectedIndex==0&&Equals(Camera.SelectedItem,"fixture-b"),"刷新列表顺序变化时保留所选摄像头");
        var first=new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        VideoDevices=()=>first.Task;Cameras(this,new RoutedEventArgs());var pending=rescan;
        CameraCheck("wait",!Camera.IsEnabled&&!pending.IsCompleted,"刷新等待时禁用设备选择");
        Go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        CameraCheck("start",!running&&engine==null&&Info.Text.Contains("查找摄像头"),"设备未确认时保留设置页，不启动录制");
        VideoDevices=()=>Task.FromResult(new[]{"fixture-c","fixture-d"});
        Cameras(this,new RoutedEventArgs());await rescan;
        first.SetResult(new[]{"oldFixture"});await pending;
        CameraCheck("late",Equals(Camera.SelectedItem,"fixture-c")&&Camera.IsEnabled,"过期回调不覆盖新列表，移除设备时选第一项");
        VideoDevices=()=>Task.FromResult(Array.Empty<string>());
        Cameras(this,new RoutedEventArgs());await rescan;
        CameraCheck("absent",Webcam.IsChecked==false&&CameraRow.Visibility==Visibility.Collapsed&&Camera.Items.Count==0&&
            Info.Text.Contains("DirectShow"),"未检测到设备，放弃画中画并显示说明");
        var retired=new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        VideoDevices=()=>retired.Task;Webcam.IsChecked=true;pending=rescan;
        Webcam.IsChecked=false;retired.SetResult(new[]{"late"});await pending;
        CameraCheck("cancel",Camera.Items.Count==0&&CameraRow.Visibility==Visibility.Collapsed&&Webcam.IsChecked==false,
            "正在查找时取消，稍后返回的设备不会再次开启摄像头");
    }
    // List names only. Do not open a camera, bind an audio meter or record a real input.
    internal static async Task EndpointInventory()
    {
        var selection=new ComboBox();
        foreach(var flow in new[]{DataFlow.Render,DataFlow.Capture}){
            Endpoints(selection,flow,"默认");
            int total=selection.Items.Count-1;
            CameraCheck(flow+".list",total>=0&&selection.SelectedIndex==0&&((Endpoint)selection.SelectedItem).Id==null,
                $"Windows 枚举端点 {total} 个，保留默认项。没有打开任何音频流");
            selection.SelectedIndex=total;
            var id=((Endpoint)selection.SelectedItem).Id;
            Endpoints(selection,flow,"默认");
            CameraCheck(flow+".keep",((Endpoint)selection.SelectedItem).Id==id,"刷新时按端点标识保留选择，不保存设备名和标识");
            selection.ItemsSource=null;
        }
        var names=await MovieTools.Devices();
        CameraCheck("inventory",names.All(n=>!string.IsNullOrWhiteSpace(n))&&names.Distinct().Count()==names.Length,
            $"DirectShow 枚举结果为 {names.Length}，仅测试列表读取，没有请求摄像头画面");
    }

    static List<string> SyntheticInputs(CapturePlan p,string output)
    {
        // Use the production compositing filter and encoder. Replace devices before launch.
        var args=CaptureEngine.GrabArgs(p,output);
        if(args.Contains("desktop")){
            int at=args.IndexOf("-f");args.RemoveRange(at,args.IndexOf("desktop")+1-at);
            args.InsertRange(at,new[]{"-re","-f","lavfi","-i","color=blue:s=320x180:r=24:d=10"});
        }
        if(p.Camera.Length>0){
            int at=args.IndexOf("-thread_queue_size");args.RemoveRange(at,args.IndexOf("video=fixture-b")+1-at);
            args.InsertRange(at,new[]{"-re","-f","lavfi","-i","color=red:s=160x90:r=24:d=10"});
        }
        if(args.Intersect(new[]{"desktop","dshow","gdigrab","pipe:0"}).Any()||args.Any(a=>a.StartsWith("video="))||p.Mic||p.Speaker)
            throw new InvalidDataException("test input guard");
        return args;
    }

    internal static async Task VerifyCameraControls(string dir)
    {
        var w=new RecorderWindow(dir,()=>Task.FromResult<Rect?>(null),null)
            {ShowActivated=false,Opacity=0,ShowInTaskbar=false};
        try{
            w.Show();await w.VerifyDeviceLists();
            var opt=new RecordingPrefs{CameraCorner=3,CameraPct=32,Shadow=false,Shape=0,Stroke=0,Flush=true};
            var plan=new CapturePlan(0,0,320,180,24,18,false,"fixture-b",false,false,".mp4",dir,Settings:opt);
            var feed=new CaptureEngine(plan,SyntheticInputs);
            w.prefs=opt;w.engine=feed;w.running=true;w.busy=false;
            await feed.Start();w.SetLive();w.pulse.Stop();
            async Task Switch(string label,int corner,int percent,int count)
            {
                await Task.Delay(800);
                var commands=w.CameraChoices(feed);
                var action=commands.Items.OfType<MenuItem>().Single(it=>Equals(it.Header,label));
                if(!action.IsEnabled)throw new Exception("Disabled "+label);
                action.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var watch=Stopwatch.StartNew();
                while(w.busy&&watch.Elapsed.TotalSeconds<30)await Task.Delay(30);
                w.pulse.Stop();
                CameraCheck("step"+count,!w.busy&&!w.paused&&w.running&&feed.Corner==corner&&feed.CameraSize==percent&&
                    feed.Segments==count&&w.timer.IsRunning&&w.CameraSwitch.IsEnabled,
                    label+" 完成后恢复录制，已保存 "+count+" 段，当前角落代码 "+corner+"、占比 "+percent+"%");
            }
            await Switch("最小画中画",3,8,1);
            await Switch("恢复原尺寸",3,32,2);
            await Switch("摄像头全屏",4,32,3);
            await Switch("暂时关闭摄像头",-1,32,4);
            await Switch("左上角",0,32,5);
            await Task.Delay(800);w.timer.Stop();w.pulse.Stop();
            await feed.EndSegment();
            w.engine=null;w.running=false;
            string result=await feed.Finish(Path.Combine(dir,"pip-motion.mp4"));
            var meta=await MovieTools.Inspect(result);
            CameraCheck("film",!meta.Sound&&meta.Width==320&&meta.Height==180&&meta.Duration>2,
                $"六段合成的画中画视频，320 × 180，时长 {meta.Duration:0.###} 秒，无真实摄录设备");
        }
        finally{
            w.pulse.Stop();w.timer.Stop();
            if(w.engine!=null&&w.running&&!w.busy&&!w.paused)await w.engine.EndSegment();
            w.running=false;w.Close();
        }
    }
}
