using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static PrismSnap.MovieTools;
namespace PrismSnap;
public partial class TimelineWindow
{
    async Task CheckReferences(Action<string,bool,string> check)
    {
        var locate=LocateFile;var copy=CopyFrameTo;var export=Studio.ExportFrame;var start=Position.Value;
        try{
            var menu=BuildMovieMenu(new Button(),new RoutedEventArgs());
            void Choose(string name){
                var option=menu.Items.OfType<MenuItem>().Single(x=>(x.Header as string)?.StartsWith(name)==true);
                if(!option.IsEnabled)throw new InvalidOperationException(name);
                option.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }
            string? location=null;
            LocateFile=info=>location=info;Choose("打开所在文件夹");
            check("location",string.Equals(location,Path.GetFullPath(file),StringComparison.OrdinalIgnoreCase),"用 Windows Shell 解析原片标识，再还原完整路径，拦截最终打开窗口的请求");
            bool properties=false,help=false;
            ReferenceOpened=w=>{
                var panel=(DockPanel)w.Content;
                var list=(StackPanel)panel.Children.OfType<ScrollViewer>().Single().Content;
                string[] Texts()=>list.Children.OfType<DockPanel>().SelectMany(row=>row.Children.OfType<TextBlock>().Select(k=>k.Text)).ToArray();
                var texts=Texts();
                if(w.Title=="媒体属性"){
                    var f=new FileInfo(file);
                    properties=new[]{f.Name,$"{f.Length:N0} 字节",MovieTools.Clock(media.Duration),$"{media.Width} × {media.Height}",$"{media.Fps:0.##} fps",f.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss")}.All(texts.Contains);
                }else{
                    var query=panel.Children.OfType<TextBox>().Single();
                    int count=list.Children.Count;
                    bool keys=new[]{"Ctrl+Shift+S","Ctrl+1","Ctrl+G","X","F1","Ctrl+Z","Ctrl+滚轮","T","Delete","Esc"}.All(texts.Contains);
                    query.Text="ctrl+g";bool single=list.Children.Count==1&&Texts().Contains("导出动画 GIF");
                    query.Text="剪切";help=single&&keys&&Texts().Contains("X")&&count==24;
                    query.Text="";panel.Width=482;panel.Height=626;panel.Measure(new Size(482,626));panel.Arrange(new Rect(0,0,482,626));panel.UpdateLayout();
                    var img=new RenderTargetBitmap(526,667,96,96,PixelFormats.Pbgra32);
                    var drawing=new DrawingVisual();
                    using(var dc=drawing.RenderOpen()){
                        dc.DrawRectangle(Brushes.White,null,new Rect(0,0,526,667));
                        dc.DrawRectangle(new VisualBrush(panel),null,new Rect(22,18,482,626));
                    }
                    img.Render(drawing);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(img));
                    using var stream=File.Create("movie-help.png");encoder.Save(stream);
                }
            };
            Choose("文件属性");check("properties",properties,"打开属性窗口并核对原片名称、字节数、时长、分辨率、帧率和修改时间");
            Choose("快捷键帮助");check("help",help,"打开帮助核对 24 条按键说明，并按功能、大小写不同的键名筛选");
            Position.Value=1.375;await Dispatcher.InvokeAsync(()=>UpdateLayout());
            var reference=await CurrentFrame();var plain=await CurrentFrame(false);
            byte[] Read(BitmapSource image){
                var b=new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0);
                var bytes=new byte[b.PixelWidth*b.PixelHeight*4];b.CopyPixels(bytes,b.PixelWidth*4,0);return bytes;
            }
            var target=Read(reference);var clip=new DataObject();
            CopyFrameTo=b=>clip.SetImage(b);await DeliverFrame(true);
            check("copyFrame",clip.ContainsImage()&&target.SequenceEqual(Read(clip.GetImage()))&&!target.SequenceEqual(Read(plain)),"提取有标注的原尺寸画面，复制到隔离的 Windows 位图对象，验证像素和纯视频不同");
            string basename="";var output="composite-frame.png";
            Studio.ExportFrame=(_,b,name)=>{
                basename=name;var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(b));using var stream=File.Create(output);png.Save(stream);return output;
            };
            await DeliverFrame(false);
            using(var source=File.OpenRead(output)){
                var decoded=BitmapFrame.Create(source,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                check("saveFrame",basename==Path.GetFileNameWithoutExtension(file)+"_帧"+Math.Round(Position.Value*media.Fps)&&
                    decoded.PixelWidth==media.Width&&decoded.PixelHeight==media.Height&&Read(decoded).SequenceEqual(target),"存帧入口提交建议帧号及原始分辨率，编码后读回像素与复制结果相同");
            }
        }finally{
            Position.Value=start;Studio.ExportFrame=export;CopyFrameTo=copy;ReferenceOpened=null;LocateFile=locate;
        }
    }
    internal async Task VerifyTrackEditor(string dir)
    {
        void Check(string key,bool ok,string note)
        {
            File.AppendAllText("tracks.tsv",$"track.{key}\t{(ok?"PASS":"FAIL")}\t{note}\n");
            if(!ok)throw new InvalidDataException(key+" "+note);
        }
        bool Eq(double a,double b)=>Math.Abs(a-b)<.00001;
        var project=Collect();
        var initial=SnapshotText();
        Segment Get(Lane k,int i=0)=>ProjectSegments().Single(s=>s.Kind==k&&s.Index==i);
        void Drag(Lane k,int i,Grip g,double delta,bool commit=true,bool snap=true){
            var s=Get(k,i);
            double a=g==Grip.Left?s.A:g==Grip.Right?s.B:(s.A+s.B)/2;
            StartTrack(s,g,a);PreviewTrack(a+delta,snap);FinishTrack(commit);
        }
        try{
            UpdateLayout();UpdateTracks();UpdateLayout();
            await CheckReferences(Check);
            SetViewScale(4);UpdateLayout();
            var dpi=VisualTreeHelper.GetDpi(this);
            Check("pixelView",Math.Abs(ViewportBox.ActualWidth*dpi.DpiScaleX-media.Width)<1&&Math.Abs(ViewportBox.ActualHeight*dpi.DpiScaleY-media.Height)<1&&SnapshotText()==initial,"按系统 DPI 还原一个画面像素对应一个屏幕像素，工程保持不变");
            SetViewScale(9);UpdateLayout();
            Check("magnified",Viewport.ScrollableWidth>0&&Viewport.ScrollableHeight>0&&Math.Abs(ViewportBox.Width*dpi.DpiScaleX-media.Width*8d)<1&&SnapshotText()==initial,"放大预览后可在两个方向平移，保留导出倍率和中心");
            SetViewScale(0);UpdateLayout();
            Check("fit",Viewport.ScrollableWidth==0&&Viewport.ScrollableHeight==0&&SnapshotText()==initial,"图像适应窗口，恢复完整画面");
            beforeZoom=(cx,cy,Zoom.Value);zoomDrag=true;
            from=new(media.Width*.125,media.Height*.25);DragZoom(new(media.Width*.625,media.Height*.75));
            Check("zoomRect",Eq(cx,.375)&&Eq(cy,.5)&&Eq(Zoom.Value,2)&&Eq(Frame.Width,media.Width*.5),"以选区中心和长宽比换算缩放框");
            DragZoom(new(from.X+1,from.Y+1));Check("zoomLimit",Eq(Zoom.Value,20),"极小选区限定为 2000%");
            CancelZoom();Check("cancelZoom",SnapshotText()==initial,"取消框选并还原缩放中心和倍率");
            Speaker(this,new RoutedEventArgs());bool muted=Player.IsMuted;Speaker(this,new RoutedEventArgs());
            MonitorGain.Value=.25;Check("monitor",muted&&!Player.IsMuted&&Eq(Player.Volume,.25)&&SnapshotText()==initial,"预览音量和静音开关不改变成片音轨");MonitorGain.Value=.75;
            Position.Value=2;Stop(this,new RoutedEventArgs());Check("stop",!playing&&Position.Value==0,"停止原片，回到零秒");
            var rect=hitSpans.Single(s=>s.Span.Kind==Lane.Cut&&s.Span.Index==1).Box;
            Check("handles",HitSegment(new(rect.Left+1,rect.Top+7))?.Handle==Grip.Left &&
               HitSegment(new(rect.Right-1,rect.Top+7))?.Handle==Grip.Right &&
               HitSegment(new(rect.Left+rect.Width/2,rect.Top+7))?.Handle==Grip.Body,"色条两端与中部各命中对应的拖动方式");
            Check("rows",hitSpans.Where(s=>s.Span.Kind==Lane.Mark).Select(s=>s.Box.Y).Distinct().Count()==4,"同时在画面内的四个标注可分别点击");
            Check("sourceTime",Enumerable.Range(0,40).All(i=>Eq(TimePoint(XPoint(i*.1)),i*.1)),"40 个坐标反向映射到原片时刻");
            var px=TrackWidth*.375;double anchor=TimePoint(px);ChangeView(3,px);
            Check("scale",Eq(anchor,TimePoint(px))&&Eq(TimeWidth,4d/3),"放大至 3 倍后指针下方时间保持不变");ChangeView(1,0);
            Drag(Lane.Mark,0,Grip.Left,-.25);
            Check("markLeft",Eq(layers[0].Start,.5)&&Eq(layers[0].End,2),"左端提前六帧");
            Drag(Lane.Mark,0,Grip.Right,.5);
            Check("markRight",Eq(layers[0].End,2.5),"右端延后十二帧");
            Drag(Lane.Mark,0,Grip.Body,.333);
            Check("markMove",Eq(layers[0].Start,20d/24)&&Eq(layers[0].End,68d/24),"整体平移 8 帧并保持时长");
            Drag(Lane.Mark,0,Grip.Left,8);
            Check("minFrame",Eq(layers[0].End-layers[0].Start,1d/24),"反向越过端点时至少保留一帧");
            Check("undoMark",UndoTrack()&&UndoTrack()&&UndoTrack()&&UndoTrack()&&initial==SnapshotText(),"连续撤销四次，工程与原始快照逐字节一致");
            Drag(Lane.Cut,0,Grip.Body,3);
            Check("collision",Eq(cuts[0].End,cuts[1].Start)&&Eq(cuts[0].End-cuts[0].Start,.25),"移动剪切段不能穿过相邻剪切段");
            Check("undoCutMove",UndoTrack()&&initial==SnapshotText(),"剪切段移动可撤销");
            Check("cutBoth",AvailableCut(1)==(.5,1)&&AvailableCut(2.25)==(0d,0d)&&AvailableCut(4)==(1.5,0),"左右可用时长避开既有剪切区，片尾可反向剪切");
            Check("cutBackward",CommitDuration(1,.375,true)&&Eq(cuts.Last().Start,.625)&&Eq(cuts.Last().End,1)&&UndoTrack(),"向前剪掉 9 帧并撤销");
            Check("cutForward",CommitDuration(1,1,false)&&Eq(cuts.Last().End,2)&&UndoTrack(),"正向剪到已有区间边界，保留相邻区间");
            Check("cutAbort",!CommitDuration(1,.625,true)&&!CommitDuration(4,.5,false)&&!CommitDuration(.2,.01,true)&&cuts.Count==2,"拒绝剪切穿过其他区间、越过片尾和短于一帧");
            Drag(Lane.Cut,1,Grip.Right,.29,true,false);
            Check("free",Eq(cuts[1].End,2.79),"关闭吸附可进行非整帧拖动");
            Drag(Lane.Cut,1,Grip.Left,-.25);
            Check("cutResize",Eq(cuts[1].Start,1.75)&&Eq(cuts[1].End,2.79),"剪切段的起止点可分别调节");
            RemoveTrack(Get(Lane.Cut,1));
            Check("removeCut",cuts.Count==1&&UndoTrack()&&cuts.Count==2,"撤销剪切并恢复区间");
            Check("cutDuration",AddDuration(3,.5)&&Eq(cuts.Last().End,3.5)&&UndoTrack(),"指定位置和秒数添加剪切段");
            Check("conflict",!AddDuration(2.2,.5)&&cuts.Count==2,"拒绝重叠段并保持工程");
            Drag(Lane.Zoom,1,Grip.Left,-.125);Drag(Lane.Zoom,1,Grip.Right,.25);
            Drag(Lane.Zoom,1,Grip.Body,.25);
            Check("zoom",Eq(zooms[1].Start,1.875)&&Eq(zooms[1].End,3.75)&&Eq(zooms[1].Factor,1.75),"缩放两端、整段移动及保留倍率");
            var changed=SnapshotText();Drag(Lane.Zoom,1,Grip.Body,-2,false);
            Check("escape",SnapshotText()==changed,"取消拖动后工程完全一致");
            RemoveTrack(Get(Lane.Zoom,1));Check("zoomDelete",zooms.Count==1&&UndoTrack()&&changed==SnapshotText(),"缩放段删除与恢复");
            RemoveTrack(Get(Lane.Mark,0));Check("markDelete",layers.Count==3&&Ink.Children.Count==3&&UndoTrack()&&changed==SnapshotText(),"标注和轨道同步删除及恢复");
            Drag(Lane.Draft,0,Grip.Body,.25);
            Check("draft",Eq(Seconds(CardAt),1.5),"标题插入点拖到 1.5 秒");
            StoreCard(this,new RoutedEventArgs());Drag(Lane.Title,0,Grip.Body,-.25);
            Check("title",Eq(slides[0].At,1.25),"标题页入列后仍可调整插入点");
            Drag(Lane.Trim,0,Grip.Left,.375);
            Drag(Lane.Trim,0,Grip.Right,-.5);
            Check("trim",Eq(Seconds(In),.375)&&Eq(Seconds(Out),3.5),"拖动范围两端剪掉开头九帧、末尾十二帧");
            var path=Path.Combine(dir,"轨道调整.psvideo");Collect().Write(path);
            string stored=SnapshotText();Restore(MovieProject.Read(path));
            Check("save",SnapshotText()==stored,"重开工程后轨道、样式和标题无损");
            var outDir=Directory.CreateDirectory("track-composite").FullName;
            var edit=MakeEdit(outDir,Path.Combine(dir,"tracks.mp4"));
            var expected=Parts(edit,media,true).Sum(x=>x.Length);
            var presets=new (int,int)[]{(384,216),(640,360),(96,54),(126,70),(192,108),(288,162),(240,180),(320,240),(480,360),(640,480),(720,480),(800,600),(1280,800),(1920,1080)};
            for(int i=0;i<presets.Length;i++){
                DimensionsPreset.SelectedIndex=i;
                var actual=OutputSize(MakeEdit(outDir,edit.Output),media);
                Check("preset"+i,actual==presets[i],"尺寸方案 "+i+" 实际编码参数 "+actual.Width+" × "+actual.Height);
            }
            DimensionsPreset.SelectedIndex=0;
            for(int i=0;i<6;i++){
                GifPalette.SelectedIndex=i;
                var op=MakeEdit(outDir,edit.Output).Options!;
                Check("palette"+i,op.GifColors==(256>>i),"GIF 调色板上限 "+op.GifColors+" 色");
            }
            GifPalette.SelectedIndex=0;
            Check("intersect",edit.Cuts?.Count==2&&Eq(edit.Cuts[0].Start,.375)&&Eq(cuts[0].Start,.25)&&Eq(expected,71d/24),"导出截取交集，工程仍保留范围外的部分，输出应含 71 帧");
            await MovieTools.Render(edit,media,null,default);
            var result=await Inspect(edit.Output);
            Check("render",result.Sound&&Math.Abs(result.Duration-expected)<.05,"实测导出视频时长 "+result.Duration+" 秒，包含音频");
            InspectSpan(Get(Lane.Cut,0),false);
            Check("inspect",Eq(Seconds(First),.25)&&Eq(Seconds(Second),.5)&&Eq(Position.Value,.25),"双击色条定位选中剪切区间");
            InspectSpan(Get(Lane.Mark,1),false);
            Check("inspectMark",Objects.SelectedIndex==1&&MarkPanel.IsExpanded,"标注双击后右栏显示对应属性");
            Position.Value=1.375;DeletePart.IsExpanded=false;MarkPanel.IsExpanded=false;In.BringIntoView();
            var frame=await CurrentFrame(false);
            Still.Source=frame;Still.Visibility=Visibility.Visible;
            UpdateLayout();
            var body=(FrameworkElement)Content;
            int width=(int)Math.Ceiling(body.ActualWidth+body.Margin.Left+body.Margin.Right);
            int height=(int)Math.Ceiling(body.ActualHeight+body.Margin.Top+body.Margin.Bottom);
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen()){dc.DrawRectangle(Background,null,new Rect(0,0,width,height));dc.DrawRectangle(new VisualBrush(body){Stretch=Stretch.Fill},null,new Rect(body.Margin.Left,body.Margin.Top,body.ActualWidth,body.ActualHeight));}
            var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using(var stream=File.Create("interactive-timeline.png"))png.Save(stream);
            Check("preview",bitmap.PixelWidth>650&&bitmap.PixelHeight>410,"仅渲染合成素材的视频剪辑窗口");
        }
        finally{viewScale=1;viewFrom=0;trackHistory.Clear();Still.Visibility=Visibility.Collapsed;Restore(project);Position.Value=.75;}
    }
}
