using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace PrismSnap;
public partial class RecorderWindow
{
    readonly HashSet<int> recordingKeys=new();
    Action PauseCue{get;set;}=()=>System.Media.SystemSounds.Asterisk.Play();
    void ChooseKeys(object sender,RoutedEventArgs e)
    {
        var menu=KeyPresets();
        menu.PlacementTarget=KeyOptions;
        menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen=true;
    }
    ContextMenu KeyPresets()
    {
        var menu=new ContextMenu();
        bool Matches(string a,string b)
        {
            try{return ParseShortcut(a)==ParseShortcut(b);}
            catch(Exception e) when(e is ArgumentException or FormatException or NotSupportedException){return false;}
        }
        bool enabled=!running&&!waiting&&!busy;
        void Preset(bool classic)
        {
            var standard=new RecordingPrefs();
            var pause=classic?"Ctrl+F11":standard.Pause;
            var zoom=classic?"F10":standard.ToggleZoom;
            var stop=classic?prefs.Stop:standard.Stop;
            var same=Matches(pause,prefs.Pause)&&Matches(zoom,prefs.ToggleZoom)&&Matches(stop,prefs.Stop);
            var item=new MenuItem{Header=classic?"经典暂停与缩放":"默认快捷键",
                InputGestureText=classic?pause+"  /  "+zoom:pause+"  /  "+zoom+"  /  "+stop,
                IsChecked=same,IsEnabled=enabled};
            if(classic)item.ToolTip="保留当前的停止录制快捷键。";
            item.Click+=(_,_)=>{
                if(running||waiting||busy)return;
                if(Matches(stop,pause)||Matches(stop,zoom)){Info.Text="快捷键重复，请换一组。";return;}
                prefs=prefs with{Pause=pause,ToggleZoom=zoom,Stop=stop};
                SavePrefs();
                ShowKeys();
            };
            menu.Items.Add(item);
        }
        Preset(true);
        Preset(false);
        var settings=new MenuItem{Header="录制选项",IsEnabled=enabled};
        settings.Click+=(_,_)=>{
            if(running||waiting||busy)return;
            var dlg=CreateOptions();
            if(dlg.Content is Panel panel && panel.Children.OfType<TabControl>().FirstOrDefault() is {} tabs &&
                tabs.Items.Count>3)tabs.SelectedIndex=3;
            dlg.ShowDialog();
        };
        menu.Items.Add(new Separator());menu.Items.Add(settings);
        return menu;
    }
    void FreeRecordingKeys()
    {
        foreach(int id in recordingKeys)UnregisterHotKey(handle,id);
        recordingKeys.Clear();
    }
    void GrabRecordingKeys(bool video)
    {
        FreeRecordingKeys();
        var failures=new List<string>();
        void Bind(int id,string text,Button control)
        {
            try{
                if(BindKey(id,text)){
                    recordingKeys.Add(id);
                    control.ToolTip=text;
                    return;
                }
            }
            catch(Exception ex)when(ex is ArgumentException or FormatException or NotSupportedException){}
            failures.Add(text);
            control.ToolTip="快捷键冲突，请使用按钮    "+text;
        }
        Bind(801,prefs.Pause,Pause);
        Bind(802,prefs.Stop,Stop);
        if(video)Bind(803,prefs.ToggleZoom,ZoomToggle);
        if(failures.Count>0)Title="快捷键冲突，请使用按钮  ·  "+string.Join(" / ",failures);
    }
}
