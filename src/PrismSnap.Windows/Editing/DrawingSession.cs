using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static PrismSnap.Kit;
namespace PrismSnap;

internal sealed partial class Preferences
{
    public bool ClassicKeys {get;set;}=true;
    public bool SpaceFits {get;set;}
    public int EscapeAction {get;set;}=1;
    public int AfterSave {get;set;}
    public int ToolLocation {get;set;}
    public bool Captions {get;set;}=true;
    public bool LockTools {get;set;}
    public bool DrawImmediately {get;set;}
}
public partial class Artboard
{
    bool classicHints;
    internal void KeyHints(bool classic)
    {
        classicHints=classic;
        foreach(var t in tools)if(rail.TryGetValue(t.id,out var item))item.button.ToolTip=HintText(t.tip);
    }
    string HintText(string s)=>!classicHints?s:s.Replace("(T)","(D → F4)").Replace("(E)","(D → Ctrl+F7)").Replace("(O)","(D → F10)");
    internal bool EscapeSelection()
    {
        if(draft==null&&!HasSelection&&Active==null&&tool=="move")return false;
        Cancel();PickTool("move");ClearPick();view.InvalidateVisual();return true;
    }
    internal void CommitFrom(Artboard other)
    {
        if(other.source==source&&other.marks.SequenceEqual(marks))return;
        Cancel();SavePoint();
        source=other.source;marks=new(other.marks);serial=other.serial;
        ClearPick();Notify();
    }
    internal bool FinishDrawKey=>draft==null&&!HasSelection&&Active==null;
    internal static void SessionProof(BitmapSource img,string folder,Action<Window,string,int,int> view)
    {
        using var log=new StreamWriter(Path.Combine(folder,"sessions.tsv"));
        void Check(bool ok,string id){if(!ok)throw new InvalidDataException(id);log.WriteLine(id+"\tPASS");}
        var board=new Artboard(img);
        board.Add(new Mark{Kind="arrow",A=new(6,4),B=new(60,86),Ink="#18777C",Line=5});board.Dirty=false;
        var before=Pixels(board.Render());
        var win=new DrawingSession(null,board,new());
        var copy=win.Draft;
        Check(win.FileMenu().OfType<MenuItem>().Count()==14,"session.outputs");
        copy.Add(new Mark{Kind="rect",A=new(23,28),B=new(412,170),Ink="#EB5047",Line=5});
        copy.Add(new Mark{Kind="step",A=new(330,15),B=new(377,62),Text="1",Ink="#EB5047",Solid=true});
        Check(!board.Dirty&&board.marks.Count==1&&before.SequenceEqual(Pixels(board.Render())),"session.isolation");
        var after=Pixels(copy.Render());Check(!before.SequenceEqual(after),"session.changed");
        view(win,"drawing",1160,706);win.Close();
        Check(!board.Dirty&&board.marks.Count==1,"session.cancel");
        board.CommitFrom(copy);
        Check(board.marks.Count==3&&board.Dirty&&Pixels(board.Render()).SequenceEqual(after),"session.commit");
        board.Run("undo");Check(board.marks.Count==1&&Pixels(board.Render()).SequenceEqual(before),"session.undo");
        board.Run("redo");Check(board.marks.Count==3&&Pixels(board.Render()).SequenceEqual(after),"session.redo");
        var path=Path.Combine(folder,"drawing.prism");board.SaveProject(path);
        var loaded=LoadProject(path);
        Check(loaded.marks.Count==3&&Pixels(loaded.Render()).SequenceEqual(after),"session.project");
        var expected=new[]{"move","selectrect","boxtext","text","step","line","pen","polyline","rect","ellipse","marker","highlight"};
        for(int i=0;i<12;i++)
        {
            Check(loaded.DrawingKeys((Key)((int)Key.F1+i),ModifierKeys.None)&&loaded.tool==expected[i],"session.F"+(i+1));
        }
        foreach(var (key,id) in new[]{(Key.F3,"ovaltext"),(Key.F6,"wave"),(Key.F7,"eraser"),(Key.F8,"polygon"),(Key.F9,"rect"),(Key.F10,"ellipse")})
            Check(loaded.DrawingKeys(key,ModifierKeys.Control)&&loaded.tool==id&&((int)key<(int)Key.F8||loaded.filled),"session.ctrl."+key);
        loaded.Run("select");Check(loaded.EscapeSelection()&&!loaded.HasSelection,"session.escape");
        StartProof(loaded,Check);
    }
}
internal sealed class DrawingSession:Window
{
    internal readonly Artboard Draft;
    internal DrawingSession(Window? owner,Artboard original,Preferences preferences)
    {
        Title="绘图    ·    棱镜截图";FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");FontSize=14;
        Background=Brushes.White;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        if(owner?.IsVisible==true){Owner=owner;WindowStartupLocation=WindowStartupLocation.CenterOwner;}
        var area=SystemParameters.WorkArea;Width=Math.Min(area.Width,1276);Height=Math.Min(area.Height,824);
        MinWidth=Math.Min(area.Width,788);MinHeight=Math.Min(area.Height,471);
        if(App.Testing){ShowActivated=false;ShowInTaskbar=false;Opacity=0;}
        Draft=original.Duplicate();Draft.Configure(preferences,false);Draft.KeyHints(false);
        Draft.StartDrawing(preferences);Draft.Dirty=false;
        Closed+=(_,_)=>{
            string code=Draft.LastDrawingCode();
            if(preferences.LastDrawingTool==code)return;
            preferences.LastDrawingTool=code;
            try{preferences.Save();}catch(IOException){/* Other saved values remain in memory. */}catch(UnauthorizedAccessException){}
        };
        void Commit(){original.CommitFrom(Draft);DialogResult=true;}
        var head=new DockPanel{Margin=new Thickness(14,11,16,11)};
        var actions=Row(Btn("取消",Close).Space(0,0,9),Btn("完成绘图",Commit,"primary","Ctrl+Enter"));
        DockPanel.SetDock(actions,Dock.Right);head.Children.Add(actions);
        var menu=Row(T("绘图",17,Ink,true).Space(3,0,9),Rule(),Btn(Glyph("undo"),()=>Draft.Run("undo"),"flat","撤销  Ctrl+Z"),
            Btn(Glyph("redo"),()=>Draft.Run("redo"),"flat","重做  Ctrl+Y"),Rule(),
            Btn("插入图片",()=>Draft.Run("image")),Btn("样式",()=>Draft.Run("style")),Btn("透明填充",()=>Draft.Run("transparent")),
            Btn("裁剪",()=>Draft.Run("crop")),Btn("聚光",()=>Draft.Run("spotlight")),Btn("模糊",()=>Draft.Run("blur")),
            Dropdown("文件与工具",FileMenu),Dropdown("绘图快捷键",ToolMenu));
        head.Children.Add(new Viewbox{Child=menu,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Left});
        var dock=new DockPanel();DockPanel.SetDock(head,Dock.Top);dock.Children.Add(head);dock.Children.Add(Draft);Content=dock;
        Draft.UseDrawingKeys(this,Commit,PrintImage);
    }
    void PrintImage()=>SheetPrint.Show(this,new[]{Draft.SelectionOrAll()},new[]{"绘图"});
    internal object[] FileMenu()
    {
        var app=(App)Application.Current;
        return new object[]{
            Item("另存图像…",()=>app.SaveAs(Draft.SelectionOrAll(),this)),
            Item("复制图像",()=>Images.Copy(Draft.SelectionOrAll())),
            Item("打印…",PrintImage,"Ctrl+P"),
            Item("文字识别…",async()=>await OcrStudio.Open(this,Draft.SelectionOrAll())),
            Item("屏幕贴图",()=>app.Pin(Draft.SelectionOrAll())),"",
            Item("预设颜色…",()=>Draft.Run("swatches"),"Alt+C"),Item("按边扩展画布…",()=>Draft.Run("extend"),"Alt+K"),
            Item("插入水平长条…",()=>Draft.Run("insertrow")),Item("插入垂直长条…",()=>Draft.Run("insertcol")),
            Item("移除水平长条…",()=>Draft.Run("removerow")),Item("移除垂直长条…",()=>Draft.Run("removecol")),
            Item("实际大小",()=>Draft.Run("100")),Item("适合窗口",()=>Draft.Run("fit")),
            Item("合并所有标注",()=>Draft.Run("flatten"),"Ctrl+D")};
    }
    object[] ToolMenu()
    {
        var rows=new System.Collections.Generic.List<object>();
        var names=new[]{"移动与选择","矩形选区","矩形文字","文字","步骤","直线","画笔","折线","矩形","椭圆","荧光笔","荧光区域"};
        for(int i=0;i<12;i++){var k=(Key)((int)Key.F1+i);rows.Add(Item(names[i],()=>Draft.DrawingKeys(k,ModifierKeys.None),k.ToString()));}
        rows.Add("");
        foreach(var (key,title) in new[]{(Key.F3,"椭圆文字"),(Key.F6,"波浪线"),(Key.F7,"橡皮"),(Key.F8,"多边形填充"),(Key.F9,"实心矩形"),(Key.F10,"实心椭圆")})
            rows.Add(Item(title,()=>Draft.DrawingKeys(key,ModifierKeys.Control),"Ctrl+"+key));
        return rows.ToArray();
    }
}
internal sealed partial class Desk
{
    internal void Draw()
    {
        if(Current==null)return;
        new DrawingSession(this,Current.Editor,P).ShowDialog();
    }
    internal string ClassicId(Key k)=>k switch
    {
        Key.D=>"draw",Key.T=>"band",Key.G=>"trim",Key.O=>"spotlight",Key.B=>"blur",Key.E=>"external",Key.X=>"crop",_=>""
    };
    internal bool Classic(Key k)
    {
        if(k==Key.Escape){
            if(Current?.Editor.EscapeSelection()==true)return true;
            switch(P.EscapeAction){case 1:Close();break;case 2:CloseDoc(Current);break;case 3:WindowState=WindowState.Minimized;break;default:return false;}
            return true;
        }
        if(Current==null||!P.ClassicKeys&&k!=Key.D)return false;
        var cmd=ClassicId(k);
        if(cmd=="draw")Draw();
        else if(cmd=="external")ExternalApps.Open(this,P,Current.Editor.SelectionOrAll());
        else if(cmd!="")Run(cmd);else return false;
        return true;
    }
}
