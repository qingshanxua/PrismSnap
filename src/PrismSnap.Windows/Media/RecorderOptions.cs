using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.Threading.Tasks;
using System.Windows.Interop;
using Forms=System.Windows.Forms;

namespace PrismSnap;
public partial class RecorderWindow
{
    RecordingPrefs prefs = Studio.Preferences with{};
    Rect liveBounds;
    Brush? idleBackground;

    void RefreshScreens(ScreenLayout layout)
    {
        Screen.Items.Clear();screens.Clear();custom=-1;
        void Add(string name,System.Drawing.Rectangle b){
            screens.Add(new(b.X,b.Y,b.Width,b.Height));Screen.Items.Add($"{name}    {b.Width} × {b.Height}");
        }
        string Title(int i)=>layout.Displays[i].Primary?"主屏幕":"屏幕 "+(i+1);
        for(int i=0;i<layout.Displays.Length;i++)Add(Title(i),layout.Displays[i].Bounds);
        if(layout.Displays.Length>1)Add("全部屏幕",layout.All);
        for(int i=0;i<layout.Displays.Length;i++)Add(Title(i)+"    隐藏任务栏",layout.Displays[i].Work);
        Screen.SelectedIndex=0;
    }
    void RestoreRecorder()
    {
        idleBackground=Background;
        Rate.SelectedIndex=Math.Clamp(prefs.Fps,0,7);
        Quality.SelectedIndex=Math.Clamp(prefs.Quality,0,4);
        Format.SelectedIndex=Math.Clamp(prefs.Format,0,2);
        Pointer.IsChecked=prefs.Cursor;Halo.IsChecked=prefs.ClickHalo;
        if(Directory.Exists(prefs.Folder))Output.Text=prefs.Folder;
        if(File.Exists(prefs.LastFile)){last=prefs.LastFile;Last.Visibility=Visibility.Visible;}
        ShowKeys();
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape&&prefs.Esc&&!running){Close();e.Handled=true;}};
    }
    void ShowKeys()
    {
        Info.Text=$"暂停 / 继续  {prefs.Pause}    放大  {prefs.ToggleZoom}    停止  {prefs.Stop}";
        Pause.ToolTip=prefs.Pause;Stop.ToolTip=prefs.Stop;ZoomToggle.ToolTip="以鼠标为中心标记放大，保存时合成    "+prefs.ToggleZoom;
    }
    void SavePrefs()
    {
        prefs.Cursor=Pointer.IsChecked==true;prefs.ClickHalo=Halo.IsChecked==true;
        prefs.Format=Format.SelectedIndex;prefs.Quality=Quality.SelectedIndex;prefs.Fps=Rate.SelectedIndex;
        if(Directory.Exists(Output.Text))prefs.Folder=Output.Text;
        prefs.LastFile=last;
        // Device names, microphone activation and camera streams are session scoped.
        Studio.Save?.Invoke(prefs with{});
    }
    static bool Available(Rect area,ScreenLayout layout)
    {
        var bounds=layout.All;
        if(area.Width<8||area.Height<8||area.X<bounds.Left||area.Y<bounds.Top||area.Right>bounds.Right||area.Bottom>bounds.Bottom)return false;
        var box=new System.Drawing.Rectangle((int)area.Left,(int)area.Top,(int)area.Width,(int)area.Height);
        return layout.Displays.Any(display=>display.Bounds.IntersectsWith(box));
    }
    void ReloadScreens(ScreenLayout layout)
    {
        int selected=Screen.SelectedIndex;
        var previous=selected>=0?screens[selected]:Rect.Empty;
        bool wasCustom=selected>=0&&selected==custom;
        RefreshScreens(layout);
        if(wasCustom&&Available(previous,layout))SetArea(previous,layout);
        else if(selected>=0&&!wasCustom&&screens.Contains(previous))Screen.SelectedIndex=screens.IndexOf(previous);
        else{Screen.SelectedIndex=-1;Info.Text="显示器已变更，请重新选择录制范围。";}
    }
    void SetArea(Rect area,ScreenLayout? layout=null)
    {
        if(!Available(area,layout??ScreenLayout.Current()))throw new ArgumentException("录制区域超出当前桌面，请重新选择。");
        if(custom<0){custom=screens.Count;screens.Add(area);Screen.Items.Add("");}
        screens[custom]=area;Screen.Items[custom]=$"自定义区域    {area.Width:0} × {area.Height:0}";Screen.SelectedIndex=custom;
    }
    async Task PickArea(string type)
    {
        Hide();
        try{
            var region=Studio.SelectArea==null?await selector():await Studio.SelectArea(type,prefs.FixedWidth,prefs.FixedHeight);
            if(region.HasValue)SetArea(region.Value);
        }catch(Exception ex){Info.Text=ex.Message;}finally{Show();if(ShowActivated)Activate();}
    }
    void MoreAreas(object sender,RoutedEventArgs e)
    {
        var menu=new ContextMenu{Placement=PlacementMode.Bottom,PlacementTarget=(Button)sender};
        void Add(string text,Action act,bool enabled=true){
            var item=new MenuItem{Header=text,IsEnabled=enabled,Padding=new Thickness(9,5,16,5)};
            item.Click+=(_,_)=>{try{act();}catch(Exception ex){Info.Text=ex.Message;}};menu.Items.Add(item);
        }
        Add("窗口或控件…",()=>_ = PickArea("window"));
        Add("自由矩形…",()=>_ = PickArea("rect"));
        Add($"固定尺寸 {prefs.FixedWidth} × {prefs.FixedHeight}…",()=>_ = PickArea("fixed"));
        Add("重复上次区域",()=>SetArea(new(prefs.LastX,prefs.LastY,prefs.LastW,prefs.LastH)),prefs.LastW>0);
        Add("设置固定宽高…",()=>ShowPreferences(new Button{Tag=0},e));
        Add("刷新显示器",()=>ReloadScreens(ScreenLayout.Current()));
        menu.IsOpen=true;
    }
    Action<ProcessStartInfo> OpenResult=info=>{using var launched=Process.Start(info);};
    void RecentActions(object sender,RoutedEventArgs e)=>RecentMenu((Button)sender).IsOpen=true;
    ContextMenu RecentMenu(Button sender)
    {
        var menu=new ContextMenu{Placement=PlacementMode.Top,PlacementTarget=(Button)sender};
        void Add(string text,Action act,bool active=true){
            var item=new MenuItem{Header=text,Padding=new Thickness(9,6,16,6),IsEnabled=active};
            item.Click+=(_,_)=>{try{if(!File.Exists(last))throw new FileNotFoundException("上次录制的文件已移动。");act();}catch(Exception ex){Info.Text=ex.Message;}};
            menu.Items.Add(item);
        }
        Add("播放",()=>AfterRecording(2));Add("在剪辑器中打开",()=>AfterRecording(3));
        Add("转换原片或提取音频…",()=>Converter(this,last,Path.GetExtension(last).Equals(".mp3",StringComparison.OrdinalIgnoreCase),OpenResult).ShowDialog());
        menu.Items.Add(new Separator());
        Add("打开文件位置",()=>AfterRecording(1));Add("新建邮件草稿",()=>AfterRecording(4),Studio.Draft!=null);
        return menu;
    }
    void AfterRecording(int mode)
    {
        try{
            if(mode==0)return;
            if(!File.Exists(last))throw new FileNotFoundException("上次录制的文件已移动。");
            if(mode==1)OpenResult(ShellTarget.Folder(Path.GetDirectoryName(Path.GetFullPath(last))!));
            if(mode==2){
                if(Path.GetExtension(last).ToLowerInvariant() is not (".mp3" or ".wmv" or ".mp4"))throw new ArgumentException("请先转换为可播放的录制格式。");
                OpenResult(new ProcessStartInfo(Path.GetFullPath(last)){UseShellExecute=true});
            }
            if(mode==3){
                var movie=new TimelineWindow(Output.Text,last);
                if(Opacity==0){movie.ShowActivated=false;movie.ShowInTaskbar=false;movie.Opacity=0;}
                movie.Show();
            }
            if(mode==4)Studio.Draft?.Invoke(this,last);
        }catch(Exception ex){Info.Text="录制文件已保存。"+ex.GetBaseException().Message;}
    }
    public static (uint Modifiers,uint Key) ParseShortcut(string text)
    {
        if(new KeyGestureConverter().ConvertFromInvariantString(text) is not KeyGesture gesture || gesture.Key==Key.None||
            (gesture.Modifiers==ModifierKeys.None&&gesture.Key is <Key.F1 or >Key.F24))throw new ArgumentException("请用功能键或带 Ctrl、Alt 的组合键。");
        return ((uint)gesture.Modifiers|0x4000u,(uint)KeyInterop.VirtualKeyFromKey(gesture.Key));
    }
    bool BindKey(int id,string text)
    {
        var key=ParseShortcut(text);
        return RegisterHotKey(handle,id,key.Modifiers,key.Key);
    }
    void ShowPreferences(object sender,RoutedEventArgs e)=>CreateOptions().ShowDialog();
    internal Window CreateOptions()
    {
        var dlg=new Window{Owner=IsLoaded?this:null,Title="录制选项",WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=644,
            Height=Math.Min(610,SystemParameters.WorkArea.Height),MinWidth=520,MinHeight=400,Background=Background,FontSize=13,FontFamily=FontFamily};
        var body=new DockPanel{Margin=new Thickness(18)};
        var tabs=new TabControl{Background=Brushes.White,BorderBrush=new SolidColorBrush(Color.FromRgb(222,230,236))};
        var bottom=new DockPanel{Margin=new Thickness(0,12,0,0)};
        DockPanel.SetDock(bottom,Dock.Bottom);body.Children.Add(bottom);
        body.Children.Add(tabs);dlg.Content=body;
        var page=new StackPanel();
        StackPanel Tab(string text){
            page=new StackPanel{Margin=new Thickness(18,10,18,16)};
            tabs.Items.Add(new TabItem{Header=text,Padding=new Thickness(11,7,11,7),Content=new ScrollViewer{Content=page,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}});return page;
        }
        TextBlock Hint(string text,bool bold=false)=>new(){Text=text,FontSize=bold?15:12.5,Foreground=new SolidColorBrush(bold?Color.FromRgb(18,97,90):Color.FromRgb(75,97,120)),TextWrapping=TextWrapping.Wrap,
            FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,Margin=new Thickness(0,9,0,5),VerticalAlignment=VerticalAlignment.Center};
        void Row(string name,params FrameworkElement[] content)
        {
            var row=new WrapPanel{Margin=new Thickness(0,7,0,0)};
            row.Children.Add(new TextBlock{Text=name,Width=111,VerticalAlignment=VerticalAlignment.Center});
            foreach(var child in content){child.VerticalAlignment=VerticalAlignment.Center;child.Margin=new Thickness(0,2,9,2);row.Children.Add(child);}
            page.Children.Add(row);
        }
        ComboBox List(int n,int w,params string[] names)=>new(){ItemsSource=names,SelectedIndex=n,Width=w};
        TextBox Text(object value,int w=84)=>new(){Text=value.ToString(),Width=w};
        Button Button(string label,Action act)
        {
            var b=new Button{Content=label,Padding=new Thickness(13,6,13,6)};b.Click+=(_,_)=>act();return b;
        }
        CheckBox Check(string name,bool value)=>new(){Content=name,IsChecked=value,VerticalContentAlignment=VerticalAlignment.Center};
        Button ColorPicker(TextBox box)=>Button("选色",()=>{
            using var picker=new Forms.ColorDialog{FullOpen=true};
            if(picker.ShowDialog()==Forms.DialogResult.OK)box.Text=$"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}";
        });
        Button ScreenPicker(TextBox box)=>Button("屏幕取色",()=>{if(Studio.ScreenColor?.Invoke() is {} value)box.Text=value;});
        Tab("画面");
        page.Children.Add(Hint("设置固定录制区域及输出画面",true));
        var fw=Text(prefs.FixedWidth);var fh=Text(prefs.FixedHeight);Row("固定宽高",fw,Hint("×"),fh,Hint("像素"));
        var widths=new[]{0,3840,2560,1920,1280,960,640,480};
        var max=List(Math.Max(0,Array.IndexOf(widths,prefs.MaxWidth)),150,"原始像素","3840 px","2560 px","1920 px","1280 px","960 px","640 px","480 px");
        var sharp=Check("缩小后锐化",prefs.Sharpen);Row("最大宽度",max,sharp);
        var zoom=List(prefs.Zoom-2,114,"200%","300%","400%");Row("录制中放大",zoom,Hint("以按下快捷键时的光标为中心"));
        var follow=Check("突出显示指针",prefs.Follow);
        var star=List(prefs.Star?1:0,103,"圆形","星形");var radius=Text(prefs.CursorSize,68);
        var color=Text(prefs.Highlight,113);Row("鼠标特效",follow,star,radius,Hint("像素"));
        Row("效果颜色",color,ColorPicker(color),ScreenPicker(color));
        var track=Check("录制区域跟随鼠标",prefs.TrackRegion);var cross=Check("允许跨显示器移动",prefs.AcrossScreens);
        cross.IsEnabled=prefs.TrackRegion;track.Click+=(_,_)=>cross.IsEnabled=track.IsChecked==true;
        Row("移动取景",track,cross);
        var border=Check("显示边框",prefs.Boundary);var thin=Check("细线",prefs.Thin);var blink=Check("闪烁",prefs.Blink);
        var line=Text(prefs.BoundaryColor,113);Row("录制边界",border,thin,blink);Row("边界颜色",line,ColorPicker(line),ScreenPicker(line));
        page.Children.Add(Hint("边框绘制在所选区域外围。录制期间可用画笔批注，放大段在保存时合成。"));
        Tab("摄像头");
        page.Children.Add(Hint("摄像头画中画",true));
        var corner=List(prefs.CameraCorner,150,"左上角","右上角","左下角","右下角","摄像头全屏");
        var shape=List(prefs.Shape,148,"矩形","圆角矩形","正方形","圆角正方形","圆形","椭圆形");
        Row("位置与形状",corner,shape);
        var pct=Text(prefs.CameraPct);var edge=Text(prefs.Stroke);var rim=Text(prefs.StrokeColor,113);
        Row("宽度占比",pct,Hint("%  ·  范围 5 至 80"));Row("边框厚度",edge,Hint("像素  ·  0 至 24"));
        Row("边框颜色",rim,ColorPicker(rim),ScreenPicker(rim));
        var shade=Check("阴影",prefs.Shadow);var flush=Check("紧贴角落",prefs.Flush);var mirror=Check("水平镜像",prefs.FlipCamera);
        Row("显示",shade,flush,mirror);
        var camBar=Check("在录制控制条上显示摄像头切换按钮",prefs.CameraControls);Row("控制",camBar);
        page.Children.Add(Hint("在录制主界面勾选摄像头后选择设备。全屏模式仅输出摄像头影像，不合成桌面。"));
        Tab("声音");
        page.Children.Add(Hint("分别调整录音电平",true));
        var mic=Text(prefs.MicGain);var loop=Text(prefs.LoopGain);var boost=Check("增强较轻的系统声音",prefs.Boost);
        Row("麦克风",mic,Hint("%   ·   0 至 400"));Row("扬声器",loop,Hint("%"),boost);
        var meter=Check("控制条电平指示",prefs.Meter);var beep=Check("暂停和继续时提示",prefs.Beep);Row("指示器",meter,beep);
        int[] rates={96,128,160,192,256,320};
        var bitrate=List(Math.Max(0,Array.IndexOf(rates,prefs.AudioBitrate)),138,rates.Select(b=>b+" kbps").ToArray());
        Row("音频质量",bitrate,Hint("WMV 最高 192 kbps"));
        var clicks=Check("录入点击音效",prefs.AudioClicks);var clickVol=Text(prefs.ClickVolume,65);Row("鼠标点击",clicks,clickVol,Hint("%   ·   0 至 100"));
        page.Children.Add(Hint("这里的增益仅作用于输出文件。点击音效由程序按时间生成，无需启用麦克风。"));
        Row("设备",Button("Windows 声音设置",()=>{try{Process.Start(new ProcessStartInfo("ms-settings:sound"){UseShellExecute=true});}catch{}}));
        Tab("控制");
        page.Children.Add(Hint("点击输入框，再按组合键",true));
        TextBox Keys(string value){
            var b=Text(value,200);b.IsReadOnly=true;
            b.PreviewKeyDown+=(_,e)=>{
                if(e.Key==Key.Tab)return;e.Handled=true;var k=e.Key==Key.System?e.SystemKey:e.Key;
                if(k is Key.RightCtrl or Key.LeftCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)return;
                try{b.Text=new KeyGestureConverter().ConvertToInvariantString(new KeyGesture(k,Keyboard.Modifiers))??value;}catch{}
            };return b;
        }
        var pk=Keys(prefs.Pause);var zk=Keys(prefs.ToggleZoom);var sk=Keys(prefs.Stop);
        Row("暂停与继续",pk);Row("放大与还原",zk);Row("停止录制",sk);
        var compact=Check("紧凑控制条",prefs.Compact);var esc=Check("Esc 关闭录屏主窗口",prefs.Esc);Row("显示",compact,esc);
        var tint=Text(prefs.PanelColor,113);Row("控制条颜色",tint,ColorPicker(tint),ScreenPicker(tint));
        var confirm=Check("录制前确认",prefs.ReviewStart);var confirmStop=Check("手动结束后询问保存",prefs.ReviewEnd);
        Row("确认",confirm,confirmStop);
        Row("还原",Button("默认快捷键",()=>{pk.Text="Ctrl+Alt+F8";sk.Text="Ctrl+Alt+F9";zk.Text="Ctrl+Alt+F7";}));
        Tab("输出");
        page.Children.Add(Hint("保存规则与录制完成后的动作",true));
        var templates=prefs.Templates.ToList();
        var pattern=Text(prefs.Template,293);
        Row("文件名模板",pattern,Button("列表…",()=>PatternDialog(dlg,templates,pattern.Text,(str,list)=>{pattern.Text=str;templates=list;}).ShowDialog()));
        var counter=Text(prefs.Count);Row("序号起点",counter,Button("重置",()=>counter.Text="1"));
        page.Children.Add(Hint("### 为三位序号，$Y $M $D 为年月日，$H $N $S 为时分秒，$Z 为毫秒。重名文件会自动跳过。"));
        var after=List(prefs.After,238,"显示已保存提示","打开所在文件夹","播放录制","在剪辑器中打开","新建邮件草稿");
        Row("完成后",after);
        var cover=prefs.Cover??new CardStyle();
        var title=Check("添加片头",prefs.Title);var len=Text(prefs.TitleLength,68);
        var heading=Text(prefs.Heading,328);var detail=Text(prefs.Description,328);
        var manual=Check("手动结束片头",prefs.ManualTitle);var narrate=Check("片头期间录入声音",prefs.NarrateTitle);
        Row("视频标题",title,len,Hint("秒"),manual);
        Row("标题文字",heading);Row("描述",detail);
        Row("片头",Button("设计与预览…",()=>{
            var box=screens[Math.Max(0,Screen.SelectedIndex)];
            var designer=new CardDesigner(dlg,cover,string.IsNullOrWhiteSpace(heading.Text)?"录制演示":heading.Text,detail.Text,(int)box.Width,(int)box.Height);
            if(designer.ShowDialog()==true){cover=designer.Accepted;title.IsChecked=true;heading.Text=designer.Main;detail.Text=designer.Sub;}
        }),narrate);
        page.Children.Add(Hint("仅使用已勾选的音源。定时录制按设置的秒数结束片头。"));
        manual.Click+=(_,_)=>len.IsEnabled=manual.IsChecked!=true;
        var notice=Hint("");notice.Foreground=Brushes.Firebrick;
        int Get(TextBox ctl,int low,int high,string n){
            if(int.TryParse(ctl.Text,out int val)&&val>=low&&val<=high)return val;
            throw new ArgumentException($"{n} 范围 {low} 至 {high}。");
        }
        var accept=Button("保存选项",()=>{
            try{
                var keys=new[]{pk,sk,zk}.Select(x=>ParseShortcut(x.Text)).Distinct().ToArray();
                if(keys.Length!=3)throw new ArgumentException("请使用三组不同的快捷键。");
                string validName=RecordingTemplates.Check(pattern.Text);
                if(title.IsChecked==true&&string.IsNullOrWhiteSpace(heading.Text))throw new ArgumentException("请填写标题文字。");
                prefs=prefs with{
                    FixedWidth=Get(fw,8,32766,"宽度"),FixedHeight=Get(fh,8,32766,"高度"),MaxWidth=widths[max.SelectedIndex],Sharpen=sharp.IsChecked==true,
                    Zoom=zoom.SelectedIndex+2,Follow=follow.IsChecked==true,Star=star.SelectedIndex==1,Highlight=RecordingPrefs.Hex(color.Text),CursorSize=Get(radius,12,180,"鼠标特效尺寸"),
                    TrackRegion=track.IsChecked==true,AcrossScreens=cross.IsChecked==true&&track.IsChecked==true,
                    Boundary=border.IsChecked==true,BoundaryColor=RecordingPrefs.Hex(line.Text),Thin=thin.IsChecked==true,Blink=blink.IsChecked==true,
                    CameraCorner=corner.SelectedIndex,Shape=shape.SelectedIndex,CameraPct=Get(pct,5,80,"摄像头比例"),Stroke=Get(edge,0,24,"边框"),StrokeColor=RecordingPrefs.Hex(rim.Text),
                    CameraControls=camBar.IsChecked==true,Shadow=shade.IsChecked==true,Flush=flush.IsChecked==true,FlipCamera=mirror.IsChecked==true,
                    MicGain=Get(mic,0,400,"麦克风"),LoopGain=Get(loop,0,400,"扬声器"),Boost=boost.IsChecked==true,Meter=meter.IsChecked==true,Beep=beep.IsChecked==true,
                    ReviewStart=confirm.IsChecked==true,ReviewEnd=confirmStop.IsChecked==true,AudioBitrate=rates[bitrate.SelectedIndex],
                    AudioClicks=clicks.IsChecked==true,ClickVolume=Get(clickVol,0,100,"音效"),Pause=pk.Text,Stop=sk.Text,ToggleZoom=zk.Text,Compact=compact.IsChecked==true,
                    Esc=esc.IsChecked==true,PanelColor=RecordingPrefs.Hex(tint.Text),Templates=templates,Template=validName,Count=Get(counter,1,999999999,"序号"),After=after.SelectedIndex,
                    ManualTitle=manual.IsChecked==true,NarrateTitle=narrate.IsChecked==true,Cover=cover,
                    Title=title.IsChecked==true,TitleLength=Get(len,1,600,"标题时长"),Heading=heading.Text,Description=detail.Text};
                SavePrefs();ShowKeys();dlg.DialogResult=true;
            }catch(Exception ex){notice.Text=ex.GetBaseException().Message;}
        });
        accept.Tag="primary";var cancel=Button("取消",dlg.Close);cancel.IsCancel=true;cancel.Margin=new Thickness(10,0,8,0);
        DockPanel.SetDock(accept,Dock.Right);DockPanel.SetDock(cancel,Dock.Right);
        var reset=Button("重置本页",()=>{
            switch(tabs.SelectedIndex){
                case 0:
                    fw.Text="1280";fh.Text="720";max.SelectedIndex=0;sharp.IsChecked=false;zoom.SelectedIndex=0;
                    follow.IsChecked=false;star.SelectedIndex=0;radius.Text="46";color.Text="#FFBE00";
                    border.IsChecked=true;thin.IsChecked=true;blink.IsChecked=false;line.Text="#E95D48";
                    track.IsChecked=false;cross.IsChecked=false;cross.IsEnabled=false;break;
                case 1:
                    corner.SelectedIndex=3;shape.SelectedIndex=1;pct.Text="22";edge.Text="2";rim.Text="#FFFFFF";
                    shade.IsChecked=true;flush.IsChecked=mirror.IsChecked=false;camBar.IsChecked=true;break;
                case 2:
                    mic.Text=loop.Text="100";boost.IsChecked=beep.IsChecked=clicks.IsChecked=false;
                    clickVol.Text="50";meter.IsChecked=true;bitrate.SelectedIndex=3;break;
                case 3:
                    pk.Text="Ctrl+Alt+F8";sk.Text="Ctrl+Alt+F9";zk.Text="Ctrl+Alt+F7";compact.IsChecked=false;esc.IsChecked=true;
                    tint.Text="#F5F7FB";confirm.IsChecked=confirmStop.IsChecked=true;break;
                case 4:
                    pattern.Text=new RecordingPrefs().Template;templates=new RecordingPrefs().Templates.ToList();counter.Text="1";title.IsChecked=narrate.IsChecked=manual.IsChecked=false;
                    cover=new();heading.Text=detail.Text="";len.Text="3";len.IsEnabled=true;after.SelectedIndex=0;break;
            }
            notice.Text="";
        });
        DockPanel.SetDock(reset,Dock.Left);
        bottom.Children.Add(accept);bottom.Children.Add(cancel);bottom.Children.Add(reset);bottom.Children.Add(notice);return dlg;
    }
}
