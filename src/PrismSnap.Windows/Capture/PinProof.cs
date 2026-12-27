using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Linq;
namespace PrismSnap;
public sealed partial class Pinned
{
    static void WindowProof(BitmapSource input,Action<string,bool,string> check,Func<BitmapSource,byte[]> pixels)
    {
        var prefs=Defaults;var open=OpenAnother;var store=SavePinFile;var read=RecognizeImage;
        BitmapSource? received=null,delivered=null,joined=null;
        var small=new CroppedBitmap(input,new Int32Rect(10,10,80,60));small.Freeze();
        var p=new Pinned(small,b=>delivered=b,_=>{},b=>received=b){Left=60,Top=100};
        var q=new Pinned(small,_=>{},_=>{},_=>{}){Left=150,Top=130};
        try{
            Defaults=new PinProfile{LockZoom=true,ShowClose=false,Title="测试 A",WhiteEdge=true};
            p.UpdateOptions();check("prefs",p.lockZoom&&p.Title=="测试 A"&&p.closeButton?.Visibility==Visibility.Collapsed&&((Border)p.Content).BorderBrush==Brushes.White,"贴图即时更新锁定、标题、边框和关闭按钮");
            Defaults=new PinProfile();p.UpdateOptions();check("defaults",!p.lockZoom&&p.Title.Contains("80")&&p.closeButton?.Visibility==Visibility.Visible,"恢复默认显示及标题");
            p.Zoom(2,p.mid);double scaled=p.Width;
            p.Zoom(.5,p.mid);check("zoom",scaled==162&&p.Width==42&&pixels(p.Snapshot()).SequenceEqual(pixels(small)),"四倍显示差值，源图像逐像素保留");
            p.ActionFor(0);check("actual",Math.Abs(p.Dpi*p.zoom-1)<.00001,"物理像素一比一");
            p.ActionFor(1);check("fold",p.folded&&Math.Abs(p.Top+p.Height-SystemParameters.WorkArea.Top-15)<.01,"折叠后顶部露出 15 像素");
            p.ActionFor(1);check("unfold",!p.folded&&p.Top>=SystemParameters.WorkArea.Top,"恢复窗口位置");
            p.ActionFor(2);check("copy",received!=null&&pixels(received).SequenceEqual(pixels(small)),"复制动作交付原始像素给隔离接收器");
            p.ActionFor(5);check("edit",delivered!=null&&pixels(delivered).SequenceEqual(pixels(small)),"发送至编辑器接收器");
            p.ActionFor(7);check("draw",p.tool==Tool.Pen,"快捷动作进入绘图");
            RecognizeImage=b=>delivered=b;delivered=null;p.ActionFor(8);check("ocr",delivered!=null&&pixels(delivered).SequenceEqual(pixels(small)),"识别动作交付像素");
            SavePinFile=(_,_)=>null;check("cancelSave",!p.TrySave(true)&&p.outputPath==null,"取消另存后保留窗口和原路径");
            SavePinFile=(_,b)=>{received=b;return "sample.png";};received=null;
            check("save",p.TrySave(true)&&p.saved&&p.outputPath=="sample.png"&&received!=null&&pixels(received).SequenceEqual(pixels(small)),"另存路径和图像回调一致");
            ArrangePins();check("arrange",Math.Abs(q.Top-p.Top)<1&&Math.Abs(p.Left-q.Left)>=Math.Min(p.Width,q.Width)+7,"顶端排列两张贴图");
            ArrangePins(true);check("hideAll",q.folded&&p.folded,"收起全部");
            ArrangePins();OpenAnother=b=>joined=b;
            p.CollectPins(true);check("vertical",joined!=null&&joined.PixelWidth==80&&joined.PixelHeight==120,"两张贴图纵向合并");
            p.CollectPins(false);check("horizontal",joined!=null&&joined.PixelWidth==160&&joined.PixelHeight==60,"两张贴图横向合并");
            bool closed=false;q.Closed+=(_,_)=>closed=true;q.ActionFor(4);check("saveClose",closed&&q.saved,"保存并关闭");
            closed=false;received=null;p.Closed+=(_,_)=>closed=true;p.ActionFor(3);check("copyClose",closed&&received!=null,"复制并关闭");
        }finally{
            if(Pins().Contains(q)){q.allowClose=true;q.Close();}if(Pins().Contains(p)){p.allowClose=true;p.Close();}
            Defaults=prefs;OpenAnother=open;SavePinFile=store;RecognizeImage=read;
        }
    }
    void MenuClick(string name)
    {
        MenuItem? Find(ItemsControl parent){
            foreach(var menu in parent.Items.OfType<MenuItem>()){
                if(menu.Header as string==name)return menu;
                if(Find(menu) is {} child)return child;
            }
            return null;
        }
        var item=Find(BuildPinMenu(panel))??throw new InvalidOperationException(name);
        if(!item.IsEnabled)throw new InvalidOperationException("灰色命令 "+name);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,item));
    }
    void StyleProof(Action<string,bool,string> check,Func<BitmapSource,byte[]> pixels)
    {
        var old=Defaults;
        try{
            Defaults=new PinProfile();Choose(Tool.Object);Zoom(1,mid);
            marks.Add(new Mark(Tool.Pen,Brushes.Black,2,new(){new Point(24,50),new Point(204,50)}));activeMark=0;
            MenuClick("松绿");MenuClick("8 px");MenuClick("应用当前颜色和样式");
            var solid=pixels(Snapshot());
            bool Green(byte[] bgra,int x,int y){var i=(y*image.PixelWidth+x)*4;return bgra[i]==121&&bgra[i+1]==156&&bgra[i+2]==11&&bgra[i+3]==255;}
            check("stroke",Green(solid,55,50)&&Enumerable.Range(32,36).Count(y=>Green(solid,55,y))==8,"通过菜单选择松绿与 8 px，验证导出的颜色和真实笔宽");
            MenuClick("虚线描边");MenuClick("应用当前颜色和样式");
            var dashed=pixels(Snapshot());int hits=Enumerable.Range(28,168).Count(x=>Green(dashed,x,50));
            check("dashes",marks[0].Dashed&&hits>30&&hits<150,"开虚线后逐列检查间隔，168 个采样点中命中 "+hits);
            Undo();check("strokeUndo",solid.SequenceEqual(pixels(Snapshot())),"撤销虚线恢复实线像素");
            marks.Clear();marks.Add(new Mark(Tool.Text,Brushes.Teal,3,new(){new Point(15,20)},"Before"));activeMark=0;
            AskLabel=oldText=>oldText=="Before"?"After":"";MenuClick("编辑文字 / 编号");
            var plain=pixels(Snapshot());
            check("textEdit",marks[0].Label=="After","选中已输入的文字后触发编辑并替换");
            AskLabel=_=>"";MenuClick("编辑文字 / 编号");
            check("textCancel",marks[0].Label=="After"&&plain.SequenceEqual(pixels(Snapshot())),"取消文字输入保留原有内容");
            Defaults.Family="Arial";Defaults.Size=21;Defaults.Bold=true;Defaults.Italic=true;Defaults.Shadow=false;
            MenuClick("应用当前颜色和样式");var bold=pixels(Snapshot());
            check("font",marks[0] is {Face:"Arial",Size:21,Bold:true,Italic:true}&&!plain.SequenceEqual(bold),"新字体、字号、加粗和倾斜应用到旧对象");
            Defaults.Shadow=true;MenuClick("应用当前颜色和样式");
            check("shadow",marks[0].Shadow&&!pixels(Snapshot()).SequenceEqual(bold),"只切换阴影后渲染像素变化");
        }finally{AskLabel=null;Defaults=old;dirty=false;marks.Clear();}
    }
    static void GroupProof(BitmapSource input,string file,Action<string,bool,string> check,Func<BitmapSource,byte[]> pixels)
    {
        var old=Defaults;var title=TextPrompt;var location=OpenLocation;var write=WritePinFile;var save=SavePinFile;
        var path=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(file)!,"pin-write.png");
        int sent=0;var image=new CroppedBitmap(input,new Int32Rect(10,10,80,60));image.Freeze();
        void SendOne(BitmapSource sample){if(pixels(sample).SequenceEqual(pixels(image)))sent++;}
        var items=Enumerable.Range(0,3).Select(i=>new Pinned(image,SendOne,_=>{},_=>{}){Left=50+150*i,Top=120}).ToArray();
        var p=items[0];var all=Pins();
        try{
            Defaults=new PinProfile();var next=all[(Array.IndexOf(all,p)+1)%3];var prev=all[(Array.IndexOf(all,p)+2)%3];
            ArrangePins(true);p.MenuClick("下一张");
            check("next",all.Length==3&&p.folded&&!next.folded&&prev.folded,"从三张收起的贴图中仅恢复下一张");
            p.MenuClick("上一张");check("previous",!prev.folded&&p.folded,"反向循环恢复上一张");
            p.MenuClick("全部发送到编辑器");check("sendAll",sent==3,"菜单发送三张贴图并逐像素核对");
            TextPrompt=(_,_,_)=>"贴图组 02";p.MenuClick("修改此贴图标题…");
            check("rename",p.Title=="贴图组 02"&&next.Title!=p.Title,"重命名仅影响一张贴图");
            p.MenuClick("最小化");check("min",p.WindowState==WindowState.Minimized&&p.ShowInTaskbar,"最小化后可从任务栏访问");
            p.MenuClick("恢复所有贴图");check("restoreAll",items.All(x=>x.WindowState==WindowState.Normal&&!x.folded),"恢复所有最小化和折叠状态");
            int writes=0;string? located=null;
            WritePinFile=(f,b)=>{
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(b));
                using var dest=System.IO.File.Create(f);encoder.Save(dest);writes++;
            };
            SavePinFile=(_,b)=>{WritePinFile(path,b);return path;};
            OpenLocation=x=>located=x;
            p.MenuClick("另存为…");p.MenuClick("打开图片位置");
            check("locate",located==path&&System.IO.File.Exists(path)&&writes==1,"确认定位请求指向新输出文件，在打开系统文件夹前截获");
            p.Ask=(_,_)=>MessageBoxResult.Cancel;p.dirty=true;p.saved=false;p.MenuClick("保存");
            check("cancelWrite",writes==1&&!p.saved,"原文件覆盖确认取消，未执行写入");
            p.Ask=(_,buttons)=>buttons==MessageBoxButton.OKCancel?MessageBoxResult.OK:MessageBoxResult.No;
            p.MenuClick("保存");
            using(var stream=System.IO.File.OpenRead(path)){
                var decoded=BitmapDecoder.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
                check("write",writes==2&&p.saved&&pixels(decoded).SequenceEqual(pixels(image)),"确认写回 PNG，读出原始像素一致");
            }
            Defaults.ConfirmClose=true;Defaults.ConfirmAll=true;
            p.Ask=(_,_)=>MessageBoxResult.No;p.MenuClick("关闭全部贴图");
            check("cancelGroup",Pins().Length==3,"取消批量关闭后全部保留");
            var first=Pins()[0];first.saved=false;first.dirty=true;
            foreach(var item in items)item.Ask=(_,type)=>type==MessageBoxButton.YesNo?MessageBoxResult.Yes:MessageBoxResult.Cancel;
            check("exitCancel",!CanExit()&&Pins().Length==3,"退出程序前询问修改，取消时保留全部贴图");
            p.MenuClick("关闭全部贴图");check("cancelFirst",Pins().Length==3,"首张有修改，取消保存询问后停止批量关闭");
            foreach(var item in items)item.Ask=(_,type)=>type==MessageBoxButton.OKCancel?MessageBoxResult.OK:MessageBoxResult.Yes;
            p.MenuClick("关闭全部贴图");check("closeGroup",Pins().Length==0&&writes==3,"批量确认时保存更改，再关闭所有测试贴图");
        }finally{
            foreach(var item in items)if(Pins().Contains(item)){item.allowClose=true;item.Close();}
            Defaults=old;TextPrompt=title;OpenLocation=location;WritePinFile=write;SavePinFile=save;
        }
    }
    void ObjectProof(Action<string,bool,string> check,Func<BitmapSource,byte[]> pixels)
    {
        earlier.Clear();later.Clear();marks.Clear();undone.Clear();
        Choose(Tool.Object);
        var a=new Mark(Tool.Rect,Brushes.Teal,2,new(){new Point(16,34),new Point(98,87)});
        var b=new Mark(Tool.Arrow,Brushes.Orange,4,new(){new Point(32,54),new Point(178,54)});
        marks.Add(a);marks.Add(b);
        check("hit",ObjectAt(new Point(58,54))==1&&ObjectAt(new Point(25,38))==0,"按绘制顺序及线段距离命中对象");
        activeMark=1;var baseline=pixels(Snapshot());
        ObjectEdit("back");check("back",marks[0]==b&&marks[^1]==a,"箭头移到矩形下方");
        ObjectEdit("front");check("front",marks[1]==b,"箭头移回前面");
        ObjectEdit("clone");check("clone",marks.Count==3&&marks[2].Points[0]==new Point(44,66),"复制对象并偏移十二像素");
        ObjectEdit("nudge",new Vector(1,0));check("nudge",marks[2].Points[0]==new Point(45,66),"移动一像素");
        ObjectEdit("delete");check("delete",marks.Count==2&&pixels(Snapshot()).SequenceEqual(baseline),"删除副本恢复像素");
        Undo();check("restore",marks.Count==3,"撤销对象删除");
        Redo();check("again",marks.Count==2,"重做删除");
        FlattenPin(false);check("merge",marks.Count==0&&pixels(Snapshot()).SequenceEqual(baseline),"合并标注前后逐像素相同");
        Undo();check("unmerge",marks.Count==2&&pixels(Snapshot()).SequenceEqual(baseline),"撤销合并后保留两个对象");
        SelectCanvas();check("all",SelectionImage().PixelWidth==image.PixelWidth&&SelectionImage().PixelHeight==image.PixelHeight,"选择整个贴图画布");
        ClearSelection();marks.Clear();
        foreach(var type in new[]{Tool.Mosaic,Tool.Blur}){
            var m=new Mark(type,Brushes.Transparent,2,new(){new Point(8,12),new Point(87,54)});
            marks.Add(m);BakePatch(m);var before=pixels(Snapshot());activeMark=0;
            ObjectEdit("nudge",new Vector(96,0));
            var target=Redact(image,new Rect(104,12,79,42),type==Tool.Mosaic);
            check("move."+type,marks[0].Painted.X==104&&pixels(marks[0].Patch!).SequenceEqual(pixels(target)),"移动遮盖区域后，从目的位置重新取样");
            Undo();check("return."+type,before.SequenceEqual(pixels(Snapshot())),"撤销遮盖移动后像素恢复");marks.Clear();
        }
        dirty=false;
    }
}
