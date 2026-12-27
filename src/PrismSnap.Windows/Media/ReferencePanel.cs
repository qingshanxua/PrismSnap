using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
namespace PrismSnap;
public partial class TimelineWindow
{
    Action<string>? LocateFile=null;
    Action<Window>? ReferenceOpened{get;set;}
    static readonly (string key,string description)[] Shortcuts={
        ("Ctrl+O","打开视频、音频或剪辑工程"),("Ctrl+S","保存剪辑后的成片"),("Ctrl+Shift+S","保存可编辑工程"),
        ("Ctrl+G","导出动画 GIF"),("Alt+Enter","查看原文件属性"),("空格","播放或暂停"),("M","静音或恢复声音"),
        ("←   →","前后逐帧移动"),("Home / Ctrl+End","停止，返回开头"),("End","跳到片尾"),("Ctrl+C","复制当前画面和标注"),
        ("D","进入绘图"),("T","在当前位置插入标题"),("X","按时长剪切"),("Z","选择局部放大区域"),
        ("Ctrl+Z","撤销轨道或标注更改"),("Delete","删除选中的对象"),("Ctrl+1","显示原始像素"),
        ("Ctrl+0","适合窗口"),("鼠标中键","拖动画面"),("Ctrl+滚轮","缩放画面或时间轴"),
        ("Shift+滚轮","平移"),("Esc","取消拖动"),("F1","打开快捷键帮助")
    };
    void OpenMediaFolder(){
        if(!File.Exists(file)){Info.Text="原文件已移动或删除。";return;}
        try{ShellTarget.Reveal(file,LocateFile);}catch(Exception ex){Info.Text=ex.Message;}
    }
    (string,string)[] MediaFacts(){
        var f=new FileInfo(file);
        var facts=new[]{("名称",f.Name),("文件大小",$"{f.Length:N0} 字节"),("时长",MovieTools.Clock(media.Duration)),
            ("分辨率",media.Width==0?"仅音频":$"{media.OriginalWidth} × {media.OriginalHeight}"),
            ("帧率",media.Width==0?"—":$"{media.Fps:0.##} fps"),("音轨",media.Sound?"有":"无"),
            ("修改时间",f.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss")),("文件夹",f.DirectoryName??"")};
        return media.Reduced?facts.Append(("编辑尺寸",$"{media.Width} × {media.Height}")).ToArray():facts;
    }
    void ShowReference(bool shortcuts)
    {
        if(!shortcuts&&!File.Exists(file)){Info.Text="原文件已移动或删除。";return;}
        var ink=new SolidColorBrush(Color.FromRgb(19,44,63));
        var teal=new SolidColorBrush(Color.FromRgb(11,109,98));
        var tint=new SolidColorBrush(Color.FromRgb(242,247,248));
        var rows=shortcuts?Shortcuts:MediaFacts();
        var title=shortcuts?"视频剪辑快捷键":"媒体属性";
        var win=new Window{Title=title,Width=515,Height=Math.Min(shortcuts?655:510,SystemParameters.WorkArea.Height-24),
            MinHeight=290,MinWidth=395,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=Brushes.White,FontFamily=FontFamily,Foreground=ink,FontSize=13,ShowInTaskbar=false};
        if(IsVisible)win.Owner=this;
        var root=new DockPanel{Margin=new Thickness(22,18,22,16)};
        win.Content=root;
        var head=new TextBlock{Text=title,FontSize=19,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,14)};
        DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
        var query=new TextBox{Padding=new Thickness(9,6,9,6),Margin=new Thickness(0,0,0,10),ToolTip="输入按键或功能过滤列表"};
        if(shortcuts){
            var hint=new TextBlock{Text="搜索按键或功能",FontSize=12,Margin=new Thickness(0,0,0,5)};
            DockPanel.SetDock(hint,Dock.Top);root.Children.Add(hint);DockPanel.SetDock(query,Dock.Top);root.Children.Add(query);
        }
        var bottom=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
        void Add(string caption,Action action){
            var button=new Button{Content=caption,Margin=new Thickness(6,0,0,0),Padding=new Thickness(15,7,15,7)};
            button.Click+=(_,_)=>{try{action();}catch(Exception ex){Info.Text=ex.Message;}};bottom.Children.Add(button);
        }
        if(!shortcuts)Add("打开所在文件夹",OpenMediaFolder);
        Add("关闭",win.Close);
        var entries=new StackPanel();
        root.Children.Add(new ScrollViewer{Content=entries,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        void RenderRows(){
            entries.Children.Clear();string filter=query.Text.Trim();
            foreach(var (key,val) in rows){
                if(!(key+" "+val).Contains(filter,StringComparison.OrdinalIgnoreCase))continue;
                var line=new DockPanel{Background=entries.Children.Count%2==0?tint:Brushes.White};
                line.Children.Add(new TextBlock{Text=key,Width=shortcuts?160:110,TextWrapping=TextWrapping.Wrap,Foreground=teal,
                    Padding=new Thickness(12,9,6,9),FontWeight=FontWeights.SemiBold});
                var text=new TextBlock{Text=val,TextWrapping=TextWrapping.Wrap,Padding=new Thickness(4,9,12,9)};
                line.Children.Add(!shortcuts&&(key is "名称" or "文件夹")?UserContent.Keep(text):text);
                entries.Children.Add(line);
            }
            if(entries.Children.Count==0)entries.Children.Add(new TextBlock{Text="没有匹配的快捷键",Padding=new Thickness(12)});
        }
        query.TextChanged+=(_,_)=>RenderRows();RenderRows();
        win.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)win.Close();};
        if(ReferenceOpened!=null){ReferenceOpened(win);win.Close();}
        else {if(shortcuts)win.Loaded+=(_,_)=>query.Focus();win.ShowDialog();}
    }
}
