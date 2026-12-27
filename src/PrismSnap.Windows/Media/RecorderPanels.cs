using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Microsoft.Win32;

namespace PrismSnap;
public partial class RecorderWindow
{
    string? manualName,chosenOutput;
    bool armed,powerOnce,scheduledFinish,interrupted;
    enum FinishAction { Save, Resume, Discard }
    FinishAction decision;
    static SolidColorBrush Ink(string hex)=>new((Color)ColorConverter.ConvertFromString(hex));
    static TextBlock Words(string value,double size=13,bool emphasis=false,string tint="#43586B")=>
        new(){Text=value,TextWrapping=TextWrapping.Wrap,Foreground=Ink(tint),FontSize=size,FontWeight=emphasis?FontWeights.SemiBold:FontWeights.Normal,
            VerticalAlignment=VerticalAlignment.Center};
    static Button Cmd(string title,Action go,bool active=false)
    {
        var b=new Button{Content=title,Tag=active?"primary":"flat",Padding=new Thickness(13,8,13,8),Margin=new Thickness(6,0,0,0)};
        b.Click+=(_,_)=>go();return b;
    }
    static StackPanel Across(params UIElement[] items)
    {
        var line=new StackPanel{Orientation=Orientation.Horizontal};
        foreach(var c in items)line.Children.Add(c);return line;
    }
    static CheckBox Option(string name,bool state=false)=>new(){Content=name,IsChecked=state,Margin=new Thickness(0,7,10,5),VerticalContentAlignment=VerticalAlignment.Center};
    static TextBox Entry(string text,double width=205)=>new(){Text=text,Width=width,MinHeight=32,VerticalContentAlignment=VerticalAlignment.Center};
    static ComboBox SetOf(int selected,double width,params string[] labels)=>new(){ItemsSource=labels,SelectedIndex=selected,MinHeight=32,Width=width};
    static void Pair(StackPanel panel,string key,FrameworkElement content)
    {
        var title=Words(key,13,true);title.Width=112;
        var pair=new DockPanel{Margin=new Thickness(0,5,0,6)};
        DockPanel.SetDock(title,Dock.Left);pair.Children.Add(title);pair.Children.Add(content);panel.Children.Add(pair);
    }
    Window PanelFor(string title,string helper,out StackPanel body,out StackPanel footer,out TextBlock status,double width=590)
        =>PanelFor(this,title,helper,out body,out footer,out status,width);
    static Window PanelFor(Window owner,string title,string helper,out StackPanel body,out StackPanel footer,out TextBlock status,double width)
    {
        var panel=new DockPanel{Margin=new Thickness(22,19,22,18)};
        var top=new StackPanel{Margin=new Thickness(1,0,0,15)};
        top.Children.Add(Words(title,21,true,"#133D39"));var intro=Words(helper,12.5);intro.Margin=new Thickness(0,6,0,0);top.Children.Add(intro);
        DockPanel.SetDock(top,Dock.Top);panel.Children.Add(top);
        var tail=new StackPanel();status=Words("",12.5,false,"#AB3E2C");
        status.Margin=new Thickness(0,9,0,8);tail.Children.Add(status);
        footer=Across();footer.HorizontalAlignment=HorizontalAlignment.Right;tail.Children.Add(footer);
        DockPanel.SetDock(tail,Dock.Bottom);panel.Children.Add(tail);
        body=new StackPanel();
        panel.Children.Add(new Border{CornerRadius=new CornerRadius(12),BorderThickness=new Thickness(1),BorderBrush=Ink("#DEE7EA"),Background=Brushes.White,
            Padding=new Thickness(18,11,13,12),Child=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}});
        return new Window{Title=title+"   ·   棱镜截图",Content=panel,Width=Math.Min(width,SystemParameters.WorkArea.Width),
            SizeToContent=SizeToContent.Height,MaxHeight=SystemParameters.WorkArea.Height,ResizeMode=ResizeMode.NoResize,FontFamily=owner.FontFamily,FontSize=13,
            Owner=owner.IsLoaded?owner:null,Opacity=owner.Opacity,ShowActivated=owner.ShowActivated,WindowStartupLocation=owner.IsLoaded?WindowStartupLocation.CenterOwner:WindowStartupLocation.CenterScreen,Background=Ink("#F4F7F8")};
    }
    void TimerSettings(object sender,RoutedEventArgs e)
    {
        if(TimerDialog().ShowDialog()==true)Start(sender,e);
    }
    internal Window TimerDialog()
    {
        var dlg=PanelFor("定时录制","先设置录制范围和音源，再选择开始与结束时间。跨过午夜时自动按次日计算。",out var body,out var buttons,out var status,614);
        var at=Entry(Delay.Text.Contains(':')?Delay.Text:DateTime.Now.AddMinutes(2).ToString("HH:mm:ss"),149);
        var until=Entry(Duration.Text=="0"?"600":Duration.Text,149);
        var rel=SetOf(Duration.Text.Contains(':')?0:1,139,"结束时刻","时长（秒）");
        var line=Words("",13,true,"#126B5C");
        var fmt=SetOf(Format.SelectedIndex,117,"MP4","WMV","MP3 纯音频");
        var quality=SetOf(Quality.SelectedIndex,162,"精细","高清","节省空间","超高","极小文件");
        var folder=Entry(Output.Text,269);var automatic=Option("自动文件名",manualName==null);var name=Entry(manualName??"",251);
        var sleep=Option("到时正常保存后，倒计时 30 秒再让电脑睡眠");
        void ShowPlan()
        {
            try{
                if(!at.Text.Contains(':'))throw new ArgumentException("开始时刻格式为 HH:mm 或 HH:mm:ss。");
                if(until.Text.Contains(':')!=(rel.SelectedIndex==0))throw new ArgumentException("请填写结束时刻或整秒时长。");
                var timing=Session.Parse(at.Text,until.Text,DateTime.Now,true);
                line.Text=$"{Session.Clock(timing.Until)}    ·    共 {timing.Duration}";
                status.Text="";
            }catch(Exception ex){line.Text="请检查时间";status.Text=ex.Message;}
        }
        void NameState(){name.IsEnabled=automatic.IsChecked!=true;name.ToolTip=name.IsEnabled?"不需要填写扩展名":"自动按录制选项中的模板命名";}
        Pair(body,"开始时刻",Across(at,Words("     24 小时制")));rel.Margin=new Thickness(0,0,10,0);
        Pair(body,"录制到",Across(rel,until));Pair(body,"预计结束",line);
        fmt.Margin=new Thickness(0,0,10,0);Pair(body,"格式与画质",Across(fmt,quality));
        Pair(body,"保存目录",Across(folder,Cmd("浏览",()=>{
            var choose=new OpenFolderDialog{InitialDirectory=folder.Text,Title="定时录制的保存位置"};
            if(choose.ShowDialog(dlg)==true)folder.Text=choose.FolderName;
        }),Cmd("打开",()=>{
            try{string path=Session.Folder(folder.Text);if(!Directory.Exists(path))throw new IOException("此目录尚未创建。");Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}
            catch(Exception ex){status.Text=ex.Message;}
        })));
        Pair(body,"命名",Across(automatic,name));Pair(body,"完成后",sleep);
        body.Children.Add(Words("MP3 仅录制声音。电脑需要保持唤醒。手动停止、取消或保存失败时不会进入睡眠。",12.5));
        automatic.Click+=(_,_)=>NameState();NameState();
        void QualityState(){quality.IsEnabled=fmt.SelectedIndex!=2;quality.ToolTip=quality.IsEnabled?"视频质量":"音频码率可在录制选项的声音页设置";}
        fmt.SelectionChanged+=(_,_)=>QualityState();QualityState();
        at.TextChanged+=(_,_)=>ShowPlan();until.TextChanged+=(_,_)=>ShowPlan();
        rel.SelectionChanged+=(_,_)=>{
            if(rel.SelectedIndex==0&&!until.Text.Contains(':')){
                try{until.Text=Session.Parse(at.Text,until.Text,DateTime.Now).Until?.ToString("HH:mm:ss")??"";}catch{until.Text="";}
            }else if(rel.SelectedIndex==1&&until.Text.Contains(':')){
                try{until.Text=Session.Parse(at.Text,until.Text,DateTime.Now).Seconds.ToString();}catch{until.Text="";}
            }
            ShowPlan();
        };
        ShowPlan();
        buttons.Children.Add(Cmd("取消",dlg.Close));
        buttons.Children.Add(Cmd("核对录制计划…",()=>{
            try{
                ShowPlan();if(status.Text!="")return;
                var target=Session.Folder(folder.Text);
                if(fmt.SelectedIndex==2&&Mic.IsChecked!=true&&Speaker.IsChecked!=true)throw new ArgumentException("请先在主窗口勾选麦克风或扬声器。");
                if(automatic.IsChecked!=true)Session.FileTarget(target,name.Text,Session.Suffix(fmt.SelectedIndex));
                manualName=automatic.IsChecked==true?null:name.Text.Trim();powerOnce=sleep.IsChecked==true;armed=true;
                Delay.Text=at.Text;Duration.Text=until.Text;Output.Text=target;Format.SelectedIndex=fmt.SelectedIndex;Quality.SelectedIndex=quality.SelectedIndex;
                dlg.DialogResult=true;
            }catch(Exception ex){status.Text=ex.GetBaseException().Message;}
        },true));
        return dlg;
    }

    internal Window ReviewPlan(CapturePlan p,Session timing)
    {
        bool video=p.Extension!=".mp3",timed=timing.Timed||armed;
        var dlg=PanelFor(timed?"确认定时录制":"开始录制前","核对采集范围、输入设备和保存设置。确认后才会启动录制。",out var body,out var buttons,out var status,608);
        if(video)Pair(body,"画面",Words($"{p.W} × {p.H} px    ·    {p.Fps} fps    ·    {p.Extension[1..].ToUpperInvariant()}    ·    {new[]{"精细","高清","节省空间","超高","极小文件"}[prefs.Quality]}",14,true,"#14685D"));
        else Pair(body,"音频格式",Words("MP3    ·    "+prefs.AudioBitrate+" kbps",14,true,"#14685D"));
        string Yes(bool yes)=>yes?"开":"关";
        Pair(body,"声音",Words($"麦克风 {Yes(p.Mic)}    ·    扬声器 {Yes(p.Speaker)}    ·    点击音 {Yes(video&&prefs.AudioClicks)}"));
        if(video){
            Pair(body,"摄像头",Words(string.IsNullOrWhiteSpace(p.Camera)?"关闭":p.Camera+"  ·  "+new[]{"左上","右上","左下","右下","全屏"}[prefs.CameraCorner]));
            Pair(body,"鼠标",Words($"指针 {Yes(p.Pointer)}    ·    高亮 {Yes(prefs.Follow)}    ·    点击 {Yes(Halo.IsChecked==true)}"));
            if(CaptureEngine.Moves(p))Pair(body,"取景范围",Words(prefs.AcrossScreens?"录制框随鼠标移动，可进入其他显示器。":"录制框随鼠标移动，限起始显示器内。",13,true,"#A14D2D"));
            if(prefs.Title){
                var length=prefs.ManualTitle&&!timed?"手动结束":prefs.TitleLength+" 秒";
                Pair(body,"片头",Words($"{prefs.Heading}    ·    {length}    ·    录音 {Yes(prefs.NarrateTitle&&(p.Mic||p.Speaker))}"));
            }
        }
        Pair(body,timing.ClockStart?"开始时刻":"录制倒计时",Words(timing.ClockStart?Session.Clock(timing.Due):Math.Max(0,Math.Round((timing.Due-DateTime.Now).TotalSeconds))+" 秒"));
        Pair(body,"录制长度",Words(timing.Duration+(timing.End.HasValue?"    ·    "+Session.Clock(timing.End)+" 结束":"")));
        Pair(body,"保存",Words(chosenOutput??Path.Combine(p.Folder,prefs.Template+p.Extension)));
        Pair(body,"快捷键",Words($"暂停  {prefs.Pause}    停止  {prefs.Stop}"+(video?$"    放大  {prefs.ToggleZoom}":"")));
        if(powerOnce)Pair(body,"完成后",Words("自动保存成功后倒计时 30 秒，可取消睡眠。",13,true,"#A14D2D"));
        if(!p.Speaker)status.Text="扬声器录音已关闭，视频中的系统声音不会被录入。";
        var skip=Option("下次直接开始普通录制");
        if(!timed)body.Children.Add(skip);
        buttons.Children.Add(Cmd("返回调整",dlg.Close));
        buttons.Children.Add(Cmd(timed?"确认并开启定时":"开始",()=>{
            if(timing.ClockStart&&timing.Due<=DateTime.Now){status.Text="计划开始时间已过，请返回重新设置。";return;}
            if(skip.IsChecked==true)prefs.ReviewStart=false;
            dlg.DialogResult=true;
        },true));
        return dlg;
    }
    Window EndDialog(double length,int count,long bytes,string suffix,string folder,bool canResume=true)
    {
        var dlg=PanelFor("录制已暂停","保存当前片段、返回录制，或放弃本次录制。",out var body,out var buttons,out var status,584);
        Pair(body,"已录制",Words($"{MovieTools.Clock(length)}    ·    {count} 段    ·    临时数据 {bytes/1048576d:0.##} MB",14,true,"#126B5C"));
        Pair(body,"保存位置",Words(chosenOutput??Path.Combine(folder,prefs.Template+suffix)));
        decision=FinishAction.Resume;
        void Confirm(FinishAction action){decision=action;dlg.DialogResult=true;}
        buttons.Children.Add(Cmd("放弃…",()=>{
            if(MessageBox.Show(dlg,"确定永久放弃本次录制的临时片段吗？","放弃此次录制",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes)Confirm(FinishAction.Discard);
        }));
        if(canResume)buttons.Children.Add(Cmd("继续录制",()=>Confirm(FinishAction.Resume)));
        buttons.Children.Add(Cmd("另存为…",()=>{
            var file=new SaveFileDialog{InitialDirectory=folder,FileName="录制_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+suffix,Filter=suffix[1..].ToUpperInvariant()+"|*"+suffix,DefaultExt=suffix,OverwritePrompt=false};
            if(file.ShowDialog(dlg)!=true)return;
            try{chosenOutput=Session.FileTarget(Path.GetDirectoryName(file.FileName)!,Path.GetFileName(file.FileName),suffix);Confirm(FinishAction.Save);}
            catch(Exception ex){status.Text=ex.Message;}
        }));
        buttons.Children.Add(Cmd("保存",()=>Confirm(FinishAction.Save),true));return dlg;
    }
    void SleepAfterRecording()
    {
        if(SleepCountdown(TimeSpan.FromSeconds(1))&&!Forms.Application.SetSuspendState(Forms.PowerState.Suspend,false,false))
            Info.Text="Windows 未进入睡眠。文件已保存。";
    }
    bool SleepCountdown(TimeSpan interval,Action<int>? observe=null)
    {
        var dlg=PanelFor("录制已保存","你在这次定时录制中选择了完成后睡眠。",out var body,out var buttons,out var status,480);
        int left=30;
        var counter=Words("30 秒后睡眠",21,true,"#166A5B");counter.Name="SecondsLeft";body.Children.Add(counter);
        var progress=new ProgressBar{Value=left,Maximum=left,Height=7,Foreground=Ink("#177967"),Margin=new Thickness(0,11,0,8),Name="PowerProgress"};
        body.Children.Add(progress);
        var tick=new DispatcherTimer{Interval=interval};
        tick.Tick+=(_,_)=>{
            if(!dlg.IsVisible){tick.Stop();return;}
            --left;progress.Value=left;observe?.Invoke(left);
            if(left<=0){tick.Stop();dlg.DialogResult=true;}
            else counter.Text=$"{left} 秒后睡眠";
        };
        var cancel=Cmd("保持唤醒",dlg.Close,true);cancel.IsCancel=true;cancel.IsDefault=true;buttons.Children.Add(cancel);
        dlg.Closed+=(_,_)=>tick.Stop();dlg.Loaded+=(_,_)=>{observe?.Invoke(left);cancel.Focus();tick.Start();};
        return dlg.ShowDialog()==true;
    }
}