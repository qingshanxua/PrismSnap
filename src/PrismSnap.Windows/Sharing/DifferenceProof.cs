using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static PrismSnap.DialogProof;

namespace PrismSnap;
public partial class Artboard
{
    internal static BitmapSource ReviewChart(){
        var art=new Artboard(SampleImage()){testing=true};
        art.Add(new Mark{Kind="arrow",A=new(526,123),B=new(635,244),Line=5,Ink="#E65545"});
        art.Add(new Mark{Kind="rect",A=new(52,130),B=new(276,205),Line=4,Ink="#E65545"});
        art.Add(Relayout(new Mark{Kind="callout",Text="九月同比  +18.4%",A=new(433,44),Ink="#136F63"}));
        art.Add(Relayout(new Mark{Kind="step",Text="1",A=new(55,127),B=new(55,127)}));
        return art.Render();
    }
}
internal sealed partial class Desk
{
    internal async Task DifferenceProof(string root,Action<Window,string,int,int> view)
    {
        if(!App.Testing)throw new InvalidOperationException();
        string dir=Directory.CreateDirectory(Path.Combine(root,"difference")).FullName;
        string FileAt(string name)=>Path.Combine(dir,name);
        using var log=new StreamWriter(FileAt("comparison.tsv")){AutoFlush=true};
        void Check(string id,bool ok,string detail){
            log.WriteLine($"diff.{id}\t{(ok?"PASS":"FAIL")}\t{detail}");
            if(!ok)throw new InvalidDataException(id+" "+detail);
        }
        BitmapSource Raster(int w,int h,int dpi,Func<int,int,(byte b,byte g,byte r,byte a)> color,PixelFormat? format=null){
            var pixels=new byte[4*w*h];
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                var (b,g,r,a)=color(x,y);int k=4*(y*w+x);
                pixels[k]=b;pixels[k+1]=g;pixels[k+2]=r;pixels[k+3]=a;
            }
            var source=BitmapSource.Create(w,h,dpi,dpi,format??PixelFormats.Bgra32,null,pixels,w*4);
            source.Freeze();return source;
        }
        var l=Raster(257,197,144,(x,y)=>((byte)x,(byte)y,(byte)(x+y),255));
        var r=Raster(273,183,72,(x,y)=>((byte)x,(byte)y,(byte)(x+y),(byte)(255-(x^y)%256)));
        Images.Save(FileAt("alpha-left.png"),l);Images.Save(FileAt("alpha-right.png"),r);
        var compare=new PixelDelta(l,r);
        foreach(int n in new[]{0,1,8,127,254,255}){
            var report=compare.Describe(n);
            var map=compare.Heat(n);
            File.WriteAllText(FileAt("alpha-"+n+".json"),report.Json());
            Images.Save(FileAt("alpha-"+n+".png"),map);
            int extra=257*14+16*183,shared=257*183;
            Check("threshold."+n,report.Shared==shared&&report.OnlyA==257*14&&report.OnlyB==16*183&&report.Total==shared+extra&&
                report.Histogram.Sum()==shared&&report.Maximum==255&&report.Different==extra+report.Histogram.Skip(n+1).Sum()&&
                report.ChangedArea==new PixelBounds(0,0,273,197)&&!report.Exact&&map.PixelWidth==273&&map.PixelHeight==197,
                $"透明度差、两种 DPI 和互不包含的尺寸。容差 {n}，差异 {report.Different} / {report.Total}");
        }
        Check("inspect",PixelDelta.Inspect(l,2,1)=="#030102FF"&&PixelDelta.Inspect(r,2,1)=="#030102FC"&&
            PixelDelta.Inspect(l,260,15)=="—"&&compare.ErrorAt(2,1)==3&&compare.ErrorAt(7,194)==null,
            "RGBA 读数、单点最大通道差和画布边界");
        var same=new PixelDelta(l,l).Describe(0);
        Check("identical",same.Exact&&same.Different==0&&same.ChangedArea==null&&same.MeanAbsolute==0&&same.RootMeanSquare==0,"完全相同的图片无差异边界");
        var p=Raster(12,10,120,(x,y)=>(0,0,85,85),PixelFormats.Pbgra32);
        var q=Raster(12,10,96,(x,y)=>(0,0,255,85));
        Check("premultiply",new PixelDelta(p,q).Describe(0).Exact,"将预乘透明度转回直通道后再比较");
        var one=Raster(12,10,96,(x,y)=>(0,0,(byte)(x==11&&y==9?248:255),85));
        var edge=new PixelDelta(q,one);var at6=edge.Describe(6);var at7=edge.Describe(7);
        Check("edge",at6.ChangedArea==new PixelBounds(11,9,1,1)&&at6.Different==1&&at7.Different==0&&!at7.Exact&&
            Math.Abs(at7.MeanAbsolute-7d/480)<1e-9,"最右下角单通道相差 7。容差 6 时保留该点，7 时隐藏，仍标记存在误差");
        bool interrupted=false;
        try{_=new PixelDelta(l,r,new CancellationToken(true));}catch(OperationCanceledException){interrupted=true;}
        Check("stop",interrupted,"支持在计算前取消");
        bool limit=false;
        try{_=new PixelDelta(Raster(1,9050,96,(x,y)=>(0,0,0,255)),Raster(9050,1,96,(x,y)=>(0,0,0,255)));}catch(InvalidDataException){limit=true;}
        Check("oversize",limit,"两幅长宽极端的窄图不分配超过画布上限的差异图");
        var old=app.P;var choose=TestSaveTarget;var open=TestOpenImages;
        app.P=new Preferences{Folder=dir,ConfirmClose=false,RememberFiles=false};
        string original=FileAt("趋势原图.png"),revision=FileAt("标注版本.png");
        Images.Save(original,Artboard.ShortcutCard());Images.Save(revision,Artboard.ReviewChart());
        var before=File.ReadAllBytes(original);
        void Menu()=>ImageItems().RunItem("像素对比…");
        try{
            await ModalAsync(Menu,async w=>{
                var dlg=(DifferenceView)w;
                Check("empty",dlg.Stats==null&&w.Field<TextBlock>("CompareHint").Text.Contains("A"),"空工作区可直接选择两幅图进行对比");
                TestOpenImages=_=>new[]{original};Press(w.Field<Button>("PickA"));
                TestOpenImages=_=>new[]{revision};Press(w.Field<Button>("PickB"));
                await Until(()=>dlg.Preview!=null,"空窗口选择两张图片超时");
                Check("files",dlg.Stats is {Different:>0}&&Docs.Count==0,"仅从文件对比不建立新标签");
                w.Press("关闭");
            });
            OpenPaths(new[]{original});
            TestOpenImages=_=>new[]{revision};
            await ModalAsync(Menu,async w=>{
                var dlg=(DifferenceView)w;
                Check("first",dlg.Stats==null&&!w.Field<Button>("WriteMap").IsEnabled&&
                    w.Field<TextBlock>("CompareHint").Text.Contains("B"),"单标签提示从 B 右侧选图，未比较前不能导出");
                Press(w.Field<Button>("PickB"));
                await Until(()=>dlg.Preview!=null,"对比第二幅图超时");
                Check("file",dlg.Stats is {Different:>100,OnlyA:0,OnlyB:0}&&Docs.Count==1,"从对比窗口选择另一文件，不新增编辑标签");
                w.Press("关闭");
            });
            OpenPaths(new[]{revision});
            var originalDoc=Current;
            await ModalAsync(Menu,async w=>{
                var dlg=(DifferenceView)w;
                var select=w.Field<ComboBox>("DeltaMode");
                var tol=w.Field<Slider>("DeltaLimit");var split=w.Field<Slider>("DeltaSplit");
                var zoom=w.Field<ComboBox>("DeltaZoom");
                var swap=w.Field<Button>("SwapSources");
                var scroll=w.Field<ScrollViewer>("DeltaViewport");
                await Until(()=>dlg.Preview!=null,"等待差异图");
                split.Value=42;
                Check("wipe",Math.Abs(dlg.Split-403.2)<.001&&split.IsEnabled,"滑动对照分割线位置为原图宽度的 42%");
                w.Record("pixel-compare",view);
                select.SelectedIndex=2;split.Value=72;
                Check("blend",Math.Abs(dlg.Mix-.72)<1e-9&&dlg.Panels.Item1==Visibility.Visible&&dlg.Panels.Item2==Visibility.Visible,
                    "叠图透明度随滑块变化");
                select.SelectedIndex=3;bool a=dlg.Panels.Item1==Visibility.Visible&&dlg.Panels.Item2==Visibility.Hidden;
                select.SelectedIndex=4;
                Check("solo",a&&dlg.Panels.Item1==Visibility.Hidden&&dlg.Panels.Item2==Visibility.Visible,"分别只查看 A 和 B");
                zoom.SelectedIndex=3;
                Check("dpi",Math.Abs(dlg.Scale*VisualTreeHelper.GetDpi(w).DpiScaleX-1)<.001,"实际尺寸按当前显示器的物理像素显示");
                var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,0,120){RoutedEvent=Mouse.PreviewMouseWheelEvent};
                scroll.RaiseEvent(wheel);
                Check("zoom",wheel.Handled&&zoom.SelectedIndex==4,"通过 WPF 滚轮从 100% 放大到 200%");
                zoom.SelectedIndex=0;
                var left=w.Field<ComboBox>("LeftSource");var right=w.Field<ComboBox>("RightSource");
                Press(swap);Press(swap);Press(swap);
                await Until(()=>dlg.Preview!=null,"连续交换超时");
                Check("swap",left.SelectedIndex==1&&right.SelectedIndex==0&&dlg.Stats!.Different>0,"连续交换三次只显示最后一组结果");
                select.SelectedIndex=1;
                foreach(int n in new[]{81,14,194,7})tol.Value=n;
                await Until(()=>dlg.Preview!=null,"容差调节超时");
                Check("map",dlg.Stats?.Tolerance==7&&!split.IsEnabled&&dlg.Panels.Item3==Visibility.Visible,
                    "快速更改四次容差，最后显示容差 7 的差异图");
                w.Record("pixel-heat",view);
                var write=w.Field<Button>("WriteMap");var save=w.Field<Button>("WriteStats");
                TestSaveTarget=_=>false;Press(save);
                Check("cancel",!File.Exists(FileAt("comparison.json")),"取消保存报告没有新增文件");
                TestSaveTarget=d=>{d.FileName=original;return true;};Press(write);
                Check("protect",File.ReadAllBytes(original).SequenceEqual(before)&&w.Field<TextBlock>("DeltaCaption").Text.Contains("其他文件名"),
                    "差异图导出拒绝选择当前对照原件");
                TestSaveTarget=d=>{d.FileName=FileAt(d.FileName);return true;};
                Press(write);Press(save);
                string json=File.ReadAllText(FileAt("comparison.json"));
                var restored=JsonSerializer.Deserialize<PixelReport>(json)!;
                Check("save",restored.Different==dlg.Stats!.Different&&restored.Tolerance==7&&!json.Contains(dir)&&
                    !json.Contains(Path.GetFileName(original))&&Same(Images.Load(FileAt("difference.png")),dlg.Preview!),
                    "另存 JSON 只含统计数据，差异 PNG 重新读取后与预览一致");
                right.SelectedIndex=left.SelectedIndex;
                await Until(()=>dlg.Stats?.Exact==true&&dlg.Preview!=null,"比较相同标签超时");
                Check("self",dlg.Stats!.Different==0&&w.Field<TextBlock>("DeltaCaption").Text.Contains("一致"),"选择相同的标签，重置差异统计");
                w.Press("关闭");
            });
            Check("unchanged",Docs.Count==2&&Docs.All(d=>!d.Dirty)&&Current==originalDoc&&File.ReadAllBytes(original).SequenceEqual(before),
                "比较、切换和保存均不改变编辑器当前文档、修改状态与原件");
        }finally{TestSaveTarget=choose;TestOpenImages=open;app.P=old;}
    }
}
