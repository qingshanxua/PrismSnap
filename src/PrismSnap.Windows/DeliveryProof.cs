using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading.Tasks;
namespace PrismSnap;

public partial class Artboard
{
    internal void SetProofArea(Rect box)
    {
        if(!App.Testing)throw new InvalidOperationException();
        PickTool("selectrect");SetArea(box);
    }
}
internal sealed partial class Desk
{
    internal async Task VerifyDelivery(string dir,Action<Window,string,int,int> view,BitmapSource words)
    {
        if(!App.Testing)throw new InvalidOperationException();
        dir=Directory.CreateDirectory(Path.Combine(dir,"delivery")).FullName;
        using var log=new StreamWriter(Path.Combine(dir,"delivery.tsv")){AutoFlush=true};
        void Check(string name,bool ok,string note)
        {
            log.WriteLine($"out.{name}\t{(ok?"PASS":"FAIL")}\t{note}");
            if(!ok)throw new InvalidDataException(name+" "+note);
        }
        static IEnumerable<T> Find<T>(DependencyObject d)
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(d);i++){
                var item=VisualTreeHelper.GetChild(d,i);
                if(item is T c)yield return c;
                foreach(var child in Find<T>(item))yield return child;
            }
        }
        static void Press(Button? b){
            if(b==null||!b.IsEnabled)throw new InvalidDataException("按钮不可用");
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
        }
        void Choose(MenuItem menu,string label){
            var item=menu.Items.OfType<MenuItem>().Single(x=>x.Header as string==label);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,item));
        }
        void DialogTest(Action run,Action<Window> use)
        {
            var opened=Application.Current.Windows.OfType<Window>().ToHashSet();
            Exception? problem=null;
            bool found=false;
            var pending=Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                Window? item=null;
                try{
                    item=Application.Current.Windows.OfType<Window>().Single(w=>w.IsVisible&&!opened.Contains(w));
                    found=true;item.UpdateLayout();use(item);
                }catch(Exception ex){problem=ex;}
                finally{if(item?.IsVisible==true)item.Close();}
            }));
            run();
            if(!found)pending.Abort();
            if(problem!=null)throw new InvalidDataException(problem.Message,problem);
            if(!found)throw new InvalidDataException("未打开预期窗口");
        }
        bool Same(BitmapSource? a,BitmapSource b)
        {
            if(a==null||a.PixelWidth!=b.PixelWidth||a.PixelHeight!=b.PixelHeight)return false;
            byte[] Read(BitmapSource s){
                var t=new FormatConvertedBitmap(s,PixelFormats.Bgra32,null,0);
                int stride=t.PixelWidth*4;var pixels=new byte[stride*t.PixelHeight];
                t.CopyPixels(pixels,stride,0);return pixels;
            }
            return Read(a).SequenceEqual(Read(b));
        }
        void Click(Window w,string text)=>Press(Find<Button>(w).Single(x=>(x.Content as string)==text));
        var initial=Current;var previous=Docs.ToList();var clipboard=Images.LocalClipboard;var old=P;var sound=app.PlayChime;var oldConfirmed=confirmed;
        try{
            Docs.Clear();
            app.P=new Preferences{Folder=dir,Space="默认工作区",Naming="测试_###",RememberFiles=true,FullTitle=true,Dpi=144,NaturalDpi=false,ConfirmClose=false};
            P.Spaces[P.Space]=dir;app.ApplyProfile();Pick(null);
            var sample=CodecChecks.Fixture();var w=sample.PixelWidth;var h=sample.PixelHeight;
            Images.LocalClipboard=new DataObject();
            await app.OutputTo(sample,"copy");
            Check("copy",Same(Images.Paste(),sample)&&Current==null&&Directory.GetFiles(dir).Length==1,"复制目的地只产生位图，隔离剪贴板 RGB 与透明度逐像素相等");
            app.Start("paste");
            Check("paste",Docs.Count==1&&Same(Current?.Editor.Render(),sample),"从悬浮栏导入剪贴板，打开编辑器新标签");
            var inDesk=Current!;
            await app.OutputTo(sample,"editor");
            Check("editor",Docs.Count==2&&Current!=inDesk&&Same(Current!.Editor.Render(),sample),"指定进入编辑器，没有修改上一张图");
            DialogTest(()=>app.Start("new"),win=>{
                var fields=Find<TextBox>(win).ToList();
                fields.Single(t=>t.Text=="1280").Text="136";fields.Single(t=>t.Text=="720").Text="74";
                fields.Single(t=>t.Text=="96").Text="180";Find<ComboBox>(win).Single(c=>c.Text=="白色").SelectedIndex=0;
                Click(win,"新建");
            });
            var blank=Current!.Editor.Render();
            var color=new byte[4];new FormatConvertedBitmap(blank,PixelFormats.Bgra32,null,0).CopyPixels(new Int32Rect(1,1,1,1),color,4,0);
            Check("new",Docs.Count==3&&blank.PixelWidth==136&&blank.PixelHeight==74&&Math.Abs(blank.DpiX-180)<.1&&color[3]==0,"新建按钮创建 136 × 74 透明画布，分辨率 180 dpi");
            DialogTest(()=>app.Start("new"),win=>Click(win,"从剪贴板导入"));
            Check("import",Docs.Count==4&&Same(Current!.Editor.Render(),sample),"新建对话框内直接从隔离剪贴板导入");
            DialogTest(()=>app.OutputTo(sample,"draw").GetAwaiter().GetResult(),win=>{
                if(win is not DrawingSession s)throw new InvalidOperationException("应当出现完整绘图面板。");
                s.Draft.PasteImage(Images.Draw(44,18,_=>{},Brushes.Red));Click(s,"完成绘图");
            });
            Check("draw",Docs.Count==5&&Current!.Editor.HasMarks&&!Same(Current.Editor.Render(),sample),"绘图目的地打开绘图层，添加图片并提交到当前标签");
            var n=Docs.Count;
            P.AskBeforeOutput=true;
            DialogTest(()=>app.OutputTo(sample,"save").GetAwaiter().GetResult(),win=>{
                view(win,"output-review",696,491);Click(win,"取消");
            });
            Check("veto",P.Recent.Count==0&&Docs.Count==n&&!Directory.EnumerateFiles(dir,"*.png").Any(),"预览取消时不产生文件与任务");
            DialogTest(()=>app.OutputTo(sample,"save").GetAwaiter().GetResult(),win=>Click(win,"打开到编辑器"));
            Check("redirect",P.Recent.Count==0&&Docs.Count==n+1&&Same(Current!.Editor.Render(),sample),"将预览中的保存任务转入编辑器，不额外写入");
            P.Copy=true;P.OpenSavedFolder=true;
            DialogTest(()=>app.OutputTo(sample,"save").GetAwaiter().GetResult(),win=>Click(win,"确认输出"));
            var first=P.Recent.Single();
            Check("auto",Path.GetFileName(first)=="测试_001.png"&&Same(Images.Load(first),sample)&&Same(Images.Paste(),sample)&&app.OpenedFolderInTest==dir,"确认后同时写 PNG、复制图像、记录访问目录并请求打开保存目录");
            app.OpenedFolderInTest=null;app.LastFolder();
            Check("last",app.OpenedFolderInTest==dir&&P.LastDirectory==dir,"验证资源管理器启动前传入的上次目录，无外部窗口");
            P.AskBeforeOutput=false;P.EditFirst=true;P.AutoProject=true;
            app.OpenedFolderInTest=null;await app.OutputTo(sample,"save");
            Check("wait",Current!.FinishTo=="save"&&done!=null&&P.Recent.Count==1,"先编辑时延迟写文件，显示完成按钮");
            Current!.Editor.PasteImage(Images.Draw(32,26,_=>{},Brushes.Green));var changed=Current.Editor.Render();Press(done);
            var second=P.Recent[0];var backup=Path.ChangeExtension(second,"prism");
            Check("finish",Current.FinishTo==null&&Path.GetFileName(second)=="测试_002.png"&&app.OpenedFolderInTest==dir&&
                Same(Images.Load(second),changed)&&Same(Images.Paste(),changed)&&Same(Artboard.LoadProject(backup).Render(),changed),
                "完成后保存编辑结果，图片、剪贴板与可编辑副本像素一致，目录操作得到保留");
            await app.OutputTo(sample,"copy");var beforeCopy=P.Recent.Count;
            Press(done);
            Check("finishCopy",beforeCopy==P.Recent.Count&&Current!.FinishTo==null&&Same(Images.Paste(),sample),"完成到剪贴板，不额外写入");
            P.EditFirst=false;P.OpenSavedFolder=false;P.AutoSave=true;P.GrayOutput=true;
            await app.OutputTo(sample,"editor");
            var gray=Images.Load(P.Recent.First());
            byte[] rgb=new byte[w*h*3];new FormatConvertedBitmap(gray,PixelFormats.Rgb24,null,0).CopyPixels(rgb,w*3,0);
            Check("gray",rgb.Distinct().Count()>8&&Enumerable.Range(0,w*h).All(j=>rgb[3*j]==rgb[3*j+1]&&rgb[3*j]==rgb[3*j+2])&&
                Same(Current!.Editor.Render(),sample)&&Same(Images.Paste(),sample),"同时保存灰度文件，编辑器和剪贴板保留彩色原稿");
            P.GrayOutput=false;P.AutoSave=false;P.Copy=false;
            P.Heading=new(){Auto=true,HeaderOnly=true,Header="检查 自动标题",Size=12};P.Trim=new(){Auto=true,Shadow=false,Outline=true,Thickness=9};
            await app.OutputTo(sample,"editor");
            var auto=Current!.Editor.Render();
            Check("decor",auto.PixelWidth==w+18&&auto.PixelHeight>h+18,"捕捉结果应用页眉再加边框，校验输出尺寸");
            P.Heading=new();P.Trim=new();
            Pick(inDesk);Current!.Editor.SetProofArea(new Rect(4,6,80,37));
            string area=Path.Combine(dir,"选区.webp");
            SaveAreaTo(area);
            Check("area",Same(Images.Load(area),new CroppedBitmap(sample,new Int32Rect(4,6,80,37)))&&Same(Current!.Editor.Render(),sample),
                "WebP 另存 80 × 37 选区并回读，保留标签的完整原图");
            P.AutoProject=false;
            var unsaved=Docs.Where(d=>d.Dirty&&d.Path==null).Take(3).ToList();Pick(unsaved.Last());
            int count=SaveGroup(unsaved);
            Check("group",count==3&&unsaved.Select(x=>x.Path).Distinct().Count()==3&&unsaved.All(x=>!x.Dirty&&Same(x.Editor.Render(),Images.Load(x.Path!))),"三张新标签批量保存，文件名不同，回读所有图像与标签一致");
            Check("path",Title.StartsWith(Current!.Path!)&&Folder==dir&&P.Spaces[P.Space]==dir,"首存即显示完整路径，记住当前工作区目录");
            P.Recent=new(){first,second,Path.Combine(dir,"missing.png")};
            int start=Docs.Count;
            Choose(app.RecentMenu(),"全部打开");
            Check("recent",Docs.Count==start+2&&Current?.Path==second&&Docs[^2].Path==first,"最近列表全部打开两张在库图片，跳过失效路径");
            Choose(app.RecentMenu(),"清空记录");
            Check("forget",P.Recent.Count==0&&!app.RecentMenu().IsEnabled&&File.Exists(first),"清空隔离配置的记录，不影响图像文件");
            P.RememberFiles=false;app.Remember(second);
            Check("private",P.Recent.Count==0,"停用最近文件后不再添加访问历史");
            P.LastDirectory=Path.Combine(dir,"不存在");app.OpenedFolderInTest=null;
            app.LastFolder();Check("fallback",app.OpenedFolderInTest==dir,"上次目录丢失时回退到默认保存目录");
            DialogTest(()=>app.About(this),win=>{
                view(win,"about",472,248);Click(win,"打开程序目录");Click(win,"关闭");
            });
            Check("about",app.OpenedFolderInTest==Path.GetFullPath(AppContext.BaseDirectory),"关于窗口按钮生成正确目录，测试拦截系统启动");
            var live=Docs.Count;
            P.ConfirmClose=false;bool closed=CloseDoc(Current);
            Check("silent",closed&&Docs.Count==live-1,"关闭未修改的当前标签");
            Check("types",ImageCodec.ExportTypes.Distinct().Count()==17&&ImageCodec.Types.All(k=>FilePattern.Extension(k)==k),"常规保存与另存共用 14 种图像或文档格式、FSC / FSCX 兼容输出和 PRISM 工程");
            var raw=Path.Combine(dir,"active.psd");
            ImageCodec.Save(raw,sample,P);
            Check("psd",Same(Images.Load(raw),sample),"新接入的 PSD 经主存储函数写入后重新载入");
            var stripe=Images.Draw(8,4,dc=>{for(int i=0;i<8;i+=2)dc.DrawRectangle(Brushes.Black,null,new Rect(i,0,1,4));},Brushes.White);
            int[] Column(bool soft){
                var result=Dimensions.Paint(stripe,new Dimensions.DimensionsValue(64,32,150,4,Colors.White,soft),false);
                byte[] row=new byte[64*4];new FormatConvertedBitmap(result,PixelFormats.Bgra32,null,0).CopyPixels(new Int32Rect(0,16,64,1),row,256,0);
                return Enumerable.Range(0,64).Select(x=>(int)row[4*x]).ToArray();
            }
            var hard=Column(false);var smooth=Column(true);
            Check("smooth",hard.Select((v,i)=>v==(i/8%2==0?0:255)).All(b=>b)&&smooth.Count(x=>x>0&&x<255)>24,
                "黑白相间图放大八倍，最近邻逐像素对应原色，开启平滑后过渡灰度点 "+smooth.Count(x=>x>0&&x<255));
            bool again=false;
            var blue=System.Drawing.Color.FromArgb(64,128,255);
            DialogTest(()=>again=app.ShowColor(blue),window=>{
                var sliders=Find<Slider>(window).ToArray();var results=Find<TextBox>(window).Where(f=>f.IsReadOnly).ToArray();
                var fields=Find<TextBox>(window).Where(f=>!f.IsReadOnly).ToArray();
                sliders[0].Value=255;fields[1].Text="0";sliders[2].Value=0;
                Check("adjustColor",fields[0].Text=="255"&&sliders[1].Value==0&&results.Select(f=>f.Text).SequenceEqual(new[]{"#FF0000","rgb(255, 0, 0)","16711680","hsl(0, 100%, 50%)"}),"调滑块和输入分量后检查四种格式同步");
                Click(window,"恢复原色");Check("restoreColor",results[0].Text=="#4080FF"&&sliders[2].Value==255,"恢复原取样颜色");
                Click(window,"重新取色");
            });
            Check("resample",again,"重新取色按钮请求返回屏幕选择");
            DialogTest(()=>again=app.ShowColor(blue),window=>Press(Find<Button>(window).First(b=>b.Content as string=="复制并关闭")));
            Check("copyColor",!again&&Images.TextData()=="#4080FF","使用第一行复制，格式为十六进制");
            P.NaturalDpi=true;await app.OutputTo(sample,"editor",168);
            Check("captureDpi",Math.Abs(Current!.Editor.Render().DpiX-168)<.01,"使用选区所在显示器的 168 DPI 值传入编辑器");
            P.NaturalDpi=false;
            int heard=0;app.PlayChime=()=>heard++;
            P.Chime=true;P.ZoomLoupe=false;P.ThinLines=true;P.ScrollDelay=1;app.ApplyProfile();
            await app.OutputTo(sample,"copy");
            Check("cues",heard==1&&!Snip.Loupe&&Snip.ThinLines&&Snip.ScrollDelay==25,"打开提示音、细参考线，关闭选区镜头，低于下限按 25 毫秒处理");
            P.Chime=false;P.ZoomLoupe=true;P.ThinLines=false;P.ScrollDelay=5030;app.ApplyProfile();
            await app.OutputTo(sample,"copy");
            Check("noCues",heard==1&&Snip.Loupe&&!Snip.ThinLines&&Snip.ScrollDelay==5000,"停用提示音、恢复镜头及参考线，高于上限按 5000 毫秒处理");
            P.ScrollDelay=345;app.ApplyProfile();Check("scroll",Snip.ScrollDelay==345,"应用指定的 345 毫秒等待间隔");
            DataObject Files(params string[] names)=>new(DataFormats.FileDrop,names);
            int before=Docs.Count;P.DropAction=0;
            Check("dropFiles",!app.DockBar.OpenDrop(new DataObject("text"))&&app.DockBar.OpenDrop(Files(first,second))&&Docs.Count==before+2&&Current!.Path==second,"悬浮栏忽略非文件，拖入两张图片按序进入编辑器");
            P.DropAction=1;
            DialogTest(()=>app.DockBar.OpenDrop(Files(first)),window=>{
                Check("dropPreview",window.Title=="全屏预览"&&Find<Image>(window).Any(img=>Same(img.Source as BitmapSource,sample)),"拖入后全屏预览新图片，核对像素");
                Click(window,"退出");
            });
            P.DropAction=2;int tabCount=Docs.Count;
            var other=Application.Current.Windows.OfType<Pinned>().ToArray();
            app.DockBar.OpenDrop(Files(first,backup));
            var pins=Application.Current.Windows.OfType<Pinned>().Except(other).ToList();
            try{Check("dropPin",Docs.Count==tabCount&&pins.Count==2&&pins.Any(p=>Same(p.Snapshot(),sample))&&pins.Any(p=>Same(p.Snapshot(),changed)),"拖入图片与工程后生成两张独立贴图，编辑器标签数不变");}
            finally{foreach(var pic in pins)pic.Close();}
            var baseNames=new List<string>{"A_###","B_###","C_###"};List<string>? updated=null;string? picked=null;
            void Library(){app.TemplateLibrary(this,baseNames,baseNames[0],(items,val)=>{updated=items;picked=val;}).ShowDialog();}
            DialogTest(Library,window=>{Click(window,"移除");Click(window,"取消");});
            Check("catalogAbort",updated==null&&baseNames.Count==3,"删除后取消不修改源列表");
            DialogTest(Library,window=>{
                var field=Find<TextBox>(window).Single();var list=Find<ListBox>(window).Single();
                field.Text="D_###";Click(window,"添加");Click(window,"添加");Click(window,"上移");Click(window,"上移");Click(window,"下移");
                Check("catalogOrder",list.SelectedIndex==2&&list.Items.Count==4&&list.SelectedItem as string=="D_###","添加、去重、上移与下移保持选择");
                field.Text="E_###";Click(window,"替换");list.SelectedIndex=1;Click(window,"移除");list.SelectedIndex=1;window.UpdateLayout();
                view(window,"template-library",475,434);Click(window,"确定");
            });
            Check("catalog",updated?.SequenceEqual(new[]{"A_###","E_###","C_###"})==true&&picked=="E_###","提交修改和当前模板，验证排序与替换后名称");
            Add(words);Current!.Editor.SetProofArea(new Rect(0,94,words.PixelWidth,words.PixelHeight-94));
            var part=Current.Editor.SelectionOrAll();
            P.AutoCopyText=true;await ReadSelection();
            var studio=Application.Current.Windows.OfType<OcrStudio>().Single();
            try{
                var output=studio.Result.Replace(" ","");Check("recognizePart",output.Contains("12345")&&!output.Contains("2026")&&Images.TextData()==studio.Result,
                    "在双行图像中选择第二行，识别窗口只出现该行的数字，自动复制与窗口文字一致");
            }finally{studio.Close();P.AutoCopyText=false;}
            Pinned PinFrom(Action action){
                var currentPins=Application.Current.Windows.OfType<Pinned>().ToList();
                action();return Application.Current.Windows.OfType<Pinned>().Except(currentPins).Single();
            }
            var areaPin=PinFrom(Pin);
            try{Check("pinPart",part.PixelHeight==words.PixelHeight-94&&Same(part,areaPin.Snapshot()),"编辑区贴图只包含所选下半部分，对照像素");}
            finally{areaPin.Close();}
            Images.Copy(sample);var photo=PinFrom(()=>Pinned.PasteNew!());
            try{Check("pastePhoto",Same(photo.Snapshot(),sample),"剪贴板图片直接生成独立贴图，逐像素检查");}
            finally{photo.Close();}
            Images.DeliverText("PrismSnap   12345\n棱镜截图   2026");
            var textPin=PinFrom(()=>Pinned.PasteNew!());
            try{
                var textImage=textPin.Snapshot();var buffer=new byte[textImage.PixelWidth*textImage.PixelHeight*4];
                new FormatConvertedBitmap(textImage,PixelFormats.Bgra32,null,0).CopyPixels(buffer,4*textImage.PixelWidth,0);
                int countInk(int y1,int y2)=>Enumerable.Range(y1*textImage.PixelWidth,(y2-y1)*textImage.PixelWidth).Count(j=>buffer[4*j+2]<175);
                Check("pasteText",buffer.Take(4).All(b=>b==255)&&countInk(0,textImage.PixelHeight/2)>65&&countInk(textImage.PixelHeight/2,textImage.PixelHeight)>65,
                    "中英文两行文本生成白底贴图，分别检查上下两行墨迹");
                Images.Save(Path.Combine(dir,"text-pin.png"),textImage);
            }finally{textPin.Close();}
            P.ConfirmClose=true;Add(sample);int items=Docs.Count;
            CloseAnswer=()=>MessageBoxResult.Cancel;
            Check("cancelExit",!CanExit()&&!CloseDoc(Current)&&Docs.Count==items&&Current!.Dirty,"取消退出与取消关闭当前图片均保留未保存的标签");
            CloseAnswer=()=>MessageBoxResult.No;
            Check("discard",CloseDoc(Current)&&Docs.Count==items-1&&CanExit(),"选择放弃修改后仅关闭选中标签，再允许退出");
            confirmed=oldConfirmed;CloseAnswer=null;
            bool quit=false;var bar=app.DockBar;
            P.BarAction="tray";bar.Opacity=0;bar.Show();bar.CloseBar(()=>quit=true);
            Check("hideBar",!bar.IsVisible&&!quit,"隐藏到托盘的关闭动作不请求退出");
            P.BarAction="quit";bar.CloseBar(()=>quit=true);Check("quitBar",quit,"选择退出后请求程序退出，测试中拦截关闭整个进程的动作");
            int idx=0;bool all=true;
            foreach(var delay in new[]{0,1,2,3,4,5,6,7,8,9,10,15,30}){
                var option=(MenuItem)app.DelayItems()[idx++];option.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,option));
                all&=P.Delay==delay&&((MenuItem)app.DelayItems()[idx-1]).IsChecked;
            }
            Check("delays",all,"依次选择全部 13 个延迟档位，菜单勾选状态和设置一致");
            P.ResetDelay=true;P.CountdownVisible=true;int ticks=0;
            bool capture=await app.DelayBeforeCapture(()=>++ticks>2);
            Check("abortDelay",!capture&&ticks==3&&P.Delay==30,"第三次检查取消信号时停止，保留下次捕捉的延迟");
            P.Delay=1;var watch=System.Diagnostics.Stopwatch.StartNew();
            capture=await app.DelayBeforeCapture(()=>false);
            Check("delayOnce",capture&&P.Delay==0&&watch.ElapsedMilliseconds>=1000,"运行一秒延迟并在成功后清零，耗时 "+watch.ElapsedMilliseconds+" 毫秒");
            P.Delay=1;P.CountdownVisible=false;P.ResetDelay=false;
            capture=await app.DelayBeforeCapture(()=>false);
            Check("delayKeep",capture&&P.Delay==1,"隐藏倒计时并关闭自动清零，延迟继续保留");
        }
        finally{
            app.PlayChime=sound;confirmed=oldConfirmed;CloseAnswer=null;app.P=old;app.ApplyProfile();Images.LocalClipboard=clipboard;Docs.Clear();Docs.AddRange(previous);Pick(initial);app.OpenedFolderInTest=null;
        }
    }
}
