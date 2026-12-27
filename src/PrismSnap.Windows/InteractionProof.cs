using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using System.Windows.Threading;
namespace PrismSnap;

internal sealed partial class App
{
    internal async Task CheckInteraction(string dir,Action<Window,string,int,int> view)
    {
        using var log=new StreamWriter(Path.Combine(dir,"interactions.tsv")){AutoFlush=true};
        void Check(string id,bool pass,string evidence=""){log.WriteLine(id+"\t"+(pass?"PASS":"FAIL")+"\t"+evidence);if(!pass)throw new InvalidDataException(id);}
        var preset=new System.Collections.ObjectModel.ObservableCollection<SizePreset>(SizePreset.Standard());
        var a=preset.First();SizePreset.Move(preset,0,4);Check("size.reorder",preset[4]==a&&preset.Count==18);
        preset.RemoveAt(4);Check("size.delete",!preset.Contains(a));preset.Add(new(116,257));Check("size.add",preset[^1].Width==116);
        preset[0]=new(811,595);Check("size.edit",preset[0].Height==595&&SizePreset.Standard()[0]==a);
        var range=new Rect(-1280,25,1280,695);var size=new Size(520,112);
        var anchors=new[]{new Point(-1280,25),new Point(-520,25),new Point(-1280,608),new Point(-520,608),new Point(-900,25)};
        for(int n=0;n<5;n++)Check("position."+n,Palette.Anchor(range,size,n)==anchors[n]);
        var original=DockBar.Content;P.MatchWidth=false;P.HandleWidth=118;P.HandleHeight=7;
        DockBar.FoldNow();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check("dock.fold",DockBar.Content is Border{Width:118,Height:7});
        DockBar.Unfold();P.MatchWidth=true;P.HandleWidth=102;P.HandleHeight=6;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check("dock.restore",DockBar.Content==original&&DockBar.ActualWidth>320);
        var sampleArea=new System.Drawing.Rectangle(-2560,-144,2560,1404);
        foreach(int scale in new[]{100,125,150,175,200}){
            var work=DisplayArea.FromPixels(sampleArea,scale/100d);
            var fraction=new Point(.742,.4);var pos=DisplayArea.At(work,size,fraction);
            Check("display.anchor"+scale,(fraction-DisplayArea.Fraction(work,size,pos)).Length<.0001&&work.Contains(new Rect(pos,size))&&pos.X<0,
                $"模拟左侧副屏 {scale}% 缩放，记录和还原横纵相对位置，包含负坐标与保留的任务栏空间");
        }
        var tiny=DisplayArea.At(new Rect(-500,40,320,96),size,new Point(-.1,1.4));
        Check("display.clamp",tiny==new Point(-500,40),"当目标工作区小于悬浮栏时仍能看到左上角");
        var activeScreen=System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(DockBar).Handle);
        var display=activeScreen.WorkingArea;
        var oldPoint=DockBar.PointToScreen(new Point());
        var at=DisplayArea.Fraction(DisplayArea.FromPixels(display,1),new Size(DockBar.ActualWidth*VisualTreeHelper.GetDpi(DockBar).DpiScaleX,DockBar.ActualHeight*VisualTreeHelper.GetDpi(DockBar).DpiScaleY),oldPoint);
        bool moved=DisplayArea.Relocate(DockBar,activeScreen,new Point(.35,.33));
        var firstPoint=DockBar.PointToScreen(new Point());
        Check("display.place",moved&&display.Contains((int)firstPoint.X+2,(int)firstPoint.Y+2),"在实际屏幕内重新定位独立透明测试窗口");
        DisplayArea.Relocate(DockBar,activeScreen,at);
        var screenDpi=DisplayArea.ScaleAt(new System.Drawing.Point(display.X+5,display.Y+5),-1);
        Check("display.systemDpi",Math.Abs(screenDpi-96*VisualTreeHelper.GetDpi(DockBar).DpiScaleX)<1,$"屏幕取样与 WPF 窗口均报告 {screenDpi} DPI");
        var more=DockBar.Menu().OfType<MenuItem>().ToList();
        Check("dock.menu",more.Count>=17,more.Count+" actions");
        Check("dock.skins",more.Single(x=>x.Header?.ToString()=="悬浮栏配色").Items.Count==Palette.Surfaces.Length+1);
        var opts=Extras("save").OfType<MenuItem>().ToArray();
        for(int n=0;n<8;n++){
            void Click()=>opts[n].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,opts[n]));
            Click();Check("dock.toggle."+n,Extras("save").OfType<MenuItem>().ElementAt(n).IsChecked);Click();
        }
        Check("dock.extra.keys",new[]{"paste","bar","scan","pdf","stitch","new","lastfolder"}.All(Names.ContainsKey));
        var today=new DateTime(2025,3,9);
        Check("folder.alias",FilePattern.DirectoryName(@"%MYDOCUMENTS%\%NAME%",today,"手册")==Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"手册")&&
            FilePattern.DirectoryName(@"%MYDESKTOP%\%WORKSPACE%",today,"课件")==Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"课件"));
        Check("folder.literal",FilePattern.DirectoryName(@"C:\Shots\%WORKSPACE%",today,"..") == @"C:\Shots\_");
        Check("file.fields",FilePattern.RenderFor("%USERNAME%_%COMPUTERNAME%_%WORKSPACE%_####",today,3,3,4,"图@#")==
            Environment.UserName+"_"+Environment.MachineName+"_图@#_0003");
        var random=Enumerable.Range(0,32).Select(k=>FilePattern.Render("@@@@@@@@",today,1)).ToArray();
        Check("file.random",random.Distinct().Count()==32&&random.All(t=>t.Length==8&&t.All(char.IsAsciiLetterOrDigit)));
        Check("folder.syntax",FilePattern.DirectoryName(@"C:\Shots\$Y\$M\$D\{date}",today)==@"C:\Shots\2025\03\09\2025-03-09");
        Check("folder.environment",FilePattern.DirectoryName(@"%USERPROFILE%\{year}",today)==Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"2025"));
        var p=new Preferences{WorkspaceCount=3,Space="工作区 8"};
        Check("space.count",p.VisibleSpaces.SequenceEqual(new[]{"默认工作区","工作区 2","工作区 3","工作区 8"}));
        Snip.UseTiny=false;Check("tiny.disabled",!Snip.AcceptSize(5,5)&&Snip.AcceptSize(6,6));
        Snip.UseTiny=true;Check("tiny.enabled",Snip.AcceptSize(1,1)&&!Snip.AcceptSize(0,100));
        var topics=Topics();Check("help.chapters",topics.Count>=24&&topics.Any(x=>x.Head=="当前快捷键"&&x.Body.Contains("Ctrl+Alt")),topics.Count+" topics");
        var help=HelpPanel(DockBar,"滚动拼接");view(help,"handbook",(int)Math.Ceiling(help.Width),(int)Math.Ceiling(help.Height));help.Close();
        Artboard.GripProof(Check);
    }
}
public partial class Artboard
{
    internal static void GripProof(Action<string,bool,string> check)
    {
        var src=Images.Draw(152,112,d=>d.DrawRectangle(Brushes.Blue,null,new Rect(12,12,49,28)),Brushes.White);
        foreach(int i in Enumerable.Range(0,8))
        {
            int x=i is 0 or 6 or 7?-10:10,y=i is 0 or 1 or 2?-12:12;
            var b=new Artboard(src);b.Add(new Mark{Kind="arrow",A=new(33,28),B=new(75,61),Ink="#EF4333"});
            var snap=b.Render();var bytes=Pixels(snap);
            b.ExtendGrip(i,x,y);
            var s=ExpandBounds(152,112,i,x,y);
            var part=new CroppedBitmap(b.Render(),new Int32Rect(s.offsetX,s.offsetY,152,112));
            check("canvas.edge."+i,b.W==(i is 1 or 5?152:162)&&b.H==(i is 3 or 7?112:124)&&b.HasMarks&&Pixels(part).SequenceEqual(bytes),b.W+"x"+b.H);
            b.Run("undo");check("canvas.undo."+i,b.W==152&&b.H==112&&b.HasMarks&&Pixels(b.Render()).SequenceEqual(bytes),"");
        }
        var a=new Artboard(src);
        a.Configure(new(){GripCount=4,MoveRequiresAlt=true},true);a.Run("select");
        check("grip.four",a.VisibleGripCount==4&&a.AreaHit(new Point(0,0))==0&&a.AreaHit(new Point(76,0))!=1,"");
        a.Configure(new(){GripCount=8},false);
        check("grip.eight",a.VisibleGripCount==8&&a.AreaHit(new Point(76,0))==1&&a.AreaHit(new Point(66,28))==8,"");
        a.Configure(new(){ShowCanvasHandles=false},false);check("grip.hidden",a.VisibleGripCount==0,"");
    }
}
