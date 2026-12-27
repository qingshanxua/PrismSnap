using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using static PrismSnap.Kit;

namespace PrismSnap;
internal sealed partial class Desk
{
    readonly StackPanel pager=Row();
    internal void FrameToolbar()
    {
        pager.Children.Clear();
        if(Current is not {Frames:{} set} doc){pager.Visibility=Visibility.Collapsed;return;}
        pager.Visibility=Visibility.Visible;
        var before=Btn("‹",()=>PageBy(-1),"flat","上一页  PgUp");
        var next=Btn("›",()=>PageBy(1),"flat","下一页  PgDn");
        var count=Btn($"{set.Index+1} / {set.Count}",()=>{
            var t=Input(this,"转到页面","选择第几页（1 至 "+set.Count+"）",(set.Index+1).ToString());
            if(int.TryParse(t,out int n)&&n>0&&n<=set.Count)GoPage(doc,n-1);
        },"flat","跳到指定页");
        count.Foreground=B(Teal);
        pager.Children.Add(before);pager.Children.Add(count);pager.Children.Add(next);
        if(set.Animated)pager.Children.Add(Btn("▷ 播放",()=>PlayFrames(doc)));
        pager.Children.Add(Dropdown("多页",()=>new object[]{
            Item("转到第一页",()=>GoPage(doc,0),"Ctrl+Home"),Item("转到最后一页",()=>GoPage(doc,set.Count-1),"Ctrl+End"),
            Item("复制当前页到新标签",()=>CloneTab(doc)),Item("所有页另存为…",()=>Save(doc,true)),
            Item("只导出本页…",ExportCopy),Item("打印全部页面…",()=>SheetPrint.Show(this,Enumerable.Range(0,set.Count).Select(set.At).ToArray())),
            Item("播放全部页面",()=>PlayFrames(doc))}));
    }
    internal void PageBy(int step)
    {
        if(Current is not {Frames:{} set} d){Navigate(step);return;}
        GoPage(d,(set.Index+step+set.Count)%set.Count);
    }
    internal void GoPage(Document d,int index)
    {
        if(d.Frames is not {} book||index<0||index>=book.Count)return;
        if(book.Edited[index]==null){
            var art=new Artboard(book.Pictures[index]);art.Configure(P,true);art.Changed+=RefreshTabs;art.Changed+=SpaceBadges;
            book.Edited[index]=art;
        }
        book.Index=index;d.Editor=book.Edited[index]!;if(Current==d)Redraw();
    }
    internal bool SaveSequence(Document doc,string? dest,bool project)
    {
        var book=doc.Frames!;
        var ext=Path.GetExtension(doc.Path??"").ToLowerInvariant();
        if(project)
        {
            var dialog=new SaveFileDialog{Title="将当前页保存为绘图工程",Filter="棱镜工程|*.prism",FileName=Path.GetFileNameWithoutExtension(doc.Title)+"_第"+(book.Index+1)+"页",InitialDirectory=Folder};
            if(dialog.ShowDialog(this)!=true)return false;
            doc.Editor.WriteProjectCopy(dialog.FileName);
            app.Remember(dialog.FileName);return true;
        }
        if(dest==null)
        {
            var dialog=new SaveFileDialog{Title="保存全部 "+book.Count+" 页",Filter="多页 TIFF|*.tif;*.tiff|动画 GIF|*.gif|动画 WebP|*.webp",
                FilterIndex=ext==".gif"?2:ext==".webp"?3:1,FileName=Path.GetFileNameWithoutExtension(doc.Title)+"_已编辑",InitialDirectory=Folder,OverwritePrompt=true};
            if(dialog.ShowDialog(this)!=true)return false;dest=dialog.FileName;
        }
        if(Path.GetExtension(dest).ToLowerInvariant() is not(".tif" or ".tiff" or ".gif" or ".webp"))
            throw new InvalidDataException("多页图片请保存为 TIFF、GIF 或 WebP。");
        book.Write(dest);foreach(var art in book.Edited)if(art!=null)art.Dirty=false;
        doc.Path=dest;doc.Title=Path.GetFileName(dest);book.Animated=Path.GetExtension(dest).ToLowerInvariant() is ".gif" or ".webp";
        P.Spaces[doc.Space]=Path.GetDirectoryName(dest)!;app.Remember(dest);Redraw();return true;
    }
    static Border Facts(Document doc,BitmapSource? source=null)
    {
        var b=source??doc.Editor.Render();
        var rows=PictureFacts.Read(doc.Path,b);
        rows.Add(("工作区",doc.Space));rows.Add(("标注",doc.Editor.HasMarks?"可编辑图层":"单层"));
        if(doc.Frames!=null)rows.Add(("页码",$"{doc.Frames.Index+1} / {doc.Frames.Count}"));
        var panel=new StackPanel();
        int i=0;
        foreach(var (label,value) in rows)
        {
            var row=new DockPanel();
            var tag=T(label,12,Muted);tag.Width=95;row.Children.Add(tag);
            var text=T(value,13);text.TextWrapping=TextWrapping.Wrap;row.Children.Add(text);
            panel.Children.Add(Box(row,i++%2==0?"#F2F6F8":"White",4,7,false));
        }
        return Box(new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=Math.Min(520,SystemParameters.WorkArea.Height-200)},"White",10,8);
    }
    Window DetailDialog(Document doc)
    {
        var head=T(doc.Title,17,Ink,true);head.TextWrapping=TextWrapping.Wrap;
        var p=Col(head.Space(0,0,0,12),Facts(doc)).Space(18,16,18,17);
        var win=Dialog(this,"图像与文件属性",502,p);
        var footer=Row(Btn("打开所在目录",LocateFile),Btn("复制信息",()=>{
            try{Clipboard.SetText(string.Join(Environment.NewLine,PictureFacts.Read(doc.Path,doc.Editor.Render()).Select(p=>p.Label+"    "+p.Value)));}
            catch(Exception ex){Warn(ex.GetBaseException().Message);}
        }),Btn("关闭",win.Close,"primary").Space(9));
        footer.HorizontalAlignment=HorizontalAlignment.Right;p.Children.Add(footer.Space(0,13));return win;
    }
    void InspectFile(){if(Current!=null)DetailDialog(Current).ShowDialog();}
    internal FramePlayer FramePreview(Document doc)=>new(this,doc.Frames!,doc.Title);
    void PlayFrames(Document doc)
    {
        var w=FramePreview(doc);w.ShowDialog();if(w.Result.HasValue)GoPage(doc,w.Result.Value);
    }
}
internal sealed class FramePlayer:Window
{
    internal readonly FrameSet Frames;
    internal int Index;
    internal int? Result;
    readonly DispatcherTimer timer=new(DispatcherPriority.Render);
    readonly TextBlock count=T("",14,Teal,true);
    readonly Image picture=new(){Stretch=Stretch.Uniform};
    readonly Button play;
    readonly ComboBox speed=new(){Width=85,ItemsSource=new[]{"0.25×","0.5×","1×","1.5×","2×","4×"},SelectedIndex=2};
    readonly Slider position;
    bool syncing;
    internal FramePlayer(Window parent,FrameSet pages,string name)
    {
        if(parent.IsVisible)Owner=parent;
        Title=name+"   ·   多页预览";Frames=pages;Index=Frames.Index;
        Background=B("#101C28");FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Width=Math.Min(1080,SystemParameters.WorkArea.Width);Height=Math.Min(740,SystemParameters.WorkArea.Height);
        MinWidth=Math.Min(610,Width);MinHeight=Math.Min(335,Height);
        if(App.Testing){Opacity=0;ShowActivated=false;ShowInTaskbar=false;}
        var root=new DockPanel();var bar=new DockPanel{Margin=new Thickness(13,9,13,9)};
        play=Btn("播放",()=>Playing(!timer.IsEnabled),"primary");play.MinWidth=75;
        var left=Row(Btn("‹",()=>Seek(-1)),play,Btn("›",()=>Seek(1)),count.Space(13,0,18));
        var end=Row(speed.Space(13,0,9),Btn("编辑此页",()=>{Result=Index;Close();}),Btn("退出",Close));
        DockPanel.SetDock(left,Dock.Left);DockPanel.SetDock(end,Dock.Right);bar.Children.Add(left);bar.Children.Add(end);
        position=new Slider{Minimum=0,Maximum=pages.Count-1,IsSnapToTickEnabled=true,TickFrequency=1,VerticalAlignment=VerticalAlignment.Center};
        position.ValueChanged+=(_,_)=>{if(syncing)return;Playing(false);Index=(int)position.Value;Refresh();};
        bar.Children.Add(position);var strip=Box(bar,"White",0,0,false);DockPanel.SetDock(strip,Dock.Bottom);
        root.Children.Add(strip);root.Children.Add(picture.Space(8,8,8,8));Content=root;
        timer.Tick+=(_,_)=>Advance();speed.SelectionChanged+=(_,_)=>Refresh();
        Closed+=(_,_)=>timer.Stop();Refresh();Loaded+=(_,_)=>Playing(true);
        PreviewKeyDown+=(_,e)=>{switch(e.Key){
            case Key.Space:Playing(!timer.IsEnabled);break;case Key.Left:Seek(-1);break;case Key.Right:Seek(1);break;
            case Key.Enter:Result=Index;Close();break;case Key.Escape:Close();break;
            case Key.F11:WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;break;default:return;
        }e.Handled=true;};
    }
    void Playing(bool value){timer.IsEnabled=value;play.Content=value?"暂停":"播放";}
    internal void Seek(int delta){Playing(false);Index=(Index+Frames.Count+delta)%Frames.Count;Refresh();}
    internal void Advance(){Index=(Index+1)%Frames.Count;Refresh();}
    internal double Interval=>timer.Interval.TotalMilliseconds;
    void Refresh()
    {
        picture.Source=Frames.At(Index);
        timer.Interval=TimeSpan.FromMilliseconds(Math.Max(10,(Frames.Animated?Frames.Delay[Index]:1800)/new[]{.25,.5,1,1.5,2,4}[speed.SelectedIndex]));
        count.Text=$"{Index+1} / {Frames.Count}";syncing=true;position.Value=Index;syncing=false;
    }
}
