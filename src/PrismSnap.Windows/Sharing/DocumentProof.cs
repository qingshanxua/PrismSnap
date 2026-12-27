using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using System.Linq;
using System.Collections.Generic;
namespace PrismSnap;
internal sealed partial class Desk
{
    internal void ProofDocuments(string root,Action<Window,string,int,int> view)
    {
        var dir=Path.Combine(root,"documents");Directory.CreateDirectory(dir);
        using var log=new StreamWriter(Path.Combine(dir,"docs.tsv")){AutoFlush=true};
        void Assert(string key,bool ok,string note){
            log.WriteLine($"doc.{key}\t{(ok?"PASS":"FAIL")}\t{note}");if(!ok)throw new InvalidDataException(note);
        }
        var previous=app.P;
        app.P=new Preferences{ConfirmClose=false,RememberFiles=true,Folder=dir};
        try{
            for(int i=0;i<5;i++)Add(Images.Draw(120+20*i,96,d=>d.DrawRectangle(i%2==0?Brushes.SteelBlue:Brushes.Coral,null,new Rect(0,0,220,96))));
            var pages=Group.ToArray();var center=pages[2];
            Navigate(-2);Assert("home",Current==pages.First(),"跳到首标签");
            Navigate(-1);Assert("prev",Current==pages.Last(),"第一张向前循环");Navigate(1);Assert("next",Current==pages.First(),"最后一张向后循环");
            Navigate(2);Assert("end",Current==pages.Last(),"跳到末标签");
            Pick(center);FullPreview((window,step,scale,details,image,meta)=>{
                Assert("display",image.Source is BitmapSource a&&a.PixelWidth==160,"全屏预览从当前图开始");
                var (swipe,tap,controls)=((Action<Vector,int>,Action,System.Windows.Controls.Border))((FrameworkElement)window.Content).Tag;
                tap();bool hidden=controls.Visibility==Visibility.Collapsed;tap();
                Assert("tap",hidden&&controls.Visibility==Visibility.Visible,"轻触隐藏和恢复全屏预览控制条");
                swipe(new Vector(-100,8),1);bool toRight=((BitmapSource)image.Source).PixelWidth==180;
                swipe(new Vector(120,12),1);Assert("swipe",toRight&&((BitmapSource)image.Source).PixelWidth==160,"向左滑动下一张，向右返回");
                swipe(new Vector(-61,0),1);swipe(new Vector(-130,100),1);swipe(new Vector(-140,0),2);
                Assert("guard",((BitmapSource)image.Source).PixelWidth==160,"短移动、斜向拖动和双指手势不切图");
                double dpi=VisualTreeHelper.GetDpi(image).DpiScaleX;
                scale(1);Assert("actual",Math.Abs(image.Width*dpi-160)<.01&&Math.Abs(image.Height*dpi-96)<.01,"原大查看");
                scale(3);swipe(new Vector(-140,0),1);Assert("zoom",Math.Abs(image.Width*dpi-480)<.01,"预览放大到三倍，此时滑动不切图");
                step(1);Assert("advance",image.Source is BitmapSource b&&b.PixelWidth==180&&image.Width>180,"下一张恢复适应窗口");
                details();Assert("meta",meta.Visibility==Visibility.Visible&&meta.Child!=null,"预览展开文件属性");
                step(2);Assert("wrap",image.Source is BitmapSource c&&c.PixelWidth==120,"末尾循环到第一张");
                step(-1);Assert("rewind",image.Source is BitmapSource e&&e.PixelWidth==200,"从第一张反向循环");
                view(window,"viewer",1000,620);details();Assert("hide",meta.Visibility==Visibility.Collapsed,"折叠属性面板");
            });
            Assert("return",Current==pages[4],"退出预览时选中最后查看的标签");
            CloseSide(center,true);Assert("left",Group.SequenceEqual(pages.Skip(2)),"关闭左边两个标签");
            CloseSide(center,false);Assert("right",Group.SequenceEqual(new[]{center}),"关闭右边两个标签");
            CloneTab(center);var clone=Current!;
            Assert("clone",Group.Count()==2&&clone.Editor!=center.Editor&&clone.Title.EndsWith("副本"),"副本是独立文档");
            clone.Editor.Run("rotate");
            Assert("isolate",clone.Editor.Render().PixelWidth==96&&center.Editor.Render().PixelWidth==160,"旋转副本不影响原图");
            var named=Path.Combine(dir,"命名_008.png");
            File.WriteAllText(named,"keep");
            var plan=Series(Group.ToArray(),dir,"命名",7,3,"png",true);
            Assert("skip",plan.Select(p=>Path.GetFileName(p.File)).SequenceEqual(new[]{"命名_007.png","命名_009.png"}),"跳过已有的编号 008");
            SeriesWrite(plan);
            Assert("safe",File.ReadAllText(named)=="keep"&&Images.Load(plan[0].File).PixelWidth==160&&Images.Load(plan[1].File).PixelWidth==96,"保留同名文件，按标签顺序解码导出副本");
            Assert("copy",center.Dirty&&clone.Dirty&&center.Path==null&&clone.Path==null,"副本模式不重置标签状态");
            var race=Series(new[]{center},dir,"并发",1,2,"png",true);File.WriteAllText(race[0].File,"external");bool stopped=false;
            try{SeriesWrite(race);}catch(IOException){stopped=true;}
            Assert("race",stopped&&File.ReadAllText(race[0].File)=="external"&&!Directory.EnumerateFiles(dir,".prism-*").Any(),"写入前出现重名立即停止且清理中间文件");
            File.Delete(named);File.Delete(race[0].File);
            bool reject=false;try{Series(new[]{center},dir,@"..\outside",1,3,"jpg",false);}catch(ArgumentException){reject=true;}
            Assert("bad",reject,"阻止文件名前缀越过输出目录");
            var project=Series(Group.ToArray(),dir,"工程",0,2,"prism",false);SeriesWrite(project);
            Assert("project",Artboard.LoadProject(project[0].File).Render().PixelWidth==160&&center.Dirty&&clone.Dirty,"工程副本读回并保留编辑状态");
            var bind=Series(Group.ToArray(),dir,"标签",1,3,"jpg",false);SeriesWrite(bind,true);
            Assert("attach",!center.Dirty&&!clone.Dirty&&center.Path==bind[0].File&&clone.Path==bind[1].File,"单页标签可切换到新文件名");
            Assert("recent",P.Recent.First()==clone.Path&&P.LastDirectory==dir,"最近记录和最后目录更新");
            OpenPaths(new[]{center.Path!});var duplicate=Current!;
            Assert("open",Group.Count()==3&&P.Recent.First()==center.Path&&P.Recent.Count(x=>x==center.Path)==1,"重开相同文件将最近记录去重并置顶");
            RenameTabFile(center,"花园 01");var renamed=Path.Combine(dir,"花园 01.jpg");
            Assert("rename",center.Path==renamed&&duplicate.Path==renamed&&File.Exists(renamed)&&!File.Exists(bind[0].File)&&!P.Recent.Contains(bind[0].File),"真实文件改名，所有相关标签与历史同步");
            DetachFile(renamed);
            Assert("detach",duplicate.Path==null&&center.Path==null&&center.Dirty&&duplicate.Dirty&&!P.Recent.Contains(renamed)&&File.Exists(renamed),"模拟删除后的界面脱离原文件，测试保留磁盘文件");
            CloseWhere(d=>d.Space==P.Space&&!d.Dirty);Assert("saved",Group.Count()==2&&!Group.Contains(clone),"只关闭已保存标签");
            CloseWhere(d=>d.Space==P.Space&&d!=center);Assert("others",Group.Single()==center,"关闭其他标签");
            var frames=new FrameSet(new[]{center.Editor.Render(),clone.Editor.Render()},new[]{100,200},0,true);
            center.Frames=frames;frames.Edited[0]=center.Editor;
            var exports=Series(new[]{center},dir,"多页",3,2,"png",true);SeriesWrite(exports,true);
            Assert("multipage",exports.Count==2&&Images.Load(exports[1].File).PixelWidth==96&&center.Path==null,"多页按页导出，保留多页源标签");
            Assert("current",Series(new[]{center},dir,"当前",1,2,"png",false).Count==1,"也可以仅保存多页标签当前页");
            CloseWhere(d=>d.Space==P.Space);Assert("close",!Group.Any()&&Current==null,"关闭工作区内所有标签");
            OpenPaths(new[]{Path.Combine(root,"camera","chart.DNG")});
            Assert("raw",Current!.Title.Contains("RAW")&&Current.Editor.Render().PixelWidth==320,"通过编辑器实体路径打开 DNG 并标识原片");
            CloseDoc(Current);
        }finally{app.P=previous;}
    }
}
