using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static PrismSnap.DialogProof;

namespace PrismSnap;

public partial class Artboard
{
    internal BitmapSource DisplayLayer()=>Raster(W,H,d=>Paint(d,true));
    internal Color DeskColor=>((SolidColorBrush)scroll.Background).Color;
}

internal sealed partial class Desk
{
    internal void LayoutProof(Action<string,bool,string> test,Action<Window,string,int,int> view)
    {
        var bar=this.Field<Border>("EditToolbar");var row=this.Field<DockPanel>("PageTabs");
        var options=toolMenu();
        test("start",P.Captions&&primaryTools.Any(t=>Equals(t.Control.Content,"裁剪"))&&Grid.GetRow(row)==2&&Grid.GetRow(bar)==3,"初始显示工具文字，位置在标签下方");
        options.RunItem("标签上方");UpdateLayout();
        test("above",Grid.GetRow(row)==3&&Grid.GetRow(bar)==2,"切换至标签上方");
        toolMenu().RunItem("显示按钮名称");toolMenu().RunItem("编辑器底部");UpdateLayout();
        test("below",!P.Captions&&primaryTools.All(t=>t.Control.Content is FrameworkElement)&&Grid.GetRow(body)==3&&Grid.GetRow(bar)==4,"隐藏全部主工具标题并移动到底部");
        toolMenu().RunItem("锁定工具栏位置");
        test("lock",P.LockTools&&toolMenu().OfType<MenuItem>().Count()==2,"锁定后不再提供位置变更");
        toolMenu().RunItem("锁定工具栏位置");toolMenu().RunItem("标签下方");toolMenu().RunItem("显示按钮名称");
        test("unlock",!P.LockTools&&Grid.GetRow(bar)==3&&P.Captions,"解锁并恢复带文字的工具栏");
        var current=Current!;
        current.Title="透明图层";
        P.PageBackground="#E1E6FC";P.HighlightTab=true;P.ActiveColor="#D23468";P.GridBackground=true;P.DimOutside=true;
        ApplyProfile();UpdateLayout();
        Color? ForegroundFor(Document doc)=>App.UiTree(tabs).OfType<TextBlock>().Where(t=>t.Text.EndsWith(doc.Title)).Select(t=>(t.Foreground as SolidColorBrush)?.Color).FirstOrDefault();
        test("focus",ForegroundFor(current)==Color.FromRgb(210,52,104)&&ForegroundFor(Docs[0])!=ForegroundFor(current),"自定义强调色仅应用到当前标签");
        var board=current.Editor;
        test("surface",board.DeskColor==Color.FromRgb(225,230,252)&&Docs[0].Editor.DeskColor==board.DeskColor,"工作台底色应用至每个打开的编辑页");
        var original=board.Render();
        var checker=board.DisplayLayer();
        static byte[] Pixel(BitmapSource b,int x,int y)=>Bytes(new CroppedBitmap(b,new Int32Rect(x,y,1,1)));
        test("grid",!Pixel(checker,3,3).SequenceEqual(Pixel(checker,13,3))&&Pixel(original,3,3)[3]==0,"透明区域显示交替格，导出仍透明");
        P.GridBackground=false;P.HighlightTab=false;ApplyProfile();UpdateLayout();
        var white=board.DisplayLayer();
        test("paper",Pixel(white,3,3).All(x=>x==255)&&ForegroundFor(current)==ForegroundFor(Docs[0]),"关闭棋盘和醒目标签，区域变白，标题色一致");
        board.SetProofArea(new Rect(100,70,166,103));
        var shaded=board.DisplayLayer();
        this.Record("editor-selected",view);
        P.DimOutside=false;ApplyProfile();
        var clear=board.DisplayLayer();
        test("dim",!Pixel(shaded,3,3).SequenceEqual(Pixel(clear,3,3))&&Pixel(shaded,133,98).SequenceEqual(Pixel(clear,133,98))&&Same(board.Render(),original),"仅在选区外显示阴影，原始透明通道无变化");
    }
}

internal sealed partial class App
{
    async Task EditorRoutes(string root,Action<Window,string,int,int> view)
    {
        var dir=Directory.CreateDirectory(Path.Combine(root,"desktop-routes")).FullName;
        using var log=new StreamWriter(Path.Combine(dir,"desktop.tsv")){AutoFlush=true};
        void Test(string id,bool ok,string note){
            log.WriteLine($"desktopui.{id}\t{(ok?"PASS":"FAIL")}\t{note}");
            if(!ok)throw new InvalidDataException(id+" "+note);
        }
        var old=P;var capture=TakeCard;var oldHidden=HiddenForEditor;
        var folder=OpenedFolderInTest;var selected=SelectedFileInTest;
        P=new(){Folder=dir,Delay=0,NaturalDpi=false,Dpi=96,ActiveScreen=false,CountdownVisible=false,ResetDelay=false,
            Chime=false,Cursor=false,Width=248,Height=156,AskBeforeOutput=false,Destination="editor",EditFirst=false,Copy=false,
            ConfirmClose=false,ToolLocation=0,Captions=true,LockTools=false,AutoSave=false};
        var studio=Editor();ApplyProfile();
        try{
            var first=Images.Draw(416,244,_=>{},Brushes.SlateBlue);
            var picture=Images.Draw(416,244,d=>{
                d.DrawRoundedRectangle(Brushes.SteelBlue,null,new Rect(65,49,298,155),17,17);
                d.DrawEllipse(Brushes.Coral,null,new Point(182,122),55,55);
            });
            P.Destination="save";P.OpenSavedFolder=P.OpenExternal=P.OpenSavedFile=P.AnnounceSave=P.ShowSaveProgress=P.AutoProject=false;
            bool HasFile()=>Directory.EnumerateFiles(dir,"*.png").Any();
            async Task IntoTab(string key,Action request){
                int before=studio.Docs.Count;
                bool hidden=false;
                TakeCard=(mode,_,_,_)=>{hidden=mode=="rect"&&!studio.IsVisible;return first;};
                request();await Until(()=>!busy,"编辑器内截图没有结束 "+key);
                Test("new."+key,hidden&&studio.IsVisible&&studio.Docs.Count==before+1&&Same(studio.Current!.Editor.Render(),first)
                    &&P.Destination=="save"&&!HasFile()&&studio.Current!.FinishTo==null,"悬浮栏设为自动保存，"+key+" 打开截图新标签，保持原设置且未写盘");
            }
            studio.UpdateLayout();
            await IntoTab("welcome",()=>Press(studio.Field<Button>("WelcomeCapture")));
            studio.Add(picture);studio.UpdateLayout();
            studio.LayoutProof(Test,view);
            object[] NewMenu(){
                object[]? items=null;
                var previous=Kit.ObserveMenu;
                try{Kit.ObserveMenu=(_,m)=>items=m;Press(studio.Field<Button>("NewTabModes"));}
                finally{Kit.ObserveMenu=previous;}
                return items??throw new InvalidDataException("未显示截图方式");
            }
            T? Menu<T>(string name) where T:MenuItem=>NewMenu().OfType<T>().FirstOrDefault(m=>Equals(m.Header,name));
            var delay=Menu<MenuItem>("截图延迟")!;
            delay.Items.Cast<object>().ToArray().RunItem("1 秒");
            delay.Items.Cast<object>().ToArray().RunItem("捕捉后清零");
            var extra=Menu<MenuItem>("捕捉与输出选项")!;
            extra.Items.Cast<object>().ToArray().RunItem("包含鼠标指针");
            Test("options",P.Delay==1&&P.Cursor&&P.ResetDelay,"从编辑器截图菜单设置 1 秒、自动清零及包含指针");
            var watch=Stopwatch.StartNew();
            foreach(var id in Captures){
                string action="";bool called=false;
                var result=Images.Draw(P.Width,P.Height,_=>{},new SolidColorBrush(Color.FromRgb((byte)(studio.Docs.Count*16),100,213)));
                int count=studio.Docs.Count;
                TakeCard=(mode,cursor,w,h)=>{
                    action=mode;called=!studio.IsVisible&&cursor&&w==248&&h==156;
                    return result;
                };
                string label=id=="fixed"?"固定区域   248 × 156":Names[id];
                NewMenu().RunItem(label);
                await Until(()=>!busy&&studio.Docs.Count>count,"未返回编辑器 "+id);
                Test("mode."+id,called&&action==id&&studio.Docs.Count==count+1&&studio.IsVisible&&Same(studio.Current!.Editor.Render(),result),"隐藏编辑器，转入 "+id+" 模式，返回编辑器的色卡与输入一致");
                if(id==Captures[0])Test("delay",P.Delay==0&&watch.ElapsedMilliseconds>=1000&&watch.ElapsedMilliseconds<10000,"菜单实际等待 1 秒后只清零一次");
            }
            Test("new.menu",P.Destination=="save"&&!HasFile(),"11 个编辑器截图菜单均保留悬浮栏的输出设置，未向目录写入文件");
            await IntoTab("button",()=>Press(studio.Field<Button>("NewTabCapture")));
            await IntoTab("Q",()=>studio.DispatchShortcut(System.Windows.Input.Key.Q,System.Windows.Input.ModifierKeys.None,studio));
            int tabs=studio.Docs.Count;
            string route="";
            P.ActiveScreen=true;TakeCard=(mode,_,_,_)=>{route=mode;return null;};
            NewMenu().RunItem(CaptureTitle("full"));await Until(()=>!busy,"取消截屏超时");
            Test("monitor",studio.IsVisible&&studio.Docs.Count==tabs&&route=="monitor","全屏仅截当前屏选项生效，取消后恢复窗口且不产生空标签");
            NewMenu().RunItem(CaptureTitle("desktop-all"));await Until(()=>!busy,"全部屏幕超时");
            Test("allOnce",route=="full"&&P.ActiveScreen&&studio.Docs.Count==tabs&&studio.IsVisible,"当前屏偏好下可临时截整个桌面，保留原设置");
            NewMenu().RunItem(CaptureTitle("full"));await Until(()=>!busy,"当前屏超时");
            Test("afterOnce",route=="monitor"&&P.ActiveScreen&&studio.Docs.Count==tabs,"下次全屏恢复仅截当前屏");
            TakeCard=(_,_,_,_)=>first;
            CaptureItems().RunItem(Names["rect"]);await Until(()=>!busy&&HasFile(),"悬浮栏自动保存未生效");
            var saved=Directory.GetFiles(dir,"*.png");
            Test("new.global",studio.Docs.Count==tabs&&saved.Length==1&&Same(Images.Load(saved[0]),first),"返回悬浮栏菜单后仍按原选项只保存一份，编辑器不新增标签");
            var child=Directory.CreateDirectory(Path.Combine(dir,"文件目录")).FullName;
            var file=Path.Combine(child,"图示 01.png");
            Images.Save(file,first);
            studio.CheckLocations(child,file,dir,Test);
        }finally{
            studio.Close();P=old;TakeCard=capture;HiddenForEditor=oldHidden;OpenedFolderInTest=folder;SelectedFileInTest=selected;ApplyProfile();DockBar.Build();
        }
    }
}

internal sealed partial class Desk
{
    internal void CheckLocations(string child,string file,string dir,Action<string,bool,string> check)
    {
        Current!.Path=file;Folder=child;
        app.SelectedFileInTest=null;FileItems().RunItem("打开文件所在位置");
        check("locate",app.SelectedFileInTest==file,"路径带中文和空格，交由资源管理器定位单个文件");
        Current.Path=null;app.OpenedFolderInTest=null;FileItems().RunItem("打开文件所在位置");
        check("workspace",app.OpenedFolderInTest==child,"无路径的新图使用当前工作区目录");
        app.OpenedFolderInTest=null;FileItems().RunItem("打开保存目录");
        check("output",app.OpenedFolderInTest==dir,"默认保存目录不受工作区切换影响");
        P.LastDirectory=child;app.OpenedFolderInTest=null;FileItems().RunItem("打开上次使用的目录");
        check("last",app.OpenedFolderInTest==child,"上次使用的目录按最近记录打开");
    }
}
