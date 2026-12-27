using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using D=System.Drawing;
namespace PrismSnap;

public partial class RecorderWindow
{
    internal static async Task VerifyControlRecording(Window host)
    {
        void Check(string key,bool ok,string note){
            File.AppendAllText("panel.tsv",$"panel.{key}\t{(ok?"PASS":"FAIL")}\t{note}\n");
            if(!ok)throw new InvalidOperationException(key+" "+note);
        }
        string dir=Directory.CreateDirectory("live-window").FullName;
        var before=Studio.Preferences;var oldPick=Studio.SelectArea;
        var holder=new WindowInteropHelper(host).Handle;
        var rect=Desktop.WindowBounds(holder);
        int px=70,py=56;
        var dimensions=new HwndSourceParameters("PrismSnap synthetic control",316,178)
            {ParentWindow=holder,PositionX=px,PositionY=py,WindowStyle=0x50000000};
        using var child=new HwndSource(dimensions);
        var swatch=new Border{Background=new SolidColorBrush(Color.FromRgb(25,103,183)),
            Child=new TextBlock{Text="PRISM  /  02",Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,
                VerticalAlignment=VerticalAlignment.Center,FontSize=14,FontWeight=FontWeights.Bold}};
        child.RootVisual=swatch;
        await Task.Delay(350);
        var extent=Desktop.WindowBounds(child.Handle);
        var center=new D.Point(extent.X+extent.Width/2,extent.Y+extent.Height/2);
        bool Visible(){
            foreach(int dy in new[]{6,84,171})foreach(int dx in new[]{6,148,307})
                if(Desktop.WindowFromPoint(new D.Point(extent.X+dx,extent.Y+dy))!=child.Handle)return false;
            return true;
        }
        Check("host",extent.Width==316&&extent.Height==178&&rect.Contains(extent)&&Visible(),"测试卡内创建独立的 316 × 178 子窗口并检查其四角及中心");
        Check("hit",Desktop.Hit(Desktop.WindowStack(),center,true)==rect&&Desktop.Hit(Desktop.WindowStack(),center,false)==extent,"同一屏幕坐标区分顶层窗口和内部控件");
        Studio.Preferences=new RecordingPrefs{
            Cursor=false,ClickHalo=false,Fps=1,Format=0,Quality=1,Folder=dir,ReviewStart=false,ReviewEnd=false,
            Boundary=true,BoundaryColor="#20A478",Blink=true,Thin=true,Compact=true,PanelColor="#E4F6F4",Meter=false,
            Pause="Ctrl+Alt+Shift+F21",Stop="Ctrl+Alt+Shift+F22",ToggleZoom="Ctrl+Alt+Shift+F23",Beep=true
        };
        var w=new RecorderWindow(dir,()=>Task.FromResult<Rect?>(null),null)
            {ShowInTaskbar=false,ShowActivated=false,Opacity=0,Left=0,Top=0,WindowStartupLocation=WindowStartupLocation.Manual};
        int previews=0;
        w.previewRead=(crop,mouse)=>{
            if(!extent.Contains(crop)||mouse||!Visible())throw new InvalidDataException("Invalid focus sample");
            var photo=Desktop.Read(crop,false);
            System.Threading.Interlocked.Increment(ref previews);return photo;
        };
        bool reserved=false;int cues=0;
        var selected=new Rect(extent.X,extent.Y,extent.Width,extent.Height);
        async Task Wait(Func<bool> condition,int seconds=15)
        {
            var watch=Stopwatch.StartNew();
            while(!condition()){
                if(watch.Elapsed.TotalSeconds>seconds)throw new Exception("Recorder wait timed out "+w.Info.Text+" / "+w.Elapsed.Text);
                await Task.Delay(40);
            }
        }
        bool Key(int id){bool ok=false;w.HotKey(w.handle,0x312,id,IntPtr.Zero,ref ok);return ok;}
        void Record(){
            if(!Visible()||w.Screen.SelectedIndex!=w.custom||w.screens[w.custom]!=selected||
                w.Mic.IsChecked==true||w.Speaker.IsChecked==true||w.Webcam.IsChecked==true||w.prefs.TrackRegion)
                throw new Exception("Fixture precondition failed");
            w.Go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        try{
            w.Show();w.PauseCue=()=>cues++;
            bool window=false;
            Studio.SelectArea=(key,width,height)=>{
                window=key=="window";
                using var image=new D.Bitmap(rect.Width,rect.Height);
                using var overlay=new CaptureOverlay(key,image,rect,D.Size.Empty);
                typeof(CaptureOverlay).GetMethod("OnMouseDown",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(overlay,
                    new object[]{new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,center.X-rect.Left,center.Y-rect.Top,0)});
                var hit=overlay.Result?.Area??D.Rectangle.Empty;
                return Task.FromResult<Rect?>(new Rect(hit.X,hit.Y,hit.Width,hit.Height));
            };
            await w.PickArea("window");
            Check("pick",window&&w.custom>=0&&w.Screen.SelectedIndex==w.custom&&w.screens[w.custom]==selected,"窗口选择器处理自建控件的点击后，范围正确传入录屏工作室");
            var pause=ParseShortcut(w.prefs.Pause);
            reserved=RegisterHotKey(holder,1761,pause.Modifiers,pause.Key);
            Check("reserve",reserved,"自建窗口暂占 Ctrl+Alt+Shift+F21，未占用默认录屏热键");
            w.Delay.Text="30";Record();await Task.Delay(100);
            Check("conflict",w.running&&w.waiting&&w.engine==null&&w.Title.Contains("F21")&&
                w.recordingKeys.SetEquals(new[]{802,803})&&!Key(801)&&w.Stop.IsEnabled,
                "冲突键不接受触发，另外两键仍可用，倒计时尚未采集图像");
            Check("dispatch",Key(802),"倒计时时走录制窗口的 WM_HOTKEY 停止分支");
            await Wait(()=>!w.running);
            Check("cancel",w.engine==null&&w.recordingKeys.Count==0&&!Directory.EnumerateFiles(dir).Any(),"启动前取消，不产生文件并释放热键");
            UnregisterHotKey(holder,1761);reserved=false;
            w.Delay.Text="0";Record();await Wait(()=>!w.running||(!w.busy&&w.engine!=null));
            Check("ready",w.running&&w.recordingKeys.SetEquals(new[]{801,802,803})&&w.liveBounds==selected&&
                w.prefs.LastW==316&&w.prefs.LastH==178,"解除占用后重新开始，三键全部注册，实际采集范围与最后区域相符");
            Check("bar",w.Bar.Visibility==Visibility.Visible&&w.Setup.Visibility==Visibility.Collapsed&&
                w.Width==394&&w.Pause.Width==50&&w.Meter.Visibility==Visibility.Collapsed&&
                ((SolidColorBrush)w.Background).Color==Color.FromRgb(228,246,244),"录制时控制条紧凑宽度、配色和电平显示设置生效");
            var frame=Desktop.WindowBounds(new WindowInteropHelper(w.boundary!).Handle);
            Check("border",frame==D.Rectangle.Inflate(extent,1,1)&&w.boundary!.Content is Border border&&border.BorderThickness.Left==1
                &&((SolidColorBrush)border.BorderBrush).Color==Color.FromRgb(32,164,120),"实际录制边框在控件外扩 1 像素，核对窗口坐标和颜色");
            bool dim=false,bright=false;
            for(int i=0;i<33;i++){
                if(!Visible())throw new Exception("Synthetic window obscured");
                dim|=w.boundary!.Opacity<.5;bright|=w.boundary.Opacity>.8;
                if(i==5)Check("zoom",Key(803)&&w.engine!.IsZoomed,"热键分支开启实际录制的局部放大");
                if(i==17)Check("focus",w.Warning.Visibility==Visibility.Visible?previews==0:
                    previews>=1&&w.ZoomFrame.Source is BitmapSource {PixelWidth:158,PixelHeight:89}&&w.FocusCard.Visibility==Visibility.Visible,
                    previews>0?$"仅从子窗口内读取 {previews} 次 2 倍取景，158 × 89":"控制条排除不可用，预览保持关闭");
                if(i==18)Check("unzoom",Key(803)&&!w.engine!.IsZoomed&&w.ZoomFrame.Source==null&&w.FocusCard.Visibility==Visibility.Collapsed,"热键分支结束放大，清空取景并保留录制时间段");
                await Task.Delay(45);
            }
            Check("blink",dim&&bright,"闪烁边框实际切换透明度");
            Check("pause",Key(801),"调用录制窗口的暂停热键处理");
            await Wait(()=>!w.running||w.paused&&!w.busy);
            Check("paused",w.running&&w.paused&&!w.timer.IsRunning&&cues==1,"暂停时计时停止，提示音调用一次，测试使用计数器接收");
            swatch.Background=Brushes.Gold;await Task.Delay(300);swatch.Background=new SolidColorBrush(Color.FromRgb(182,64,38));await Task.Delay(160);
            Check("resume",Key(801),"再次触发同一热键开始下一片段");
            await Wait(()=>!w.running||!w.paused&&!w.busy);
            Check("resumed",w.running&&w.timer.IsRunning&&cues==2,"继续后恢复计时，提示音回调总计两次");
            for(int i=0;i<26;i++){if(!Visible())throw new Exception("Synthetic window obscured");await Task.Delay(48);}
            Check("stop",Key(802),"停止分支自动合成测试文件");
            await Wait(()=>!w.running,60);
            Check("release",w.recordingKeys.Count==0&&w.boundary==null&&w.Bar.Visibility==Visibility.Collapsed&&w.Width==570&&
                w.Last.Visibility==Visibility.Visible&&File.Exists(w.last)&&!Key(801),"结束后恢复界面并清理热键，最近文件按钮可用");
            var result=await MovieTools.Inspect(w.last);
            Check("movie",result.Width==316&&result.Height==178&&result.Duration>2&&!result.Sound,$"成片 316 × 178，{result.Duration:0.00} 秒，无音频");
            reserved=RegisterHotKey(holder,1761,pause.Modifiers,pause.Key);
            Check("free",reserved,"结束后由独立窗口重新注册同一组合键成功");
            var input=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(w)!,0,System.Windows.Input.Key.Escape){RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
            w.RaiseEvent(input);
            Check("escape",input.Handled&&!w.IsVisible,"录制完成后 Esc 可以关闭工作室");
        }
        finally{
            if(reserved)UnregisterHotKey(holder,1761);
            if(w.running){
                w.pulse.Stop();w.delay?.Cancel();
                if(w.engine!=null&&!w.busy)await w.engine.EndSegment();
                w.Reset("test complete");
            }
            if(w.IsVisible)w.Close();Studio.Preferences=before;Studio.SelectArea=oldPick;
        }
    }
}
