using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static PrismSnap.MovieTools;

namespace PrismSnap;
public partial class TimelineWindow
{
    bool zoomDrag;
    MovieExtras? ExtraSettings()
    {
        var cfg=new MovieExtras(cardStyle,slides.ToList(),DimensionsPreset.SelectedIndex,
            DimensionsPreset.SelectedIndex==1?(int)Seconds(ExactW):640,DimensionsPreset.SelectedIndex==1?(int)Seconds(ExactH):360,
            GifPalette.SelectedIndex,GifRate.SelectedIndex,DitherBox.SelectedIndex,Gain.Value,RateBox.SelectedIndex,Sharpen.IsChecked==true,EaseBox.SelectedIndex);
        if(cfg.Style==new CardStyle()&&slides.Count==0&&cfg.Preset==0&&cfg.Palette==0&&cfg.FrameRate==2&&cfg.Dither==1&&
            Math.Abs(cfg.Gain-1)<.0001&&cfg.Bitrate==2&&!cfg.Sharp&&cfg.Ease==0)return null;
        return cfg;
    }
    void ApplyExtras(MovieExtras? x)
    {
        var cfg=x??new MovieExtras(new(),new(),0,640,360,0,2,1,1,2,false,0);
        if(cfg is {Preset:<0 or >13} or {Palette:<0 or >5} or {FrameRate:<0 or >6} or {Dither:<0 or >3} or
             {Bitrate:<0 or >4} or {Ease:<0 or >3} or {Gain:<0 or >2} or {Width:<2 or >16384} or {Height:<2 or >16384}
             || cfg.Pages==null||cfg.Pages.Count>64||cfg.Style==null||cfg.Pages.Any(p=>p==null||p.Style==null||string.IsNullOrWhiteSpace(p.Heading)))
             throw new ArgumentException("无效的视频导出设置。");
        cardStyle=cfg.Style;slides.Clear();slides.AddRange(cfg.Pages);RefreshCards();
        DimensionsPreset.SelectedIndex=cfg.Preset;ExactW.Text=cfg.Width.ToString();ExactH.Text=cfg.Height.ToString();
        GifPalette.SelectedIndex=cfg.Palette;GifRate.SelectedIndex=cfg.FrameRate;DitherBox.SelectedIndex=cfg.Dither;
        Gain.Value=cfg.Gain;RateBox.SelectedIndex=cfg.Bitrate;Sharpen.IsChecked=cfg.Sharp;EaseBox.SelectedIndex=cfg.Ease;
    }
    internal MovieEdit MakeEdit(string dir,string destination)
    {
        int preset=DimensionsPreset.SelectedIndex;
        int w=new[]{0,1920,1280,960,640,480,3840,2560}[WidthBox.SelectedIndex],h=0;
        if(preset==1){
            w=(int)Seconds(ExactW);h=(int)Seconds(ExactH);
            if(w is <2 or >16384||h is <2 or >16384)throw new ArgumentException("请指定 2 至 16384 的宽与高。");
        }else if(preset>=2&&preset<=5)w=Math.Max(2,(int)Math.Round(media.Width*new[]{.25,.33,.5,.75}[preset-2]));
        else if(preset>5)(w,h)=new[]{(240,180),(320,240),(480,360),(640,480),(720,480),(800,600),(1280,800),(1920,1080)}[preset-6];
        var quality=new[]{18,22,28,15,32}[Quality.SelectedIndex];
        var opt=new EncodeOptions(256>>GifPalette.SelectedIndex,new[]{5,10,12,15,20,25,30}[GifRate.SelectedIndex],
            DitherBox.SelectedIndex,Sharpen.IsChecked==true,Gain.Value,h,preset!=0,new[]{96,128,192,256,320}[RateBox.SelectedIndex]);
        double a=Seconds(In),b=Seconds(Out);
        var clipped=cuts.Where(c=>c.End>a&&c.Start<b).Select(c=>new CutSpan(Math.Max(a,c.Start),Math.Min(b,c.End))).ToList();
        var firstCard=UseCard.IsChecked==true&&Seconds(CardAt)>=a&&Seconds(CardAt)<=b?CreateTitle(dir):null;
        var cards=Format.SelectedIndex<3?slides.Where(page=>page.At>=a&&page.At<=b).Select((page,n)=>ExportCard(dir,n+1,media.Width,media.Height,page)).ToList():new();
        var zones=zooms.ToList();
        if(zones.Count==0&&Zoom.Value>1&&EaseBox.SelectedIndex>0)zones.Add(new(Seconds(In),Seconds(Out),Zoom.Value,cx,cy,EaseBox.SelectedIndex*.5));
        return new(file,destination,Seconds(In),Seconds(Out),0,0,Zoom.Value,cx,cy,w,quality,Mute.IsChecked==true,
            Rasterize(dir),clipped,zones,firstCard,cards,opt);
    }
    internal void CutEdge(object sender,RoutedEventArgs e)
    {
        var isHead=((Button)sender).Tag as string=="before";
        First.Text=isHead?In.Text:N(Position.Value);Second.Text=isHead?N(Position.Value):Out.Text;
        DeletePart.IsExpanded=true;AddSpan(new Button{Tag="cut"},e);
    }
    void UpdateSpan(object sender,RoutedEventArgs e)
    {
        if(Edits.SelectedItem is not ListBoxItem item)return;
        bool cut=item.Tag is CutSpan;
        int count=cut?cuts.Count:zooms.Count;
        if(cut)cuts.Remove((CutSpan)item.Tag);
        else zooms.Remove((ZoomSpan)item.Tag);
        AddSpan(new Button{Tag=cut?"cut":"zoom"},e);
        if((cut?cuts.Count:zooms.Count)<count){
            if(cut)cuts.Add((CutSpan)item.Tag);else zooms.Add((ZoomSpan)item.Tag);
            RefreshSpans();
        }else Info.Text="已更新所选区间。";
    }
    void Step(object sender,RoutedEventArgs e)=>StepFrame(Convert.ToInt32(((Button)sender).Tag));
    void Stop(object sender,RoutedEventArgs e){Pause();Position.Value=0;}
    void Speaker(object sender,RoutedEventArgs e)
    {
        Player.IsMuted=!Player.IsMuted;MonitorMute.Content=Player.IsMuted?"恢复":"静音";
    }
    void CutDialog(object sender,RoutedEventArgs e){if(!loading&&rendering==null&&file!="")DurationDialog();}
    void MovieKeys(object sender,KeyEventArgs e)=>DispatchMovieKey(e,Keyboard.Modifiers,Keyboard.FocusedElement is TextBox);
    void DispatchMovieKey(KeyEventArgs e,ModifierKeys modifiers,bool editing)
    {
        if(rendering!=null||loading||editingOverlay)return;
        if(e.Key==Key.F1){ShortcutHelp();e.Handled=true;return;}
        var ctrl=modifiers==ModifierKeys.Control;
        if(zoomDrag&&e.Key==Key.Escape){CancelZoom();e.Handled=true;return;}
        if(trackDrag!=null){if(e.Key==Key.Escape){FinishTrack(false);Tracks.ReleaseMouseCapture();}e.Handled=true;return;}
        if(modifiers==(ModifierKeys.Control|ModifierKeys.Shift)&&e.Key==Key.S){SaveProject(this,e);e.Handled=true;return;}
        if(ctrl&&e.Key==Key.S){Export(this,e);e.Handled=true;return;}
        if(file!=""&&modifiers==ModifierKeys.Alt&&(e.Key==Key.Enter||e.SystemKey==Key.Enter)){FileDetails();e.Handled=true;return;}
        if(ctrl&&e.Key==Key.O){OpenFile(this,e);e.Handled=true;return;}
        if(ctrl&&e.Key==Key.G){
            if(file!=""&&media.Width>0){Format.SelectedIndex=2;Export(this,e);}
            else Info.Text="请先打开视频。";
            e.Handled=true;return;
        }
        if(editing||file=="")return;
        if(ctrl&&e.Key==Key.Z){if(!UndoTrack())Undo(this,e);e.Handled=true;return;}
        if(ctrl&&e.Key is Key.D1 or Key.NumPad1 or Key.D0 or Key.NumPad0){SetViewScale(e.Key is Key.D0 or Key.NumPad0?0:4);e.Handled=true;return;}
        if(ctrl&&e.Key==Key.End){Stop(this,e);e.Handled=true;return;}
        if(ctrl&&e.Key is Key.Left or Key.Right){StepFrame(e.Key==Key.Left?-1:1);e.Handled=true;return;}
        if(ctrl&&e.Key==Key.C){Snapshot(new Button{Tag="copy"},e);e.Handled=true;return;}
        if(modifiers!=ModifierKeys.None)return;
        switch(e.Key){
            case Key.Left:StepFrame(-1);break;
            case Key.Right:StepFrame(1);break;
            case Key.Space:Play(this,e);break;
            case Key.Home:Stop(this,e);break;
            case Key.End:Pause();Position.Value=media.Duration;break;
            case Key.M:Speaker(this,e);break;
            case Key.D:Pause();RichDrawing(new Button{Tag="add"},e);break;
            case Key.T:Pause();CardPanel.IsExpanded=true;CardPanel.BringIntoView();UseCard.IsChecked=true;CardAt.Text=N(Position.Value);Heading.Focus();Heading.SelectAll();break;
            case Key.X:DurationDialog();break;
            case Key.Z:Pause();Tool.SelectedIndex=5;First.Text=N(Position.Value);Second.Text=N(Math.Min(media.Duration,Position.Value+3));DeletePart.IsExpanded=true;DeletePart.BringIntoView();break;
            case Key.Delete:
                if(TitlesList.IsKeyboardFocusWithin)RemoveTitle(this,e);
                else if(Edits.IsKeyboardFocusWithin)RemoveSpan(this,e);
                else if(Objects.SelectedIndex>=0)DeleteMark(this,e);
                else return;
                break;
            default:return;
        }
        e.Handled=true;
    }
    void MovieMenu(object sender,RoutedEventArgs e)=>BuildMovieMenu(sender,e).IsOpen=true;
    ContextMenu BuildMovieMenu(object sender,RoutedEventArgs e)
    {
        var menu=new ContextMenu{PlacementTarget=(Button)sender,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
        void Add(string label,Action action,bool enabled=true){
            var item=new MenuItem{Header=label,IsEnabled=enabled,Padding=new Thickness(10,6,16,6)};
            item.Click+=(_,_)=>{try{action();}catch(Exception ex){Info.Text=ex.Message;}};menu.Items.Add(item);
        }
        Add("转换原片或提取音频…",()=>{Pause();RecorderWindow.Converter(this,file,Format.SelectedIndex>2).ShowDialog();});
        Add("保存当前画面…",()=>Snapshot(new Button{Tag="file"},e),media.Width>0);
        Add("复制当前画面    Ctrl+C",()=>Snapshot(new Button{Tag="copy"},e),media.Width>0);
        Add("显示原始像素    Ctrl+1",()=>SetViewScale(4),media.Width>0);
        Add("适合窗口    Ctrl+0",()=>SetViewScale(0),media.Width>0);
        Add("清除缩放效果",()=>TrackChange(()=>{zooms.Clear();Zoom.Value=1;RefreshSpans();}),media.Width>0);
        Add("撤销上次剪切",()=>TrackChange(()=>{cuts.RemoveAt(cuts.Count-1);RefreshSpans();}),cuts.Count>0);
        menu.Items.Add(new Separator());
        Add("打开所在文件夹",OpenMediaFolder,file!="");
        Add("文件属性    Alt+Enter",FileDetails,file!="");
        Add("快捷键帮助    F1",ShortcutHelp);
        return menu;
    }
    void FileDetails()=>ShowReference(false);
    void ShortcutHelp()=>ShowReference(true);
    internal async Task<BitmapSource> CurrentFrame(bool includeMarks=true)=>(await ReadFrame(includeMarks)).Image;
    async Task<(BitmapSource Image,string Id)> ReadFrame(bool includeMarks)
    {
        if(media.Width==0||string.IsNullOrEmpty(file))throw new InvalidOperationException("请先打开视频。");
        Pause();
        if(locating is {IsCompleted:false} move)await move;
        double cursor=Position.Value;
        try{
            var (frame,time,id)=await SourceFrame(cursor,frameLife.Token);
            var visual=new DrawingVisual();
            foreach(var l in layers)l.Item.Visibility=time>=l.Start&&time<l.End?Visibility.Visible:Visibility.Hidden;
            Ink.UpdateLayout();
            var r=new Rect(0,0,media.Width,media.Height);
            using(var dc=visual.RenderOpen()){dc.DrawImage(frame,r);if(includeMarks)dc.DrawRectangle(new VisualBrush(Ink){Stretch=Stretch.Fill},null,r);}
            var bitmap=new RenderTargetBitmap(media.Width,media.Height,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);bitmap.Freeze();return (bitmap,id);
        }finally{UpdateTime();}
    }
    Action<BitmapSource> CopyFrameTo=frame=>Clipboard.SetDataObject(ClipboardBitmap.Pack(frame),true);
    async void Snapshot(object sender,RoutedEventArgs e)=>await DeliverFrame(((Button)sender).Tag as string=="copy");
    async Task DeliverFrame(bool copy)
    {
        try{
            if(rendering!=null||loading)return;
            var (image,id)=await ReadFrame(true);
            if(copy){CopyFrameTo(image);Info.Text="已复制当前帧和标注。";return;}
            string proposed=Path.GetFileNameWithoutExtension(file)+"_帧"+id;
            if(Studio.ExportFrame!=null){
                if(Studio.ExportFrame(this,image,proposed) is {} saved)Info.Text="已保存画面    "+saved;
                return;
            }
            var dialog=new SaveFileDialog{Filter="PNG|*.png|JPEG|*.jpg|BMP|*.bmp",DefaultExt=".png",FileName=proposed};
            if(dialog.ShowDialog(this)!=true)return;
            BitmapEncoder enc=dialog.FilterIndex switch{2=>new JpegBitmapEncoder{QualityLevel=96},3=>new BmpBitmapEncoder(),_=>new PngBitmapEncoder()};
            enc.Frames.Add(BitmapFrame.Create(image));var tmp=TemporaryOutput(dialog.FileName);
            try{using(var fs=File.Create(tmp))enc.Save(fs);File.Move(tmp,dialog.FileName,true);}finally{if(File.Exists(tmp))File.Delete(tmp);}
            Info.Text="已保存画面    "+dialog.FileName;
        }catch(Exception ex){Info.Text=ex.GetBaseException().Message;}
    }
    async void PreviewFilm(object sender,RoutedEventArgs e)
    {
        if(rendering!=null||loading||file=="")return;
        Pause();
        string dir=Path.Combine(Path.GetTempPath(),"PrismMovie-"+Guid.NewGuid().ToString("N"));
        try{
            Directory.CreateDirectory(dir);
            rendering=new();ExportButton.Content="取消预览";PreviewButton.IsEnabled=Settings.IsEnabled=OpenButton.IsEnabled=SaveButton.IsEnabled=false;
            bool audio=Format.SelectedIndex>2;
            var ext=audio?"m4a":"mp4";var output=Path.Combine(dir,"preview."+ext);
            var edit=MakeEdit(dir,output);
            if(Format.SelectedIndex==2)edit=edit with{Mute=true};
            double duration=Parts(edit,media,!audio).Sum(s=>s.Length);
            Info.Text="正在准备预览…";
            await Render(edit,media,t=>Info.Text=$"准备成片预览    {Math.Clamp(t/duration,0,.999):P0}",rendering.Token);
            if(!IsLoaded)return;
            ShowMovie(output,duration,audio);
            Info.Text="已预览剪辑、标题和音轨。导出时使用所选文件格式。";
        }catch(OperationCanceledException){Info.Text="预览已取消。";}
        catch(Exception ex){Info.Text=ex.GetBaseException().Message;}
        finally{
            rendering?.Dispose();rendering=null;
            PreviewButton.IsEnabled=Settings.IsEnabled=OpenButton.IsEnabled=SaveButton.IsEnabled=true;ExportButton.Content="导出";
            try{if(Directory.Exists(dir)){foreach(var f in Directory.GetFiles(dir))File.Delete(f);Directory.Delete(dir,false);}}catch{}
        }
    }
    void ShowMovie(string path,double duration,bool audio)
    {
        var dlg=new Window{Owner=this,Title="剪辑预览  ·  "+MovieTools.Clock(duration),WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=Brushes.Black,Width=Math.Min(940,SystemParameters.WorkArea.Width),Height=audio?166:Math.Min(630,SystemParameters.WorkArea.Height)};
        var player=new MediaElement{LoadedBehavior=MediaState.Manual,ScrubbingEnabled=true,Stretch=Stretch.Uniform,
            Volume=MonitorGain.Value,IsMuted=Player.IsMuted};
        var controls=new DockPanel{Background=Brushes.White};
        var play=new Button{Content="暂停",Padding=new Thickness(16,7,16,7),Margin=new Thickness(9)};
        var seekTo=new Slider{Maximum=duration,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(9)};
        var time=new TextBlock{Text=MovieTools.Clock(0),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6)};
        var vol=new Slider{Minimum=0,Maximum=1,Value=player.IsMuted?0:player.Volume,Width=95,Margin=new Thickness(9),VerticalAlignment=VerticalAlignment.Center};
        vol.ValueChanged+=(_,_)=>{player.IsMuted=false;player.Volume=vol.Value;};
        DockPanel.SetDock(play,Dock.Left);DockPanel.SetDock(vol,Dock.Right);DockPanel.SetDock(time,Dock.Right);
        controls.Children.Add(play);controls.Children.Add(vol);controls.Children.Add(time);controls.Children.Add(seekTo);
        var host=new DockPanel();DockPanel.SetDock(controls,Dock.Bottom);host.Children.Add(controls);host.Children.Add(player);dlg.Content=host;
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(75)};
        bool sync=false,on=true;
        timer.Tick+=(_,_)=>{if(seekTo.IsMouseCaptureWithin)return;sync=true;seekTo.Value=player.Position.TotalSeconds;sync=false;};
        seekTo.ValueChanged+=(_,_)=>{if(!sync)player.Position=TimeSpan.FromSeconds(seekTo.Value);time.Text=MovieTools.Clock(seekTo.Value);};
        play.Click+=(_,_)=>{if(on)player.Pause();else{if(player.Position.TotalSeconds>=duration-.08)player.Position=TimeSpan.Zero;player.Play();}on=!on;play.Content=on?"暂停":"播放";};
        player.MediaEnded+=(_,_)=>{on=false;play.Content="重播";player.Stop();};
        player.MediaFailed+=(_,_)=>{dlg.Title="系统媒体播放器未能播放该文件";};
        dlg.Loaded+=(_,_)=>{player.Source=new Uri(path);player.Play();timer.Start();};
        dlg.Closed+=(_,_)=>{timer.Stop();player.Close();};
        dlg.ShowDialog();
    }
}
