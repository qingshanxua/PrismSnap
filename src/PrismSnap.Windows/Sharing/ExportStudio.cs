using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static PrismSnap.Kit;
namespace PrismSnap;

internal sealed record ExportResult(byte[] Bytes,string Type,CodecOptions Options,BitmapSource Preview);

internal sealed partial class ExportStudio : Window
{
    readonly BitmapSource image;
    readonly Preferences prefs;
    readonly string suggested;
    readonly bool chooseOnly;
    readonly Image before=new(){Stretch=Stretch.Fill},after=new(){Stretch=Stretch.Fill};
    readonly ScrollViewer left=new(),right=new();
    readonly StackPanel controls=Col();
    readonly TextBlock label=T("正在编码…",13,Muted),scale=T("100%",13,Teal,true),size=T("原始图像",13,Ink,true);
    readonly TextBlock feedback=T("",12,"#B24736");
    readonly ComboBox format=new(){ItemsSource=ImageCodec.Types.Select(x=>x.ToUpperInvariant()).ToArray(),Width=114};
    readonly Button submit;
    readonly CheckBox remember=new(){Content="记住当前格式的设置",IsChecked=true};
    readonly Grid compare=new();
    readonly Dictionary<string,CodecOptions> draft=new();
    readonly SemaphoreSlim serializer=new(1);
    int serial;
    bool adjusting,changing,fit=true,closed,retainEdits;
    double zoom=1;
    string ext="";
    internal ExportResult? Result;
    internal string? Saved;
    internal string? ProtectPath;
    internal Func<SaveFileDialog,bool>? ChoosePath {get;set;}
    readonly Artboard? editable;
    internal Task Pending {get;private set;}=Task.CompletedTask;
    internal ExportStudio(Window? parent,Preferences p,BitmapSource pixels,string type,string name,bool forAttachment=false,string? sourcePath=null,Artboard? layers=null)
    {
        image=Images.ForWorker(pixels);prefs=p;suggested=name;chooseOnly=forAttachment;
        editable=forAttachment?null:layers;
        if(CaptureFile.Supports(sourcePath)||Images.CameraSource(sourcePath))ProtectPath=sourcePath;
        Title="文件格式与预览   ·   棱镜截图";Icon=App.Mark;Background=B("#F4F7F9");FontFamily=new("Segoe UI, Microsoft YaHei UI");FontSize=13;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        if(parent?.IsVisible==true){Owner=parent;WindowStartupLocation=WindowStartupLocation.CenterOwner;}
        Width=Math.Min(1170,SystemParameters.WorkArea.Width);Height=Math.Min(738,SystemParameters.WorkArea.Height);
        MinWidth=Math.Min(782,Width);MinHeight=Math.Min(524,Height);
        if(App.Testing){Opacity=0;ShowInTaskbar=false;ShowActivated=false;}
        var root=new DockPanel{Margin=new Thickness(18,15,18,15)};Content=root;
        void DockTo(UIElement element,Dock direction){DockPanel.SetDock(element,direction);root.Children.Add(element);}
        submit=Btn(forAttachment?"使用此格式":"保存文件…",Confirm,"primary");submit.IsEnabled=false;
        var footer=new DockPanel{Margin=new Thickness(0,13,0,0)};
        var buttons=Row(Btn("取消",Close),submit.Space(8));DockPanel.SetDock(buttons,Dock.Right);footer.Children.Add(buttons);
        feedback.TextWrapping=TextWrapping.Wrap;feedback.VerticalAlignment=VerticalAlignment.Center;
        footer.Children.Add(feedback);DockTo(footer,Dock.Bottom);
        var head=new DockPanel{Margin=new Thickness(0,0,0,14)};
        var zooms=Row(Btn("适合",()=>SetZoom(1,true)),Btn("1 : 1",()=>SetZoom(1)),Btn("−",()=>SetZoom(zoom/1.25)),scale.Space(6,0,6),Btn("＋",()=>SetZoom(zoom*1.25)),
            Rule(),Btn("全屏",ToggleFull));
        DockPanel.SetDock(zooms,Dock.Right);head.Children.Add(zooms);
        head.Children.Add(Row(T("导出预览",20,Ink,true),T($"{image.PixelWidth} × {image.PixelHeight} px",13,Muted).Space(15)));
        DockTo(head,Dock.Top);
        var settings=Col(Row(T("输出格式",14,Ink,true).Space(0,0,32),format),controls.Space(0,12),remember.Space(0,15),
            Btn("恢复格式默认值",()=>{draft.Remove(ext);LoadFields(true);}).Space(0,6));
        var sidebar=Box(new ScrollViewer{Content=settings,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},"White",11,15);
        sidebar.Width=281;sidebar.Margin=new Thickness(13,0,0,0);DockTo(sidebar,Dock.Right);
        var hold=Btn("按住叠加比较",()=>{},"flat","按住可在左侧显示压缩后的图像，松手还原");
        hold.PreviewMouseLeftButtonDown+=(_,_)=>{if(Result!=null){StopPlaying();Compare(true);}};
        hold.PreviewMouseLeftButtonUp+=(_,_)=>Compare(false);
        hold.LostMouseCapture+=(_,_)=>Compare(false);
        var legend=new DockPanel{Margin=new Thickness(0,9,0,0)};
        DockPanel.SetDock(hold,Dock.Right);legend.Children.Add(hold);
        legend.Children.Add(T("滚轮缩放  ·  数字键 1–9"+(prefs.AltPeek?"  ·  按住 Alt 临时透视":""),12,Muted));DockTo(legend,Dock.Bottom);
        before.Source=image;after.Source=image;
        if(sourcePath!=null&&File.Exists(sourcePath)){
            var q=Estimate(sourcePath);
            size.Text="原图    "+Amount(new FileInfo(sourcePath).Length)+(q>0?$"    估计质量 {q}":"");
            if(Path.GetExtension(sourcePath).ToLowerInvariant() is ".gif" or ".webp"){
                sourceFile=sourcePath;zooms.Children.Insert(0,play=Btn("播放原图",Play));
                play.ToolTip="空格播放或暂停，左右键查看相邻帧。仅导出编辑画布的当前帧。";
            }
        }
        else size.Text="未压缩像素    "+Amount((long)image.PixelWidth*image.PixelHeight*4);
        compare.ColumnDefinitions.Add(new());compare.ColumnDefinitions.Add(new());
        void Panel(ScrollViewer scroll,Image picture,TextBlock info,int index)
        {
            scroll.Content=picture;scroll.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;scroll.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            scroll.HorizontalContentAlignment=HorizontalAlignment.Center;scroll.VerticalContentAlignment=VerticalAlignment.Center;
            scroll.Background=B("#E8EEF2");scroll.PanningMode=PanningMode.Both;
            scroll.PreviewMouseWheel+=(_,e)=>{
                e.Handled=WheelZoom(scroll,picture,e.Delta,e.GetPosition(picture),e.GetPosition(scroll));
            };
            EnablePanning(scroll,picture);
            var content=new DockPanel();
            var header=Row(T(index==0?"保存前":"保存后",13,Teal,true),info.Space(12));header.Margin=new Thickness(3,1,0,10);
            DockPanel.SetDock(header,Dock.Top);content.Children.Add(header);content.Children.Add(scroll);
            var border=Box(content,"White",10,11);border.Margin=new Thickness(index==0?0:5,0,index==0?5:0,0);Grid.SetColumn(border,index);compare.Children.Add(border);
        }
        Panel(left,before,size,0);Panel(right,after,label,1);
        void Sync(ScrollViewer a,ScrollViewer b)
        {
            if(adjusting||Math.Abs(a.HorizontalOffset-b.HorizontalOffset)+Math.Abs(a.VerticalOffset-b.VerticalOffset)<.1)return;
            adjusting=true;b.ScrollToHorizontalOffset(a.HorizontalOffset);b.ScrollToVerticalOffset(a.VerticalOffset);adjusting=false;
        }
        left.ScrollChanged+=(_,e)=>{if(e.HorizontalChange!=0||e.VerticalChange!=0)Sync(left,right);};
        right.ScrollChanged+=(_,e)=>{if(e.HorizontalChange!=0||e.VerticalChange!=0)Sync(right,left);};
        root.Children.Add(compare);left.SizeChanged+=(_,_)=>{if(fit)SetZoom(1,true);};
        format.SelectionChanged+=(_,_)=>{
            ext=ImageCodec.Types[format.SelectedIndex];LoadFields(false);
        };
        format.SelectedIndex=Math.Max(0,Array.IndexOf(ImageCodec.Types,ImageCodec.Extension(type)));
        PreviewKeyDown+=(_,e)=>{
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if (ExportKey(key,Keyboard.Modifiers,Keyboard.FocusedElement,e.IsRepeat)) e.Handled = true;
        };
        PreviewKeyUp+=(_,e)=>{
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if(key is Key.LeftAlt or Key.RightAlt)EndPeek();
        };
        Deactivated+=(_,_)=>{EndPeek();StopPlaying();before.Source=image;};
        Closed+=(_,_)=>{closed=true;serial++;StopPlaying();};Loaded+=(_,_)=>SetZoom(1,true);
    }
    double? priorOpacity;
    void EndPeek()
    {
        if(priorOpacity is {} saved){Opacity=saved;priorOpacity=null;}
    }
    void SetZoom(double factor,bool useFit=false)
    {
        fit=useFit;
        if(fit)factor=Math.Min(1,Math.Min((left.ActualWidth-10)/image.PixelWidth,(left.ActualHeight-10)/image.PixelHeight));
        zoom=Math.Clamp(factor,.001,16);
        before.Width=after.Width=image.PixelWidth*zoom;before.Height=after.Height=image.PixelHeight*zoom;
        scale.Text=zoom.ToString("P0");
        RenderOptions.SetBitmapScalingMode(before,zoom>=2?BitmapScalingMode.NearestNeighbor:BitmapScalingMode.HighQuality);
        RenderOptions.SetBitmapScalingMode(after,RenderOptions.GetBitmapScalingMode(before));
    }
    void ToggleFull()
    {
        bool on=WindowStyle==WindowStyle.None;
        if(!on){priorState=WindowState;priorStyle=WindowStyle;}
        WindowState=WindowState.Normal;WindowStyle=on?priorStyle:WindowStyle.None;
        WindowState=on?priorState:WindowState.Maximized;
    }
    public static string Amount(long bytes)=>bytes>=1048576?$"{bytes/1048576d:0.##} MB":bytes>=1024?$"{bytes/1024d:0.#} KB":bytes+" B";
    void LoadFields(bool reset)
    {
        changing=true;controls.Children.Clear();
        var cfg=!reset?draft.GetValueOrDefault(ext)??prefs.SettingsFor(ext):new CodecOptions(Colors:ext=="gif"?256:0,Quality:ext=="pdf"?100:95);
        draft[ext]=cfg;
        void Update(CodecOptions next){if(changing)return;draft[ext]=cfg=next;Queue();}
        void Check(string title,bool on,Func<bool,CodecOptions> set)
        {
            var flag=new CheckBox{Content=title,IsChecked=on,Margin=new Thickness(0,6,0,6),VerticalContentAlignment=VerticalAlignment.Center};
            flag.Click+=(_,_)=>Update(set(flag.IsChecked==true));controls.Children.Add(flag);
        }
        void Select(string title,string[] options,int selected,Func<int,CodecOptions> set)
        {
            var box=new ComboBox{ItemsSource=options,SelectedIndex=Math.Clamp(selected,0,options.Length-1),MinHeight=30};
            box.SelectionChanged+=(_,_)=>{if(box.SelectedIndex>=0)Update(set(box.SelectedIndex));};
            controls.Children.Add(T(title,12,Muted).Space(0,6,0,5));controls.Children.Add(box.Space(0,0,2,6));
        }
        void Slider(string title,int val,int min,int max,Func<int,CodecOptions> set)
        {
            var text=T(val.ToString(),13,Teal,true);var bar=new Slider{Minimum=min,Maximum=max,Value=val,TickFrequency=1,IsSnapToTickEnabled=true,Width=151};
            bar.ValueChanged+=(_,_)=>{int x=(int)Math.Round(bar.Value);text.Text=x.ToString();Update(set(x));};
            controls.Children.Add(T(title,12,Muted).Space(0,5,0,5));controls.Children.Add(Row(bar,text.Space(12)).Space(0,0,0,5));
        }
        if(ext is "jpg" or "webp" or "avif" or "jxl" or "jp2" or "pdf" or "tif")Slider(ext=="pdf"?"图像质量（100 为无损）":"质量",cfg.Quality,1,100,x=>cfg with{Quality=x});
        if(ext is "png" or "gif" or "bmp" or "tif" or "pcx"){
            int[] n={0,2,4,8,16,32,64,128,256};
            Select("颜色数",new[]{"原始颜色","黑白","4","8","16","32","64","128","256"},Array.IndexOf(n,cfg.Colors),i=>cfg with{Colors=n[i]});
            Select("调色板抖动",new[]{"关闭","Floyd–Steinberg","Riemersma"},cfg.Dither,i=>cfg with{Dither=i});
        }
        if(ext=="jpg"){
            Select("颜色采样",new[]{"4:4:4   保留色彩细节","4:2:2   水平采样","4:2:0   减小体积"},cfg.Sampling,i=>cfg with{Sampling=i});
            Select("离散余弦变换",new[]{"精确整数","快速整数","浮点"},cfg.Dct,i=>cfg with{Dct=i});
            Slider("平滑强度",cfg.Smoothing,0,100,x=>cfg with{Smoothing=x});
            Check("渐进式 JPEG",cfg.Progressive,x=>cfg with{Progressive=x});
            Check("优化霍夫曼表",cfg.Huffman,x=>cfg with{Huffman=x});
        }
        if(ext=="png"){
            Slider("压缩级别",cfg.Compression,0,9,x=>cfg with{Compression=x});
            Select("行过滤器",new[]{"无","Sub","Up","Average","Paeth","自动"},cfg.Filter,i=>cfg with{Filter=i});
        }
        if(ext=="webp"){
            Check("无损压缩",cfg.Lossless,x=>cfg with{Lossless=x});
            Check("增强 YUV 色彩转换",cfg.SharpYuv,x=>cfg with{SharpYuv=x});
        }
        if(ext is "tif" or "bmp" or "png" or "jpg")
            Select("光度 / 颜色模式",new[]{"自动","24 位真彩色","灰度","黑白"},cfg.Photometric,i=>cfg with{Photometric=i,Gray=i==2});
        if(ext=="tif")Select("TIFF 压缩",new[]{"LZW","ZIP","不压缩","CCITT G3 · 黑白","CCITT G4 · 黑白","JPEG"},cfg.Tiff,x=>cfg with{Tiff=x});
        if(ext is "png" or "gif")Check("隔行扫描",cfg.Interlace,x=>cfg with{Interlace=x});
        if(ext is "fsc" or "fscx"){
            if(editable!=null){
                var keep=Desk.EditingChoice(editable.HasMarks);
                if(reset)retainEdits=false;
                keep.IsChecked=retainEdits;
                keep.Click+=(_,_)=>{retainEdits=keep.IsChecked==true;Queue();};
                controls.Children.Add(keep.Space(0,6,0,6));
            }
            var info=T(editable==null?"实验格式，仅保存合并的图片。":"实验格式，保留原始底图。特殊样式将转为可移动的图片层。",12,Muted);
            info.TextWrapping=TextWrapping.Wrap;controls.Children.Add(info.Space(0,4,0,12));
        }
        if(ext is not ("tif" or "bmp" or "png" or "jpg" or "fsc" or "fscx"))Check("灰度输出",cfg.Gray,x=>cfg with{Gray=x});
        if(!chooseOnly)Check("覆盖时保留原文件修改时间",cfg.KeepTime,x=>cfg with{KeepTime=x});
        if(ext=="ico")controls.Children.Add(T("图标最大边长 256 像素",12,Muted).Space(0,6));
        changing=false;Queue();
    }
    void Queue()
    {
        submit.IsEnabled=false;Result=null;label.Text="正在编码…";feedback.Text="";
        Pending=Rebuild(++serial,ext,draft[ext]);
    }
    async Task Rebuild(int id,string type,CodecOptions config)
    {
        await Task.Delay(App.Testing?1:180);
        if(id!=serial||closed)return;
        await serializer.WaitAsync();
        try{
            if(id!=serial||closed)return;
            var project=type is "fsc" or "fscx"?editable?.Exchange(retainEdits):null;
            var data=await Task.Run(()=>project?.Bytes()??ImageCodec.Encode(image,type,config));
            if(id!=serial||closed)return;
            BitmapSource preview;
            if(type=="pdf"){
                string path=Path.Combine(Path.GetTempPath(),"prism-preview-"+Guid.NewGuid().ToString("N")+".pdf");
                try{await File.WriteAllBytesAsync(path,data);preview=(await PageIO.Read(path)).First();}
                finally{if(File.Exists(path))File.Delete(path);}
            }else if(project!=null)preview=Images.ForWorker(ImageCodec.Decode(data,type));
            else preview=await Task.Run(()=>Images.ForWorker(ImageCodec.Decode(data,type)));
            if(id!=serial||closed)return;
            after.Source=preview;label.Text=type.ToUpperInvariant()+"   "+Amount(data.Length);
            Result=new(data,type,config,preview);submit.IsEnabled=true;
        }catch(Exception ex){if(id==serial){label.Text="编码失败";feedback.Foreground=Brushes.Firebrick;feedback.Text=App.Testing?ex.ToString():ex.GetBaseException().Message;}}
        finally{serializer.Release();}
    }
    internal async Task<ExportResult> Inspect(string type)
    {
        format.SelectedIndex=Array.IndexOf(ImageCodec.Types,type);await Pending;
        return Result??throw new InvalidDataException(feedback.Text);
    }
    void Confirm()
    {
        if(Result is not {} result)return;
        try{
            if(!chooseOnly){
                var d=new SaveFileDialog{InitialDirectory=Path.GetDirectoryName(suggested),FileName=Path.GetFileNameWithoutExtension(suggested)+"."+ext,
                    Filter=ext.ToUpperInvariant()+"|*."+ext,DefaultExt="."+ext,OverwritePrompt=true};
                if(!(ChoosePath?.Invoke(d)??(d.ShowDialog(this)==true)))return;
                if(ImageCodec.Extension(Path.GetExtension(d.FileName))!=ext)throw new ArgumentException("请使用当前格式的文件扩展名。");
                if(ProtectPath!=null&&Path.GetFullPath(ProtectPath).Equals(Path.GetFullPath(d.FileName),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("请使用新文件名保留原件。");
                ImageCodec.Write(d.FileName,result.Bytes,result.Options.KeepTime);Saved=d.FileName;
            }
            if(remember.IsChecked==true){prefs.EncodingPresets[ext]=result.Options;prefs.Save();}
            DialogResult=true;
        }catch(Exception ex){feedback.Text=ex.GetBaseException().Message;}
    }
}