using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
namespace PrismSnap;
public partial class RecorderWindow
{
    static void Endpoints(ComboBox box,DataFlow flow,string name)
    {
        using var devices=new MMDeviceEnumerator();
        string? id=(box.SelectedItem as Endpoint)?.Id;
        var items=new List<Endpoint>{new(name,null)};
        foreach(var item in devices.EnumerateAudioEndPoints(flow,DeviceState.Active)){
            using(item)items.Add(new Endpoint(item.FriendlyName,item.ID));
        }
        box.ItemsSource=items;box.SelectedIndex=Math.Max(0,items.FindIndex(m=>m.Id==id));
    }
    Window SoundDialog(bool example=false)
    {
        var dlg=PanelFor("录音设备","电平取自 Windows 的当前端点。只有在开始录制后才会写入勾选的音轨。",out var body,out var buttons,out var message,592);
        var play=new ComboBox{MinHeight=31};var mic=new ComboBox{MinHeight=31};
        var playBar=new ProgressBar{Maximum=1,MinHeight=8,Foreground=Ink("#177967")};
        var micBar=new ProgressBar{Maximum=1,MinHeight=8,Foreground=Ink("#177967")};
        var playGain=Entry(prefs.LoopGain.ToString(),84);var micGain=Entry(prefs.MicGain.ToString(),84);
        Pair(body,"扬声器",play);Pair(body,"播放电平",playBar);Pair(body,"输出增益",Across(playGain,Words("    %")));
        Pair(body,"麦克风",mic);Pair(body,"输入电平",micBar);Pair(body,"输出增益",Across(micGain,Words("    %")));
        var enhance=Option("增强较轻的扬声器声音",prefs.Boost);Pair(body,"声音处理",enhance);
        var tick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(85)};
        MMDevice? a=null,b=null;
        void Release(){a?.Dispose();b?.Dispose();a=b=null;}
        bool filling=false;
        void Bind(){
            if(filling||example)return;
            Release();message.Text="";
            using var d=new MMDeviceEnumerator();
            MMDevice? Find(ComboBox ctl,DataFlow kind){
                try{return (ctl.SelectedItem as Endpoint)?.Id is {} id?d.GetDevice(id):d.GetDefaultAudioEndpoint(kind,Role.Multimedia);}
                catch{message.Text+="未找到可用的"+(kind==DataFlow.Capture?"麦克风。":"扬声器。");return null;}
            }
            a=Find(play,DataFlow.Render);b=Find(mic,DataFlow.Capture);tick.Start();
        }
        void Read(){
            if(example)return;
            try{
                filling=true;Endpoints(play,DataFlow.Render,"默认扬声器");Endpoints(mic,DataFlow.Capture,"默认麦克风");
                filling=false;Bind();
            }catch(Exception ex){message.Text=ex.GetBaseException().Message;filling=false;}
        }
        tick.Tick+=(_,_)=>{
            try{playBar.Value=a?.AudioMeterInformation.MasterPeakValue??0;micBar.Value=b?.AudioMeterInformation.MasterPeakValue??0;}
            catch{tick.Stop();Release();message.Text="设备状态已变化，请刷新列表。";}
        };
        play.SelectionChanged+=(_,_)=>Bind();mic.SelectionChanged+=(_,_)=>Bind();
        if(!example){
            dlg.Loaded+=(_,_)=>{
                filling=true;
                play.ItemsSource=Playback.ItemsSource;play.SelectedIndex=Playback.SelectedIndex;
                mic.ItemsSource=InputDevice.ItemsSource;mic.SelectedIndex=InputDevice.SelectedIndex;
                Read();
            };
        }else{
            play.Items.Add("扬声器 · 演示");mic.Items.Add("麦克风 · 演示");play.SelectedIndex=mic.SelectedIndex=0;
            playBar.Value=.67;micBar.Value=.33;
        }
        dlg.Closed+=(_,_)=>{tick.Stop();Release();};
        buttons.Children.Add(Cmd("Windows 声音设置",()=>{
            try{Process.Start(new ProcessStartInfo("ms-settings:sound"){UseShellExecute=true});}catch(Exception ex){message.Text=ex.Message;}
        }));
        buttons.Children.Add(Cmd("刷新设备",Read));buttons.Children.Add(Cmd("取消",dlg.Close));
        buttons.Children.Add(Cmd("应用",()=>{
            if(!int.TryParse(micGain.Text,out var one)||one<0||one>400||!int.TryParse(playGain.Text,out var two)||two<0||two>400){
                message.Text="增益范围为 0 至 400%。";return;
            }
            Playback.ItemsSource=play.ItemsSource;Playback.SelectedIndex=play.SelectedIndex;
            InputDevice.ItemsSource=mic.ItemsSource;InputDevice.SelectedIndex=mic.SelectedIndex;
            prefs.MicGain=one;prefs.LoopGain=two;prefs.Boost=enhance.IsChecked==true;
            DevicesRow.Visibility=Visibility.Visible;SoundHint.Text="勾选左侧声源后生效";SavePrefs();dlg.DialogResult=true;
        },true));return dlg;
    }
}