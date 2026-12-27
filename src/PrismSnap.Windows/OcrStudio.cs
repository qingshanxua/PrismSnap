using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using Microsoft.Win32;
using Windows.Media.Ocr;
using static PrismSnap.Kit;
namespace PrismSnap;
internal sealed partial class Preferences
{
    public string RecognitionLanguage{get;set;}="";
    public int RecognitionDetail{get;set;}
    public bool KeepBreaks{get;set;}=true;
    public bool AutoCopyText{get;set;}
    public bool LineNumbers{get;set;}=true;
    public bool StackReading{get;set;}
    public bool TextBold{get;set;}
    public bool TextItalic{get;set;}
    public double TextSize{get;set;}=17;
    public string ReadFont{get;set;}="Microsoft YaHei UI";
}
internal sealed partial class OcrStudio:Window
{
    readonly App app;
    BitmapSource source;
    readonly BitmapSource initial;
    readonly TextBox text;
    readonly TextBlock position;
    readonly TextBlock info;
    readonly ComboBox languages,detail;
    readonly TextBox query;
    readonly TextBlock numbers;
    readonly CheckBox keep,autocopy,gutter,strict;
    readonly Image image;
    readonly ScrollViewer scroller;
    int revision;
    string recognized="";
    bool loaded;
    Preferences P=>app.P;
    internal static async Task Open(Window? parent,BitmapSource input)
    {
        var app=(App)Application.Current;
        var viewer=new OcrStudio(app,parent,input);
        viewer.Show();
        await viewer.ReadText();
    }
    internal OcrStudio(App application,Window? parent,BitmapSource input)
    {
        app=application;source=initial=input;
        Title="文字识别   ·   棱镜截图";Icon=App.Mark;Background=B("#F2F5F8");FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");FontSize=14;
        var work=SystemParameters.WorkArea;Width=Math.Min(work.Width,1036);Height=Math.Min(work.Height,690);
        MinWidth=Math.Min(730,work.Width);MinHeight=Math.Min(468,work.Height);
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        if(parent?.IsVisible==true){Owner=parent;WindowStartupLocation=WindowStartupLocation.CenterOwner;}
        if(App.Testing){Opacity=0;ShowActivated=false;ShowInTaskbar=false;}
        var root=new DockPanel{Margin=new Thickness(18,15,18,15)};
        void Top(UIElement e){DockPanel.SetDock(e,Dock.Top);root.Children.Add(e);}
        var title=new DockPanel();var bar=Row();
        languages=new ComboBox{MinWidth=130,MaxWidth=202};
        ReloadLanguages();
        bar.Children.Add(languages);
        detail=new ComboBox{MinWidth=118,MaxWidth=206,Name="ReadingMode",ItemsSource=new[]{"自动增强","按原尺寸识别","小字增强","对比度增强"},
            SelectedIndex=Math.Clamp(P.RecognitionDetail,0,3),ToolTip="只处理识别用的副本，小图最多放大三倍，原图保持不变。"};
        bar.Children.Add(detail.Space(6));
        bar.Children.Add(Btn("重新识别",async()=>{if(ReplaceAllowed())await ReadText();}).Space(6));
        stopReading=Btn("停止识别",()=>pendingRead?.Cancel());stopReading.Visibility=Visibility.Collapsed;
        bar.Children.Add(stopReading);
        bar.Children.Add(Dropdown("原图处理",ImageTasks,"flat","旋转、校正、显示方式和语言"));
        bar.Children.Add(Btn("安装语言…",LanguageSettings));
        Activated+=(_,_)=>{if(!refreshAfterInstall)return;refreshAfterInstall=false;ReloadLanguages();};
        var branding=Row(Logo(26),T("文字识别",20,Ink,true).Space(10));
        DockPanel.SetDock(branding,Dock.Left);title.Children.Add(branding);
        title.Children.Add(new Viewbox{Child=bar,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(8,0,0,0)});
        Top(title.Space(0,0,0,14));
        var findRow=new DockPanel();
        query=new TextBox{Width=169,Padding=new Thickness(7,5,7,5),ToolTip="输入要查找的内容，Enter 下一处，Shift + Enter 上一处"};
        strict=new CheckBox{Content="区分大小写",VerticalAlignment=VerticalAlignment.Center};
        var actions=Row(T("查找",13,Muted).Space(0,0,9),query,Btn("上一处",()=>Find(true)),Btn("下一处",()=>Find(false)),strict.Space(8));
        var options=Row(Btn("A−",()=>FontChange(-2)),Btn("A+",()=>FontChange(2)),Btn("字体…",ChooseFont),Btn("恢复原文",OriginalText));
        DockPanel.SetDock(options,Dock.Right);findRow.Children.Add(options);findRow.Children.Add(actions);Top(findRow.Space(0,0,0,11));
        var footer=new DockPanel{Margin=new Thickness(0,12,0,0)};
        var btns=Row(Btn("导出 TXT…",SaveText),Btn("复制所选",()=>Copy(true)),Btn("复制全文",()=>Copy(false),"primary").Space(6));
        DockPanel.SetDock(btns,Dock.Right);footer.Children.Add(btns);
        position=T("",12,Muted);info=T("",13,Teal,true);footer.Children.Add(Col(info,position.Space(0,3)));
        DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        keep=new CheckBox{Content="保留原始换行",IsChecked=P.KeepBreaks};
        autocopy=new CheckBox{Content="识别后自动复制",IsChecked=P.AutoCopyText};
        gutter=new CheckBox{Content="显示行号与列号",IsChecked=P.LineNumbers};
        var flags=Row(keep,autocopy.Space(18),gutter.Space(18),Btn("合并为一行",()=>{if(keep.IsChecked==true)BreakMode(false);else text!.Text=Flatten(text.Text);}).Space(16));
        DockPanel.SetDock(flags,Dock.Bottom);root.Children.Add(flags.Space(0,10));
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(.94,GridUnitType.Star),MinWidth=160});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(12)});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.06,GridUnitType.Star),MinWidth=270});
        var left=new DockPanel();
        image=new Image{Source=input,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        var surface=new Grid{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        surface.Children.Add(image);surface.Children.Add(matches);
        image.MouseLeftButtonDown+=(_,e)=>{if(SelectFromImage(e.GetPosition(image)))e.Handled=true;};
        scroller=new ScrollViewer{HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=surface};
        dimensions=T($"{input.PixelWidth} × {input.PixelHeight}",12,Muted);
        var head=Row(T("原图",14,Ink,true),dimensions.Space(9),Btn("适应",()=>Zoom(0)).Space(7),Btn("1 : 1",()=>Zoom(1)));
        DockPanel.SetDock(head,Dock.Top);left.Children.Add(head);left.Children.Add(scroller);
        var right=new DockPanel();
        var editorHeader=Row(T("识别结果",14,Ink,true),T("可直接编辑",12,Muted).Space(8),Btn("撤销",()=>text!.Undo()),Btn("重做",()=>text!.Redo()));
        DockPanel.SetDock(editorHeader,Dock.Top);right.Children.Add(editorHeader);
        text=new TextBox{FontFamily=new FontFamily(P.ReadFont),FontSize=P.TextSize,AcceptsReturn=true,AcceptsTab=true,TextWrapping=TextWrapping.NoWrap,
            BorderThickness=new Thickness(0),Padding=new Thickness(7,5,7,5),VerticalContentAlignment=VerticalAlignment.Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
        numbers=T("",P.TextSize,Muted);numbers.TextAlignment=TextAlignment.Right;numbers.VerticalAlignment=VerticalAlignment.Top;numbers.FontFamily=text.FontFamily;numbers.Margin=new Thickness(0,5,4,0);
        var numFrame=new Border{Child=numbers,Width=47,ClipToBounds=true,Background=B("#F3F6F9"),Visibility=P.LineNumbers?Visibility.Visible:Visibility.Collapsed};
        DockPanel.SetDock(numFrame,Dock.Left);right.Children.Add(numFrame);right.Children.Add(text);
        var split=new GridSplitter{HorizontalAlignment=HorizontalAlignment.Center,Width=5,Background=Brushes.Transparent,ResizeBehavior=GridResizeBehavior.PreviousAndNext};
        var rightCard=Box(right,"White",10,10);
        Grid.SetColumn(split,1);Grid.SetColumn(rightCard,2);
        var leftCard=Box(left,"White",10,10);
        grid.Children.Add(leftCard);grid.Children.Add(split);grid.Children.Add(rightCard);root.Children.Add(grid);
        flex=grid;separator=split;resultHost=rightCard;
        LayoutPanels(P.StackReading);
        StyleText();
        Content=root;
        languages.SelectionChanged+=async(_,_)=>{
            if(!loaded||refreshing)return;
            if(ReplaceAllowed())await ReadText();else ReloadLanguages();
        };
        bool restoringMode=false;
        detail.SelectionChanged+=async(_,_)=>{
            if(!loaded||restoringMode||detail.SelectedIndex<0)return;
            if(!ReplaceAllowed()){
                restoringMode=true;
                try{detail.SelectedIndex=Math.Clamp(P.RecognitionDetail,0,3);}
                finally{restoringMode=false;}
                return;
            }
            P.RecognitionDetail=detail.SelectedIndex;await ReadText();
        };
        loaded=true;
        void RefreshLineNumbers(){
            var n=Math.Max(1,text.LineCount);
            int first=Math.Max(0,text.GetFirstVisibleLineIndex()),last=Math.Max(first,text.GetLastVisibleLineIndex());
            numbers.Text=string.Join("\n",Enumerable.Range(first+1,Math.Min(500,Math.Max(1,Math.Min(n,last+2)-first))));
            if(text.IsLoaded&&n>first&&text.GetCharacterIndexFromLineIndex(first) is int ci&&ci>=0){
                var box=text.GetRectFromCharacterIndex(ci);
                if(!box.IsEmpty){numbers.Margin=new Thickness(0,box.Y,4,0);numbers.LineHeight=Math.Max(1,box.Height);}
            }
        }
        text.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,_)=>RefreshLineNumbers()));
        text.TextChanged+=(_,_)=>{if(text.IsLoaded)RefreshLineNumbers();UpdatePosition();HighlightWords();};
        text.SelectionChanged+=(_,_)=>{UpdatePosition();HighlightWords(true);};
        gutter.Click+=(_,_)=>{P.LineNumbers=gutter.IsChecked==true;numFrame.Visibility=P.LineNumbers?Visibility.Visible:Visibility.Collapsed;UpdatePosition();P.Save();};
        autocopy.Click+=(_,_)=>{P.AutoCopyText=autocopy.IsChecked==true;P.Save();};
        keep.Click+=(_,_)=>BreakMode(keep.IsChecked==true);
        scroller.SizeChanged+=(_,_)=>Zoom(0);
        scroller.PreviewMouseWheel+=(_,e)=>{if(Keyboard.Modifiers.HasFlag(ModifierKeys.Control)){Zoom(Math.Clamp(image.Width/source.PixelWidth*(e.Delta>0?1.25:.8),.015,15));e.Handled=true;}};
        query.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){Find(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));e.Handled=true;}};
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){Close();e.Handled=true;}
            if(e.Key==Key.F3){Find(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));e.Handled=true;}
            if(e.Key==Key.F&&Keyboard.Modifiers==ModifierKeys.Control){query.Focus();query.SelectAll();e.Handled=true;}
            if(e.Key==Key.S&&Keyboard.Modifiers==ModifierKeys.Control){SaveText();e.Handled=true;}
        };
        Closed+=(_,_)=>{revision++;pendingRead?.Cancel();};
    }
    void Zoom(double value){
        if(value==0)value=Math.Min(Math.Max(5,scroller.ActualWidth-12)/source.PixelWidth,Math.Max(5,scroller.ActualHeight-12)/source.PixelHeight);
        image.Width=source.PixelWidth*value;image.Height=source.PixelHeight*value;HighlightWords();
    }
    void FontChange(int delta){P.TextSize=Math.Clamp(text.FontSize+delta,10,60);text.FontSize=numbers.FontSize=P.TextSize;P.Save();}
    void ChooseFont(){
        using var chooser=new System.Windows.Forms.FontDialog{ShowEffects=false,MinSize=8,MaxSize=46,Font=new System.Drawing.Font(P.ReadFont,(float)(P.TextSize*.75))};
        if(chooser.ShowDialog()!=System.Windows.Forms.DialogResult.OK)return;
        P.ReadFont=chooser.Font.Name;P.TextSize=chooser.Font.SizeInPoints*4/3;
        numbers.FontFamily=text.FontFamily=new FontFamily(P.ReadFont);numbers.FontSize=text.FontSize=P.TextSize;P.Save();
    }
    internal static string Flatten(string s)=>Regex.Replace(s,@"[ \t]*(\r\n|\r|\n)+[ \t]*"," ").Trim();
    internal static int Match(string s,string needle,int start,int length,bool previous,bool sensitive)
    {
        if(needle.Length==0||s.Length==0)return -1;
        var mode=sensitive?StringComparison.Ordinal:StringComparison.OrdinalIgnoreCase;
        int pos=previous?(start<=0?-1:s.LastIndexOf(needle,Math.Min(s.Length-1,start-1),mode)):s.IndexOf(needle,Math.Min(s.Length,start+length),mode);
        if(pos>=0)return pos;
        return previous?s.LastIndexOf(needle,mode):s.IndexOf(needle,mode);
    }
    void Find(bool previous)
    {
        int index=Match(text.Text,query.Text,text.SelectionStart,text.SelectionLength,previous,strict.IsChecked==true);
        if(index<0){info.Text="没有匹配项";return;}
        text.Focus();text.Select(index,query.Text.Length);text.ScrollToLine(text.GetLineIndexFromCharacterIndex(index));HighlightWords(true);info.Text="已找到匹配文字";
    }
    void UpdatePosition()
    {
        int row=text.GetLineIndexFromCharacterIndex(text.CaretIndex);
        int col=row<0?0:text.CaretIndex-text.GetCharacterIndexFromLineIndex(row);
        position.Text=$"{text.Text.Length:N0} 字符    已选 {text.SelectionLength:N0}"+(P.LineNumbers?$"    行 {row+1}    列 {col+1}":"");
    }
    void Copy(bool only)
    {
        string s=only?text.SelectedText:text.Text;
        if(s.Length==0){info.Text=only?"请选中要复制的文字":"没有可复制的文字";return;}
        try{Images.DeliverText(s);info.Text="已复制";}catch(Exception e){info.Text=e.Message;}
    }
    void SaveText(){
        var save=new SaveFileDialog{Filter="UTF-8 文本|*.txt|Unicode 文本|*.txt",FileName="识别结果"};
        if(save.ShowDialog(this)==true){WriteText(save.FileName,save.FilterIndex==1);info.Text="已保存";}
    }
    internal string Result=>text.Text;
}
