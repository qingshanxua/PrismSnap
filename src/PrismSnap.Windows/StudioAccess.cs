using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using D=System.Drawing;
namespace PrismSnap;

internal sealed partial class CaptureOverlay
{
    internal static D.Color? FixtureColor()
    {
        using var image=new D.Bitmap(344,122);
        image.SetPixel(125,64,D.Color.FromArgb(0x14,0x82,0x61));
        using var area=new CaptureOverlay("picker",image,new D.Rectangle(0,0,344,122),D.Size.Empty);
        area.OnMouseDown(new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,125,64,0));
        return area.SampledColor;
    }
}

internal sealed partial class App
{
    async Task VerifyStudioAccess(string root,Action<Window,string,int,int> view)
    {
        var folder=Directory.CreateDirectory(Path.Combine(root,"studio")).FullName;
        var log=Path.Combine(folder,"routes.tsv");
        void Check(string key,bool ok,string note){
            File.AppendAllText(log,$"studio.{key}\t{(ok?"PASS":"FAIL")}\t{note}\n");
            if(!ok)throw new InvalidDataException(key+" "+note);
        }
        var before=P;var provider=Snip.PickColorSource;
        P=new Preferences{Folder=folder,RememberFiles=false};ApplyProfile();
        var wasVisible=DockBar.IsVisible;
        var running=Windows.OfType<RecorderWindow>().Count();
        var exportFrame=Studio.ExportFrame!;
        try{
            Check("clean",running==0&&Desk==null,"录屏前无残留窗口");
            DockBar.Reveal();
            P.HideWhileRecording=true;
            Start("rec");
            var studio=Windows.OfType<RecorderWindow>().Single();
            Check("hide",!DockBar.IsVisible&&studio.IsVisible,"从悬浮栏进入录屏，自动收起");
            studio.WindowState=WindowState.Minimized;Start("rec");
            Check("activate",studio.WindowState==WindowState.Normal&&Windows.OfType<RecorderWindow>().Single()==studio,"重复调用恢复已有工作室，不重复创建");
            studio.VerifyKeyPresets(Check);
            Snip.PickColorSource=CaptureOverlay.FixtureColor;
            int total=0;
            var options=studio.CreateOptions();options.ShowActivated=false;options.ShowInTaskbar=false;options.Opacity=0;
            try{
                options.Show();options.UpdateLayout();
                var pages=UiTree(options).OfType<TabControl>().First();
                for(int i=0;i<pages.Items.Count;i++){
                    pages.SelectedIndex=i;options.UpdateLayout();
                    foreach(var button in UiTree(options).OfType<Button>().Where(b=>Equals(b.Content,"屏幕取色")).ToArray()){
                        int n=UiTree(options).OfType<TextBox>().Count(t=>t.Text=="#148261");
                        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check("pick"+total,UiTree(options).OfType<TextBox>().Count(t=>t.Text=="#148261")==n+1,"从模拟像素经取色器送入录屏配置页 "+(i+1));
                        total++;
                    }
                }
                Check("colors",total==4,"效果、录制边界、相机边框与控制条四处颜色按钮");
            }finally{options.Close();}
            var title=new CardDesigner(studio,new CardStyle(),"图像说明","色彩预览"){Opacity=0,ShowActivated=false,ShowInTaskbar=false};
            try{
                title.Show();title.UpdateLayout();
                Button[] buttons=UiTree(title).OfType<Button>().Where(b=>Equals(b.Content,"取色")).ToArray();
                foreach(var btn in buttons)btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                UiTree(title).OfType<Button>().Single(b=>Equals(b.Content,"刷新预览")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check("card",buttons.Length==3&&title.Accepted.Background=="#148261"&&title.Accepted.Main.Ink=="#148261",
                    "标题页主文字、文字底色和画布取样，用已接受的样式核对");
            }finally{title.Close();}
            Snip.PickColorSource=provider;
            studio.Close();
            Check("restore",DockBar.IsVisible,"关闭工作室恢复原有悬浮栏");
            P.HideWhileRecording=false;Start("rec");studio=Windows.OfType<RecorderWindow>().Single();
            Check("visible",DockBar.IsVisible&&studio.IsVisible,"关闭隐藏选项时悬浮栏仍可用");studio.Close();
            DockBar.Hide();P.HideWhileRecording=true;Start("rec");Windows.OfType<RecorderWindow>().Single().Close();
            Check("tray",!DockBar.IsVisible,"原本收起的悬浮栏仍保持收起");
            DockBar.Reveal();var editor=Editor();var doc=Images.Draw(120,80,_=>{},Brushes.AliceBlue);
            editor.Add(doc);var current=editor.Current;
            Start("rec");
            Check("min",editor.WindowState==WindowState.Minimized,"从编辑器进入录屏，编辑器最小化");
            Windows.OfType<RecorderWindow>().Single().Close();
            Check("back",editor.WindowState!=WindowState.Minimized&&editor.Current==current&&current!.Dirty&&!DockBar.IsVisible,
                "录屏关闭后恢复编辑器，未保存文档和悬浮栏状态保留");
            editor.Docs.ForEach(d=>d.Editor.Dirty=false);editor.Close();
            await MovieTools.Run("ffmpeg",new[]{"-loglevel","error","-f","lavfi","-i","testsrc2=size=384x216:duration=1.25:rate=24",
                "-c:v","libx264","-pix_fmt","yuv420p","-n",Path.Combine(folder,"frame-preview.mp4")});
            var clip=Path.Combine(folder,"frame-preview.mp4");
            OpenRequested(new[]{clip});
            var movie=Windows.OfType<TimelineWindow>().Single();
            try{
                await movie.CheckFrameAccess(folder,exportFrame,Check,view);
                Studio.ExportFrame=exportFrame;
                await movie.CheckMovieCanvas(folder,Check,view);
            }finally{movie.RememberState();movie.Close();}
            await RecorderWindow.CheckSavedRoutes(folder,clip,Check,view);
        }finally{
            Studio.ExportFrame=exportFrame;Snip.PickColorSource=provider;
            foreach(var window in Windows.OfType<RecorderWindow>().ToArray())window.Close();
            if(wasVisible)DockBar.Reveal();else DockBar.Hide();
            P=before;ApplyProfile();
        }
    }
}

public partial class TimelineWindow
{
    internal async Task CheckFrameAccess(string folder,Func<Window,BitmapSource,string,string?> exporter,
        Action<string,bool,string> check,Action<Window,string,int,int> view)
    {
        for(int i=0;i<400&&(file==""||loading);i++)await Task.Delay(30);
        check("launch",!loading&&media.Width==384&&media.Height==216&&file==Path.Combine(folder,"frame-preview.mp4"),
            "由程序文件入口打开合成 MP4，等待剪辑器实际载入");
        Position.Value=.5;string output=Path.Combine(folder,"frame-output.png");
        Exception? fault=null;byte[]? before=null;
        Studio.ExportFrame=(owner,b,name)=>{
            before=Images.Bytes(b);
            _=Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(async ()=>{
                var preview=Application.Current.Windows.OfType<ExportStudio>().Single();
                try{
                    check("filename",owner==this&&name.EndsWith("_帧12"),"当前画面为第 12 帧，另存建议名称含源文件名和帧号");
                    var jpg=await preview.Inspect("jpg");
                    check("jpg",jpg.Bytes[0]==255&&jpg.Bytes[1]==216&&jpg.Preview.PixelWidth==384,"视频帧切到 JPEG，实际执行编码和解码");
                    var png=await preview.Inspect("png");
                    check("png",png.Type=="png"&&png.Preview.PixelHeight==216,"预览切回 PNG，恢复原尺寸");
                    var panel=(FrameworkElement)preview.Content;
                    view(preview,"frame-export",(int)Math.Ceiling(panel.ActualWidth+36),(int)Math.Ceiling(panel.ActualHeight+30));
                    preview.ChoosePath=d=>{d.FileName=output;return true;};
                    App.FrameCommit(preview);
                    if(preview.IsVisible)throw new IOException("保存帧对话框未完成");
                }catch(Exception error){fault=error;if(preview.IsVisible)preview.Close();}
            }));
            return exporter(owner,b,name);
        };
        await DeliverFrame(false);
        if(fault!=null)throw fault;
        check("store",before!=null&&File.Exists(output)&&Info.Text.Contains(output)&&Images.Bytes(Images.Load(output)).SequenceEqual(before),
            "提交预览保存当前帧，文件回读与原帧逐像素一致，目标路径由测试提供");
    }
}
internal sealed partial class App
{
    internal static void FrameCommit(ExportStudio dialog)=>UiTree(dialog).OfType<Button>().Single(b=>Equals(b.Content,"保存文件…")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}

public partial class RecorderWindow
{
    internal void VerifyKeyPresets(Action<string,bool,string> check)
    {
        if(!App.Testing)throw new InvalidOperationException();
        var old=prefs with{};
        var save=Studio.Save;
        try
        {
            RecordingPrefs? lastSave=null;
            int saves=0;
            Studio.Save=settings=>{lastSave=settings;saves++;};
            MenuItem Item(int n)=>KeyPresets().Items.OfType<MenuItem>().ElementAt(n);
            void Apply(int n)=>Item(n).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            prefs=prefs with{Stop="Ctrl+Shift+F6"};
            Apply(0);
            check("classicPause",saves==1&&lastSave?.Pause=="Ctrl+F11"&&ParseShortcut(prefs.Pause)==(0x4002u,0x7au)
                &&Info.Text.Contains("Ctrl+F11")&&Item(0).IsChecked,"录制快捷键菜单选择经典暂停，已保存 Ctrl+F11，核对虚拟键和显示文字");
            check("classicZoom",ParseShortcut(prefs.ToggleZoom)==(0x4000u,0x79u)&&lastSave?.ToggleZoom=="F10"&&
                lastSave?.Stop=="Ctrl+Shift+F6"&&Info.Text.Contains("F10"),"经典缩放 F10，保留现有停止键 Ctrl+Shift+F6");
            Apply(1);
            check("classicReset",saves==2&&lastSave?.Pause=="Ctrl+Alt+F8"&&lastSave.Stop=="Ctrl+Alt+F9"&&lastSave.ToggleZoom=="Ctrl+Alt+F7"&&
                Item(1).IsChecked&&!Item(0).IsChecked,"默认方案恢复三个录制快捷键并更新菜单勾选");
            prefs=prefs with{Stop="F10"};Apply(0);
            check("classicConflict",saves==2&&prefs.Pause=="Ctrl+Alt+F8"&&prefs.Stop=="F10"&&Info.Text.Contains("重复"),
                "现有停止键与 F10 冲突时，保留原键位和已保存配置");
            prefs=old;waiting=true;
            check("classicBusy",!Item(0).IsEnabled&&!Item(1).IsEnabled&&!Item(2).IsEnabled,"等待录制期间三项键位操作均不可用");
        }
        finally{waiting=false;prefs=old;Studio.Save=save;ShowKeys();}
    }
}
