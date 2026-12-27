using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using System.Threading;
using static PrismSnap.MovieTools;

namespace PrismSnap;
public partial class TimelineWindow
{
    internal async Task CheckMovieCanvas(string folder,Action<string,bool,string> check,Action<Window,string,int,int> view)
    {
        var pick=Studio.ChooseCanvas;var path=file;
        var original=File.ReadAllBytes(file);
        try{
            // The fixture is a synthetic, silent H.264 stream. No system volume changes.
            Stop(this,new RoutedEventArgs());
            Player.IsMuted=true;
            DialogProof.Press(PlayButton);
            for(int i=0;i<180&&!fallback&&Position.Value<.10;i++)await Task.Delay(24);
            check("playing",!fallback&&playing&&Position.Value>.08,"实际解码合成 MP4，WPF 时钟到 "+N(Position.Value)+" s");
            DialogProof.Press(PlayButton);
            var pause=Position.Value;await Task.Delay(165);
            check("pause",!playing&&Math.Abs(Position.Value-pause)<.01,"经播放按钮暂停，等待后位置保持 "+N(pause));
            Position.Value=.75;StepFrame(1);
            check("seek",Math.Abs(Position.Value-19/24d)<.001,"拖动到第 18 帧，向前单步到第 19 帧");
            Stop(this,new RoutedEventArgs());
            check("stop",!playing&&Position.Value==0,"停止归零");
            var big=new MediaInfo(3840,2160,1,false);
            MediaInfo? got=null;
            DialogProof.Modal(()=>got=MovieDimensions.Choose(this,big),dlg=>{
                var reduce=dlg.Field<RadioButton>("Reduce");var normal=dlg.Field<RadioButton>("Original");
                var list=dlg.Field<ComboBox>("Preset");
                var width=dlg.Field<TextBox>("PixelWidth");var height=dlg.Field<TextBox>("PixelHeight");
                var output=dlg.Field<TextBlock>("Working");
                check("native",normal.IsChecked==true&&!list.IsEnabled&&output.Text=="3840 × 2160","原片尺寸为默认值，自定义控件禁用");
                reduce.IsChecked=true;
                var scales=new[]{"960 × 540","1268 × 712","1920 × 1080","2880 × 1620"};
                for(int i=0;i<4;i++){
                    list.SelectedIndex=i+1;
                    check("scale"+i,output.Text==scales[i],list.SelectedItem+"  "+output.Text);
                }
                for(int i=0;i<MovieDimensions.Standard.Length;i++){
                    list.SelectedIndex=i+5;
                    var (w,h)=MovieDimensions.Standard[i];
                    check("size"+i,output.Text==$"{w} × {h}","标准尺寸  "+output.Text);
                }
                list.SelectedIndex=3;
                width.Text="1280";
                check("lock",list.SelectedIndex==0&&height.Text=="720","修改宽度，锁定 16 比 9");
                height.Text="900";
                check("height",width.Text=="1600","修改高度，宽度自动匹配 1600");
                var accept=App.UiTree(dlg).OfType<Button>().Single(x=>Equals(x.Content,"开始编辑"));
                width.Text="0";bool zero=!accept.IsEnabled;
                width.Text="4000";bool over=!accept.IsEnabled;
                height.Text="abc";bool invalid=!accept.IsEnabled;
                check("reject",zero&&over&&invalid,"拒绝零、超过源尺寸和非数字输入");
                dlg.Field<CheckBox>("Locked").IsChecked=false;
                width.Text="653";height.Text="409";
                check("even",accept.IsEnabled&&output.Text=="652 × 408","自定义输入按偶数像素对齐");
                list.SelectedIndex=3;
                dlg.Record("movie-dimensions",view);
                dlg.Press("取消");
            });
            check("cancel",got==null,"取消尺寸选择");
            var initial=SnapshotText();
            Studio.ChooseCanvas=(owner,source)=>{
                MediaInfo? s=null;
                DialogProof.Modal(()=>s=MovieDimensions.Choose(owner,source),dlg=>dlg.Press("取消"));
                return s;
            };
            await LoadFile(path);
            check("keep",initial==SnapshotText()&&file==path,"取消重新打开后，先前的时间轴与文件保持原状");
            Studio.ChooseCanvas=(owner,source)=>{
                MediaInfo? s=null;
                DialogProof.Modal(()=>s=MovieDimensions.Choose(owner,source),dlg=>{
                    dlg.Field<RadioButton>("Reduce").IsChecked=true;
                    check("limits",dlg.Field<ComboBox>("Preset").Items.OfType<ComboBoxItem>().All(x=>!x.IsEnabled),"小于 480 × 360 的源片禁止放大预设");
                    dlg.Field<ComboBox>("Preset").SelectedIndex=3;
                    dlg.Press("开始编辑");
                });
                return s;
            };
            await LoadFile(path);
            Studio.ChooseCanvas=(_,_)=>throw new Exception("打开既有工程不应重复询问尺寸");
            check("stage",media.Reduced&&Stage.Width==192&&Stage.Height==108&&media.OriginalWidth==384&&media.OriginalHeight==216,"经剪辑加载器选择 50%，编辑区 192 × 108，源尺寸不变");
            var facts=MediaFacts();
            check("facts",facts.Contains(("分辨率","384 × 216"))&&facts.Contains(("编辑尺寸","192 × 108")),"文件属性同时列出原始分辨率和编辑尺寸");
            var bitmap=await CurrentFrame(false);
            check("reducedFrame",bitmap.PixelWidth==192&&bitmap.PixelHeight==108,"送往完整绘图工具的帧已匹配编辑尺寸");
            var words=new MovieMark("text",0,1,24,40,0,0,0xffffffff,16,"设置",new[]{2.0}).Element();
            layers.Add((words,0,1));Ink.Children.Add(words);Position.Value=.25;UpdateTime();UpdateLayout();
            var baseText=Images.Load(Rasterize(Directory.CreateDirectory(Path.Combine(folder,"locale1")).FullName).Single().File);
            var baseTitle=DesignCard(384,216,new Slide("保存","设置",0,1,new CardStyle()));
            string locale=UiLanguage.Current;
            try{
                UiLanguage.Change("en");UpdateLayout();
                var modified=Images.Load(Rasterize(Directory.CreateDirectory(Path.Combine(folder,"locale2")).FullName).Single().File);
                var afterTitle=DesignCard(384,216,new Slide("保存","设置",0,1,new CardStyle()));
                check("content",UiLanguage.Text("设置")!="设置"&&((TextBlock)words).Text=="设置"&&Collect().Marks.Single().Text=="设置"&&
                    DialogProof.Same(baseText,modified)&&DialogProof.Same(baseTitle,afterTitle)&&DialogProof.Bytes(baseText).Any(b=>b!=0),
                    "语言切换后标题卡与绘图层逐像素一致，工程内与按钮同名的自定义文字保持原文");
            }finally{
                UiLanguage.Change(locale);layers.Clear();Ink.Children.Clear();UpdateLayout();
            }
            var mark=new MovieMark("rect",.125,.875,92,30,64,52,0xffff4010,10,"",Array.Empty<double>()).Element();
            layers.Add((mark,.125,.875));Ink.Children.Add(mark);
            zooms.Add(new(.875,1.24,1.6,.7,.55,0));
            Position.Value=.25;UpdateTime();RefreshSpans();RefreshMarks();UpdateLayout();
            var save=Path.Combine(folder,"small.psvideo");
            var p=Collect();p.Write(save);
            check("v3",p.Version==3&&p.Width==384&&p.CanvasWidth==192&&p.Marks.Count==1&&p.Zooms.Count==1,"工程记录源片、画布、独立标注以及局部缩放轨道");
            var bad=Path.Combine(folder,"invalid.psvideo");
            (p with{CanvasWidth=386}).Write(bad);
            bool prevented=false;
            try{MovieProject.Read(bad);}catch(InvalidDataException){prevented=true;}
            check("badCanvas",prevented,"拒绝比原片更大的工程尺寸");
            RememberState();await LoadFile(save);UpdateLayout();
            check("reopen",file==path&&media.Reduced&&media.Width==192&&media.Height==108&&layers.Count==1&&zooms.Count==1&&
                Canvas.GetLeft(layers[0].Item)==92&&layers[0].Start==.125&&layers[0].End==.875&&!HasChanges,"重开工程自动恢复尺寸与两个轨道，保留起止帧和坐标");
            var output=Path.Combine(folder,"small.mp4");
            var edit=MakeEdit(folder,output);
            await MovieTools.Render(edit,media,null,CancellationToken.None);
            var read=await Inspect(output);
            check("smallExport",read.Width==192&&read.Height==108&&Math.Abs(read.Duration-1.25)<.08,"编码后回读 192 × 108，时长 "+N(read.Duration)+" s");
            var png=Path.Combine(folder,"small-frame.png");
            await Run("ffmpeg",new[]{"-loglevel","error","-ss","0.25","-i",output,"-frames:v","1",png});
            var rgba=DialogProof.Bytes(Images.Load(png));
            int count=0;
            for(int y=32;y<80;y++)for(int x=92;x<=94;x++){
                int i=4*(y*192+x);
                if(rgba[i]<65&&rgba[i+1]<100&&rgba[i+1]>18&&rgba[i+2]>200)count++;
            }
            check("align",count>124,"重新解码第 6 帧，左侧橙色标注边线匹配像素 "+count+"/144");
            check("sourceSafe",original.SequenceEqual(File.ReadAllBytes(path)),"剪辑源视频全文件字节一致");
        }finally{Studio.ChooseCanvas=pick;}
    }
}
