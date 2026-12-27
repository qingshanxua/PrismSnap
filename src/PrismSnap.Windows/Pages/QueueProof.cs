using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using static PrismSnap.DialogProof;

namespace PrismSnap;
public partial class Artboard
{
    internal void ProofAnnotation()=>Add(new Mark{Kind="arrow",A=new(28,36),B=new(237,144),Ink="#F13538",Line=8});
    internal string ProofTool=>tool;
    internal bool ProofActual=>Math.Abs(zoom*ScreenScale-1)<1e-5;
    internal bool ProofFitWidth=>Math.Abs(zoom*W-(scroll.ActualWidth-66))<.01;
}

internal sealed partial class PageStudio
{
    internal static async Task QueueProof(App app,string root,Action<Window,string,int,int> view)
    {
        var dir=Path.Combine(root,"queue");Directory.CreateDirectory(dir);
        using var log=new StreamWriter(Path.Combine(dir,"queue.tsv")){AutoFlush=true};
        void Test(string id,bool ok,string note){
            log.WriteLine($"queue.{id}\t{(ok?"PASS":"FAIL")}\t{note}");
            if(!ok)throw new InvalidDataException(id+" "+note);
        }
        var old=app.P;var folder=app.OpenedFolderInTest;
        var chooser=app.ImagePath;
        app.P=new(){Folder=dir,AdvancedSave=false,Format="png",ConfirmClose=false};
        var desk=new Desk(app);
        var w=new PageStudio(desk,app,Array.Empty<PageSource>(),6);
        try{
            var colors=new Brush[]{Brushes.SkyBlue,Brushes.DarkSeaGreen,Brushes.Goldenrod,Brushes.MediumPurple};
            var files=colors.Select((color,i)=>{
                string path=Path.Combine(dir,$"{(char)('A'+i)}.png");
                Images.Save(path,Images.Draw(400,246,dc=>{
                    dc.DrawRoundedRectangle(color,null,new Rect(12,12,376,222),13,13);
                    for(int j=0;j<=i;j++)dc.DrawRectangle(Brushes.White,null,new Rect(33+33*j,166,20,46));
                },Brushes.White));
                return path;
            }).ToArray();
            var original=files.Select(File.ReadAllBytes).ToArray();
            w.Show();w.UpdateLayout();await w.Import(files);w.UpdateLayout();
            var p=w.pages.ToArray();
            string Order()=>string.Concat(w.pages.Select(x=>x.Title[0]));
            Test("load",Order()=="ABCD"&&p.Select((item,i)=>Same(item.Render(),Images.Load(files[i]))).All(x=>x),"四个不同颜色的文件依次加载，逐像素检查");
            void Select(int first,params int[] more){
                w.Refresh(first);foreach(int i in more)w.list.SelectedItems.Add(w.list.Items[i]);
            }
            Select(1,2);
            w.Press("下移");Test("down",Order()=="ADBC"&&w.Selected().SequenceEqual(p[1..3]),"连续两项下移，保留选择及原顺序");
            w.Press("上移");Test("up",Order()=="ABCD"&&w.Selected().SequenceEqual(p[1..3]),"整组上移恢复排序");
            Select(0,2);w.Move(-1);Test("boundary",Order()=="ACBD","首项触顶时其他分组仍可移动");
            Select(1);w.Move(1);Select(1,3);w.Move(-1);
            Test("disjoint",Order()=="BADC"&&w.Selected().SequenceEqual(new[]{p[1],p[3]}),"非连续多选各移动一步");
            w.Move(1);Select(1,2);
            var data=new DataObject(typeof(PageTransfer),w.TakePages(p[1]));
            Test("noop",!w.DropPages(data,p[2])&&!w.DropPages(new DataObject("text"),p[0])&&Order()=="ABCD","拖到组内或收到无关数据，顺序保持");
            Test("drop",w.DropPages(data,p[3])&&Order()=="ADBC"&&w.Selected().SequenceEqual(p[1..3]),"拖动两项到末页之后，保留当前组");
            Test("before",w.DropPages(data,p[0])&&Order()=="BCAD"&&w.Active==p[1],"向上拖动插到目标之前");
            Select(0);Modal(w.Rename,d=>{App.UiTree(d).OfType<TextBox>().Single().Text="取消";d.Press("取消");});
            Test("renameCancel",w.Active==p[1],"关闭重命名对话框时保持标题");
            Modal(w.Rename,d=>{App.UiTree(d).OfType<TextBox>().Single().Text="  插图乙  ";d.Press("确定");});
            Test("rename",w.Active!.Title=="插图乙"&&w.Active.Board==p[1].Board,"只改输出标题并保留同一个编辑器");
            var page=w.Active.Board;var before=page.Render();var next=p[2].Render();
            void Command(string name)=>w.Extra().RunItem(name);
            w.UpdateLayout();Command("实际大小");Test("actual",page.ProofActual,"实际大小跟随物理像素比例");
            Command("适合宽度");Test("width",page.ProofFitWidth,"适合宽度扣除操作留白");
            Command("平移与滚动");Test("pan",page.ProofTool=="pan","切换平移模式");
            Command("橡皮擦");Test("eraser",page.ProofTool=="eraser","选择橡皮擦");
            Modal(()=>Command("绘图窗口…"),d=>{((DrawingSession)d).Draft.ProofAnnotation();d.Press("取消");});
            Test("cancel",Same(before,page.Render()),"绘图中取消不改原稿");
            Modal(()=>Command("绘图窗口…"),d=>{((DrawingSession)d).Draft.ProofAnnotation();d.Press("完成绘图");});
            Test("commit",!Same(before,page.Render())&&page.HasMarks&&Same(p[2].Render(),next),"绘图提交只影响第一张，独立箭头保留");
            Modal(()=>Command("调整尺寸…"),d=>{d.Press("50%");d.Press("应用");});
            var thumb=page.Render();
            Test("size",thumb.PixelWidth==200&&thumb.PixelHeight==123&&Same(p[2].Render(),next),"尺寸减半到 200×123，邻页不变");
            Command("刷新缩略图");w.UpdateLayout();
            var pic=App.UiTree((ListBoxItem)w.list.Items[0]).OfType<Image>().First();
            Test("refresh",pic.Source is BitmapSource source&&Same(thumb,source),"缩略图完整反映缩放和标注");
            w.output.SelectedIndex=4;Select(0,2);
            w.currentOnly.IsChecked=true;w.openDirectory.IsChecked=true;
            w.format.SelectedIndex=0;w.prefix.Text="选页";w.serial.Text="1";w.digits.Text="3";w.step.Text="1";
            w.OutputFolder=d=>null;app.OpenedFolderInTest=null;Press(w.execute);
            Test("cancelFolder",w.IsVisible&&app.OpenedFolderInTest==null&&w.serial.Text=="1","取消目录选择时保留队列和起始编号");
            var selected=Path.Combine(dir,"选页");Directory.CreateDirectory(selected);
            w.OutputFolder=d=>selected;Press(w.execute);
            var chosen=Directory.GetFiles(selected,"*.png").Order().ToArray();
            Test("subset",chosen.Length==2&&Same(Images.Load(chosen[0]),thumb)&&Same(Images.Load(chosen[1]),p[0].Render())&&w.IsVisible,"按队列顺序输出两张选中页，工作窗口保留");
            Test("folder",app.OpenedFolderInTest==selected&&w.status.Text.Contains("2"),"导出完成后将正确目录交给资源管理器入口，拦截外部启动");
            w.currentOnly.IsChecked=false;w.output.SelectedIndex=7;w.number.IsChecked=true;w.title.IsChecked=true;w.heading.Text="页面索引";
            w.back.Text="#F5F6FB";w.columns.Text="2";w.gap.Text="14";
            Press(w.compose);w.UpdateLayout();var joined=ContactSheet.Compose(w.Target(),w.Layout());
            Test("preview",w.preview&&App.UiTree(w.editor).OfType<Image>().Any(i=>i.Source is BitmapSource b&&Same(b,joined)),"全尺寸范围内预览与合成图逐像素一致");
            view(w,"queue-result",(int)Math.Ceiling(((FrameworkElement)w.Content).ActualWidth),(int)Math.Ceiling(((FrameworkElement)w.Content).ActualHeight));
            var saved=Path.Combine(dir,"grid.png");
            app.ImagePath=d=>false;Press(w.quickSave);Test("cancelSave",!File.Exists(saved)&&w.IsVisible,"取消另存时保留预览");
            app.ImagePath=d=>{d.FileName=saved;return true;};Press(w.quickSave);
            Test("opaque",Bytes(Images.Load(saved)).Where((_,i)=>i%4==3).All(a=>a==255),"不透明纸色的文字抗锯齿区域保持完全不透明");
            var clear=ContactSheet.Compose(w.Target(),w.Layout() with{Color="#00000000"});
            Test("alpha",Bytes(clear)[3]==0,"透明底色保留透明通道");
            Test("save",Same(Images.Load(saved),joined)&&w.IsVisible,"通过另存按钮写入 PNG，重开并比较全部像素");
            Press(w.execute);
            Test("open",!w.IsVisible&&desk.Current!=null&&Same(desk.Current.Editor.Render(),joined),"生成并打开将一致结果送至独立编辑页");
            Test("original",files.Select((f,i)=>File.ReadAllBytes(f).SequenceEqual(original[i])).All(x=>x),"四份输入文件逐字节未变");
        }finally{
            if(w.IsVisible)w.Close();
            desk.Close();app.ImagePath=chooser;app.P=old;app.OpenedFolderInTest=folder;
        }
    }
}
