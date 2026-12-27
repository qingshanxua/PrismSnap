using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
namespace PrismSnap;
internal sealed partial class Desk
{
    void CheckTabDrops(string path,string file,string second,Action<string,bool> check)
    {
        if(!App.Testing)throw new InvalidOperationException();
        var saved=app.P;
        using var log=new StreamWriter(Path.Combine(path,"workspacedrop.tsv")){AutoFlush=true};
        void Test(string id,bool ok,string note){
            log.WriteLine($"space.drop.{id}\t{(ok?"PASS":"FAIL")}\t{note}");
            if(!ok)throw new InvalidDataException(id+" "+note);
        }
        try{
            app.P=new Preferences{Folder=path,UseSpaces=true,LocateWorkspace=true,FollowSpace=true};
            var helper=new Desk(app);
            helper.RunTabDrops(file,second,Test);
            foreach(var d in helper.Docs)d.Editor.Dirty=false;
            helper.Close();
        }finally{app.P=saved;}
        check("group.drop",P==saved);
    }
    void RunTabDrops(string file,string second,Action<string,bool,string> test)
    {
        var data=InternalDrop();
        var a=P.Space;var b=P.Spaces.Keys.ElementAt(1);var c=P.Spaces.Keys.ElementAt(2);
        P.SpaceFolders[c]=Path.GetDirectoryName(file)!;
        OpenPaths(new[]{file,second},true);
        var one=Docs.First();var two=Docs.Last();
        var bytes=File.ReadAllBytes(file);var raw=Images.Bytes(one.Editor.Render());
        const DragDropKeyStates ctrl=DragDropKeyStates.ControlKey|DragDropKeyStates.LeftMouseButton;
        DragDropEffects Drop(string space,DragDropKeyStates keys=0,Document? at=null,bool commit=true,DragDropEffects allowed=BothActions)
            =>DeskDrop(data,space,at,keys,allowed,commit);
        test("marker",data.GetFormats(false).SequenceEqual(new[]{LocalDrop})&&Drop(b)==DragDropEffects.None,
            "内部拖放仅传标记，缺少当前操作时不移动标签");
        draggingTabs=new(a,one);
        test("preview",Drop(b,ctrl,commit:false)==DragDropEffects.Copy&&Drop(b,commit:false)==DragDropEffects.Move&&
            Docs.Count==2&&one.Space==a&&two.Space==a,"悬停时 Ctrl 改变指示图标，松开前原位置不变");
        test("reject",Drop(b,ctrl,allowed:DragDropEffects.Move)==DragDropEffects.None&&Drop(a)==DragDropEffects.None&&
            Drop("不存在")==DragDropEffects.None&&DeskDrop(new DataObject(DataFormats.Text,"text"),b,null,0,BothActions,true)==DragDropEffects.None&&
            Docs.Count==2&&P.Space==a,"目标不存在、允许效果不匹配、本区原地移动、外来文本均不生效");
        var action=Drop(b,ctrl);var copy=Current!;
        test("copy",action==DragDropEffects.Copy&&copy!=one&&Docs.Count==3&&copy.Path==null&&copy.Space==b&&one.Space==a&&copy.Dirty&&
            copy.Editor!=one.Editor&&Images.Bytes(copy.Editor.Render()).SequenceEqual(raw),"Ctrl 拖到另一区产生独立、待保存的副本，原件仍在原区");
        copy.Editor.Run("rotate");
        test("isolation",!Images.Bytes(copy.Editor.Render()).SequenceEqual(raw)&&Images.Bytes(one.Editor.Render()).SequenceEqual(raw)&&
            !one.Dirty&&one.Path==file,"旋转副本不改变源标签和文件路径");
        P.FollowSpace=false;
        test("move",Drop(c)==DragDropEffects.Move&&Docs.Count==3&&one.Space==c&&!one.Dirty&&one.Path==file&&Current==copy&&P.Space==b,
            "关闭自动跟随后单张移动，原文件状态及当前查看位置正确");
        test("stale",Drop(a)==DragDropEffects.None&&one.Space==c,"来源已变化时不重复接受旧拖动");
        draggingTabs=new(b,null);
        test("empty",Drop(b,ctrl)==DragDropEffects.None&&Drop(b)==DragDropEffects.None,"工作区不能整体拖到自身");
        test("combine",Drop(c,ctrl)==DragDropEffects.Copy&&Docs.Count==4&&Docs.Count(d=>d.Space==c)==2&&Current==copy,
            "复制整组后合入有内容的目标工作区，当前页保持不变");
        draggingTabs=new(c,null);P.FollowSpace=true;
        test("all",Drop(a)==DragDropEffects.Move&&Docs.Count==4&&Docs.All(d=>d.Space!=c)&&Docs.Count(d=>d.Space==a)==3&&
            P.Space==a&&Current==one&&Docs.Any(d=>d.Space==a&&d.Dirty)&&!one.Dirty,"整组移动混合保存状态，自动跟随首张，未保存工作仍保留");
        test("nothing",Drop(b)==DragDropEffects.None,"空组无可移动项目");
        draggingTabs=new(a,one);
        test("order",Drop(a,0,one)==DragDropEffects.None&&Drop(b,0,copy)==DragDropEffects.None&&
            Drop(a,0,two)==DragDropEffects.Move&&Docs.IndexOf(two)<Docs.IndexOf(one)&&Docs.Count==4&&Current==one,"交换同区标签顺序，拒绝自身和其他工作区的标签");
        draggingTabs=null;
        Button Target(string id)=>workStrip.Children.OfType<Button>().Single(x=>Equals(x.DataContext,id));
        var location=Target(b);
        var nested=location.Content as DependencyObject;
        test("caption",FileWorkspace(location)==b&&FileWorkspace(nested??location)==b,"按钮和内部文字命中同一个工作区");
        ImportDrop(new[]{file,second},0,nested??location);
        test("explicit",Docs.TakeLast(2).All(d=>d.Space==b)&&P.Space==b&&P.SpaceFor(file)==c,"将两张图片拖至指定工作区名，优先于按文件夹定位");
        Opacity=0;ShowInTaskbar=false;ShowActivated=false;Show();UpdateLayout();
        var button=Target(a);var visual=button.InputHitTest(new Point(button.ActualWidth/2,button.ActualHeight/2)) as DependencyObject;
        test("hit",button.IsVisible&&visual!=null&&FileWorkspace(visual)==a,"实际排版后工作区按钮中心命中正确");
        ImportDrop(new[]{file},ctrl,visual);
        test("control",P.Space==b&&Current!.Space==b,"Ctrl 拖入文件时仍保留当前工作区");
        ImportDrop(new[]{file},0,null);
        test("folder",P.Space==c&&Docs.Count==8&&Current!.Space==c&&File.ReadAllBytes(file).SequenceEqual(bytes),
            "普通画布落点恢复目录匹配，原始文件字节完整");
    }
}
