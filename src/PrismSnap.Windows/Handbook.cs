using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static PrismSnap.Kit;

namespace PrismSnap;
internal sealed partial class App
{
    static string HelpLanguage=>UiLanguage.Current is "zh-CN" or "zh-TW"?UiLanguage.Current:"en";
    internal List<(string Head,string Body)> Topics(string? lang=null)
    {
        string code=lang??HelpLanguage;
        string resource=code=="en"?"PrismSnap.Handbook.en.md":"PrismSnap.Handbook.md";
        using var file=typeof(App).Assembly.GetManifestResourceStream(resource)??throw new InvalidDataException("未找到帮助文件");
        using var reader=new StreamReader(file);
        string raw=reader.ReadToEnd().Replace("\r","");
        if(code=="zh-TW")raw=UiLanguage.Readable(code,raw);
        var chapters=raw.Split("\n## ").Skip(1).Select(x=>x.Split('\n',2)).Select(x=>(x[0].Trim(),x[1].Trim())).ToList();
        string hint=code=="en"?"Use Hotkeys in preferences to edit a shortcut. Press Backspace to clear one.":
            UiLanguage.Readable(code,"可在设置的快捷键页更改，退格可清空。");
        chapters.Insert(1,(UiLanguage.Readable(code,"当前快捷键"),string.Join("\n",Names.Where(x=>!string.IsNullOrWhiteSpace(KeyOf(x.Key)))
            .Select(x=>UiLanguage.Readable(code,x.Value)+"      "+KeyOf(x.Key)+(Failed.Contains(P.Keys.GetValueOrDefault(x.Key,""))?" · "+UiLanguage.Readable(code,"未注册"):"")))+"\n\n"+hint));
        return chapters;
    }
    internal void Help(Window owner)=>HelpPanel(owner).ShowDialog();
    internal Window HelpPanel(Window? owner,string keyword="")
    {
        var panel=new DockPanel{Margin=new Thickness(19)};
        var w=Dialog(owner,"棱镜截图帮助",Math.Min(934,SystemParameters.WorkArea.Width-12),panel);
        w.SizeToContent=SizeToContent.Manual;w.Height=Math.Min(684,SystemParameters.WorkArea.Height-12);w.ResizeMode=ResizeMode.CanResize;
        w.MinHeight=Math.Min(360,w.Height);w.MinWidth=Math.Min(656,w.Width);
        w.WindowStartupLocation=WindowStartupLocation.CenterScreen;
        var filter=Field(keyword,215);filter.Name="Query";filter.ToolTip="Ctrl+F";
        string[] codes={"zh-CN","zh-TW","en"};
        var language=UiLanguage.Preserve(new ComboBox{Name="GuideLanguage",ItemsSource=new[]{"简体中文","繁體中文","English"},SelectedIndex=Array.IndexOf(codes,HelpLanguage),
            Width=126,VerticalContentAlignment=VerticalAlignment.Center});
        var chapters=Topics();
        var list=UiLanguage.Preserve(new ListBox{Name="GuideTopics",BorderThickness=new Thickness(0),FontSize=13.5,Padding=new Thickness(6),Background=Brushes.White});
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        var head=UiLanguage.Preserve(T("",22,Ink,true));head.TextWrapping=TextWrapping.Wrap;head.Name="GuideTitle";
        var body=UiLanguage.Preserve(T("",14));body.TextWrapping=TextWrapping.Wrap;body.LineHeight=26;body.Name="GuideBody";
        var header=new DockPanel();var close=Btn("关闭",w.Close,"primary");DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);
        var save=Btn("保存离线教程…",()=>ExportGuide(w,codes[language.SelectedIndex]));save.Name="GuideSave";
        DockPanel.SetDock(save,Dock.Right);header.Children.Add(save.Space(0,0,9));
        DockPanel.SetDock(language,Dock.Right);header.Children.Add(language.Space(13,0,13));
        var title=Row(Logo(29),T("使用手册",20,Ink,true).Space(12,0,25),T("搜索",13,Muted).Space(0,0,10),filter);
        header.Children.Add(new Viewbox{Child=title,HorizontalAlignment=HorizontalAlignment.Left,StretchDirection=StretchDirection.DownOnly});
        DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header.Space(0,0,0,15));
        var nav=Box(list,"White",9,4);nav.Width=242;DockPanel.SetDock(nav,Dock.Left);panel.Children.Add(nav.Space(0,0,13));
        var scroller=new ScrollViewer{Content=Col(head,body.Space(0,18)),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        panel.Children.Add(Box(scroller,"White",9,23));
        void Choose(){
            if(list.SelectedItem is not ListBoxItem {Tag:int index}){
                head.Text=UiLanguage.Readable(codes[language.SelectedIndex],"未找到主题");
                body.Text=UiLanguage.Readable(codes[language.SelectedIndex],"请缩短检索文字。");return;
            }
            var topic=chapters[index];head.Text=topic.Head;body.Text=topic.Body.Replace("\n","\n\n");scroller.ScrollToTop();
        }
        void Update(int? keep=null){
            string[] keys=filter.Text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            var results=chapters.Select((x,i)=>(x.Head,x.Body,Number:i)).Where(x=>keys.All(q=>(x.Head+"\n"+x.Body).Contains(q,StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(x=>keys.Count(q=>x.Head.Contains(q,StringComparison.OrdinalIgnoreCase))).ToList();
            list.Items.Clear();
            foreach(var entry in results){
                var line=T(entry.Head,13.5);line.TextWrapping=TextWrapping.Wrap;
                list.Items.Add(new ListBoxItem{Content=line,Tag=entry.Number,Padding=new Thickness(8,6,6,6),HorizontalContentAlignment=HorizontalAlignment.Stretch});
            }
            list.SelectedIndex=results.Count==0?-1:Math.Max(0,results.FindIndex(x=>x.Number==keep));Choose();
            if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
        }
        language.SelectionChanged+=(_,_)=>{
            if(language.SelectedIndex<0)return;
            int? previous=(list.SelectedItem as ListBoxItem)?.Tag as int?;
            chapters=Topics(codes[language.SelectedIndex]);filter.Clear();Update(previous);
        };
        w.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.F&&Keyboard.Modifiers==ModifierKeys.Control){filter.Focus();filter.SelectAll();e.Handled=true;}
            else if(filter.IsKeyboardFocusWithin&&e.Key is Key.Up or Key.Down&&list.Items.Count>0){
                list.SelectedIndex=Math.Clamp(list.SelectedIndex+(e.Key==Key.Up?-1:1),0,list.Items.Count-1);
                list.ScrollIntoView(list.SelectedItem);e.Handled=true;
            }
        };
        list.SelectionChanged+=(_,_)=>Choose();filter.TextChanged+=(_,_)=>Update();Update();
        return w;
    }
}
