using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace PrismSnap;

// Localize presentation only. A ComboBox selection, MenuItem.Header and button
// Content keep their original identity. A translated choice must round-trip
// through the same preference and shortcut handlers as the Chinese one.
internal static partial class UiLanguage
{
    static readonly Lazy<Dictionary<string,string>> english=new(()=>ReadTable("English"));
    static readonly Lazy<Dictionary<string,string>> traditional=new(()=>english.Value.Keys.ToDictionary(k=>k,Han));
    static readonly ConditionalWeakTable<FrameworkElement,Original> originals=new();
    sealed class Original
    {
        internal readonly Dictionary<DependencyProperty,(string Source,string Display)> Values=new();
        internal readonly HashSet<DependencyProperty> Templates=new();
        internal bool Protected,IsSpace;
    }
    internal static string Current{get;private set;}="zh-CN";
    internal static int Count=>english.Value.Count;
    static bool initialized;
    static DataTemplate? compact;
    static DataTemplate? normal;
    internal static T Preserve<T>(T widget) where T:FrameworkElement
    {
        originals.GetOrCreateValue(widget).Protected=true;
        return UserContent.Keep(widget);
    }

    internal static TextBlock SpaceLabel(TextBlock element)
    {
        originals.GetOrCreateValue(element).IsSpace=true;return element;
    }
    static Dictionary<string,string> ReadTable(string table)
    {
        var dict=new Dictionary<string,string>(StringComparer.Ordinal);
        using var r=new StreamReader(typeof(UiLanguage).Assembly.GetManifestResourceStream("PrismSnap."+table+".tsv")!);
        while(r.ReadLine() is string row){
            if(row.Length==0)continue;
            var parts=row.Split('\t');
            if(parts.Length!=2||string.IsNullOrWhiteSpace(parts[1]))throw new InvalidDataException(table+" / "+parts[0]);
            dict.Add(parts[0],parts[1]);
        }
        return dict;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int LCMapStringEx(string locale,uint flags,string input,int count,[Out] char[] output,int max,IntPtr version,IntPtr reserved,IntPtr sort);
    static string Han(string text)
    {
        text=text.Replace("屏幕截图","螢幕擷取").Replace("截图","擷取").Replace("截屏","擷取螢幕").Replace("录屏","錄影")
            .Replace("录制","錄製").Replace("显示器","顯示器").Replace("屏幕","螢幕").Replace("视频","影片").Replace("音频","音訊")
            .Replace("文件夹","資料夾").Replace("文件","檔案").Replace("默认","預設").Replace("打印","列印")
            .Replace("目录","目錄").Replace("电脑","電腦").Replace("设置","設定").Replace("路径","路徑")
            .Replace("鼠标","滑鼠").Replace("光标","游標").Replace("窗口","視窗").Replace("剪贴板","剪貼簿")
            .Replace("快捷键","快速鍵").Replace("托盘","通知區域").Replace("复制","複製").Replace("粘贴","貼上")
            .Replace("贴图","釘選").Replace("悬浮栏","工具列").Replace("保存","儲存")
            .Replace("识别","辨識").Replace("预览","預覽").Replace("自定义","自訂").Replace("新建","新增")
            .Replace("导出","匯出").Replace("导入","匯入").Replace("摄像头","攝影機").Replace("打开","開啟")
            .Replace("拖动","拖曳").Replace("单击","按一下").Replace("双击","按兩下").Replace("撤销","復原").Replace("软件","軟體")
            .Replace("加载","載入").Replace("信息","資訊").Replace("分辨率","解析度").Replace("全屏","全螢幕").Replace("工作区","工作區");
        char[] buffer=new char[text.Length*2+6];
        int n=LCMapStringEx("zh-CN",0x04000000,text,text.Length,buffer,buffer.Length,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
        return n>0?new string(buffer,0,n):text;
    }
    internal static string Readable(string locale,string value)=>locale switch{
        "zh-TW"=>Han(value),"zh-CN"=>value,_=>For(locale,value)
    };
    internal static string Text(string value)=>For(Current,value);
    static string For(string locale,string value)
    {
        if(locale=="zh-CN"||string.IsNullOrEmpty(value)||!value.Any(c=>c>='\u3400'&&c<='\u9fff'))return value;
        string key=value.Trim();
        string? Direct(string term){
            if(locale=="zh-TW"&&traditional.Value.TryGetValue(term,out var han))return han;
            if(locale!="zh-TW"&&english.Value.TryGetValue(term,out var en))
                return locale=="en"?en:Regional.Instance.Text(locale,en);
            string cmd=CaptureLocale.Translate(locale,term);
            return cmd==term?null:cmd;
        }
        string Local(string term)=>For(locale,term);
        string? selected=Direct(key);
        if(selected==null){
            if(key.EndsWith("   ·   棱镜截图"))selected=Local(key[..^11])+"   ·   PrismSnap";
            else if(key.EndsWith("   —   棱镜截图"))selected=key[..^11]+"   —   PrismSnap";
            else if(key.EndsWith("…")&&Direct(key[..^1]) is {} first)selected=first+"…";
            else if(key.EndsWith(" ▾")&&Direct(key[..^2]) is {} item)selected=item+" ▾";
            else if(key.StartsWith("工作区 ")&&int.TryParse(key[4..],out int slot))selected=Local("工作区")+" "+slot;
            else if(key.Contains('\n'))selected=string.Join("\n",key.Split('\n').Select(Local));
            else if(Regex.IsMatch(key,@"^屏幕 [0-9]+"))selected=Local("屏幕")+key[2..];
            else if(key.Contains("  "))selected=string.Join("  ",key.Split("  ").Select(Local));
            else return value;
        }
        int offset=value.IndexOf(key,StringComparison.Ordinal);
        return value[..offset]+selected+value[(offset+key.Length)..];
    }
    sealed class CaptionConverter:IValueConverter
    {
        public object Convert(object obj,Type target,object parameter,CultureInfo culture)=>obj is string s?Text(s):obj;
        public object ConvertBack(object obj,Type target,object parameter,CultureInfo culture)=>Binding.DoNothing;
    }
    static DataTemplate Template(bool small)
    {
        var t=new DataTemplate();
        var label=new FrameworkElementFactory(typeof(ContentPresenter));
        label.SetBinding(ContentPresenter.ContentProperty,new Binding{Converter=new CaptionConverter(),Mode=BindingMode.OneWay});
        label.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        if(small){
            var box=new FrameworkElementFactory(typeof(Viewbox));
            box.SetValue(Viewbox.StretchDirectionProperty,StretchDirection.DownOnly);
            box.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Left);
            box.AppendChild(label);t.VisualTree=box;
        }else t.VisualTree=label;
        return t;
    }
    static void SetTemplate(FrameworkElement target,DependencyProperty prop,bool small)
    {
        if(target.GetValue(prop)!=null&&(!originals.TryGetValue(target,out var tag)||!tag.Templates.Contains(prop)))return;
        if(Current=="zh-CN"){if(originals.TryGetValue(target,out var old)&&old.Templates.Remove(prop))target.ClearValue(prop);return;}
        if(BindingOperations.IsDataBound(target,prop))return;
        var template=small?compact:normal;
        if(target.GetValue(prop)==template)return;
        originals.GetOrCreateValue(target).Templates.Add(prop);
        target.SetCurrentValue(prop,template);
    }
    static void Write(FrameworkElement element,DependencyProperty prop)
    {
        if(element.GetValue(prop) is not string current||BindingOperations.IsDataBound(element,prop))return;
        string original=current;
        if(originals.TryGetValue(element,out var mark)&&mark.Values.TryGetValue(prop,out var past)&&past.Display==current)
            original=past.Source;
        string value=mark?.IsSpace==true?SpaceCaption(original):Text(original);
        if(current==value)return;
        originals.GetOrCreateValue(element).Values[prop]=(original,value);
        element.SetCurrentValue(prop,value);
    }
    static void Visit(FrameworkElement element)
    {
        if(element is Artboard board)board.FitTools(Current);
        if(element is UniformGrid {Name:"QuickActions"} grid)FitQuickActions(grid);
        bool known=originals.TryGetValue(element,out var mark);
        if((Current=="zh-CN"&&!known)||mark?.Protected==true||UserContent.Has(element))return;
        if(element is Window)Write(element,Window.TitleProperty);
        if(element.ToolTip is string)Write(element,FrameworkElement.ToolTipProperty);
        if(element is TextBlock b && b.TemplatedParent==null && b.ReadLocalValue(TextBlock.TextProperty) is string && b.Inlines.Count<=1)
            Write(b,TextBlock.TextProperty);
        if(element is ContentControl c && c.Content is string && c is ButtonBase or Label or ComboBoxItem or ToolTip or ListBoxItem)
            SetTemplate(c,ContentControl.ContentTemplateProperty,c is ButtonBase or ComboBoxItem);
        if(element is HeaderedContentControl {Header:string} h)SetTemplate(h,HeaderedContentControl.HeaderTemplateProperty,h is TabItem);
        if(element is HeaderedItemsControl {Header:string} menu)SetTemplate(menu,HeaderedItemsControl.HeaderTemplateProperty,false);
        if(element is ContentPresenter {TemplatedParent:ComboBox {IsEditable:false,DisplayMemberPath:""},Content:string} selected){
            // The selection box caches its template when the selection changes.
            // Set the presenter too so opening the list is never required.
            if(Current!="zh-CN"&&selected.ContentTemplate==null){
                originals.GetOrCreateValue(selected).Templates.Add(ContentPresenter.ContentTemplateProperty);
                selected.SetValue(ContentPresenter.ContentTemplateProperty,compact);
            }else if(mark?.Templates.Contains(ContentPresenter.ContentTemplateProperty)==true){
                if(Current=="zh-CN"){
                    selected.ClearValue(ContentPresenter.ContentTemplateProperty);
                    mark.Templates.Remove(ContentPresenter.ContentTemplateProperty);
                }else if(selected.ContentTemplate!=compact)selected.SetValue(ContentPresenter.ContentTemplateProperty,compact);
            }
        }
        if(element is ComboBox {IsEditable:false} cells){
            foreach(var cell in cells.Items.OfType<ComboBoxItem>().Where(ci=>ci.Content is string))
                SetTemplate(cell,ContentControl.ContentTemplateProperty,true);
        }
        if(element is ComboBox {IsEditable:false} combo&&combo.DisplayMemberPath==""&&combo.ItemTemplateSelector==null&&
            combo.Items.Count>0&&combo.Items.Cast<object>().All(x=>x is string))
            SetTemplate(combo,ItemsControl.ItemTemplateProperty,true);
    }
    internal static void Apply(DependencyObject? element)
    {
        if(element==null)return;
        if(element is FrameworkElement fe){
            if(UserContent.Has(fe)||(originals.TryGetValue(fe,out var marker)&&marker.Protected))return;
            Visit(fe);
        }
        if(element is TextBlock or TextBox or RichTextBox or PasswordBox or Image)return;
        if(element is Visual){
            int n=VisualTreeHelper.GetChildrenCount(element);
            var children=new DependencyObject[n];
            for(int i=0;i<n;i++)children[i]=VisualTreeHelper.GetChild(element,i);
            foreach(var child in children)Apply(child);
        }
    }
    internal static void Change(string code)
    {
        Snip.Caption=Text;
        if(!initialized){
            EventManager.RegisterClassHandler(typeof(FrameworkElement),FrameworkElement.LoadedEvent,new RoutedEventHandler((obj,_)=>{
                if(obj is Window or ContextMenu && Current!="zh-CN")Apply((FrameworkElement)obj);
                else if(obj is FrameworkElement element)Visit(element);
            }),true);
            // WPF skips Loaded on branches with no local subscriptions. A first
            // arrange also covers elements realized later (tabs and popups).
            EventManager.RegisterClassHandler(typeof(FrameworkElement),FrameworkElement.SizeChangedEvent,new SizeChangedEventHandler((obj,e)=>{
                if(Current!="zh-CN"&&obj is FrameworkElement element)Visit(element);
            }),true);
            initialized=true;
        }
        if(Current==code)return;
        Current=code;
        compact=code=="zh-CN"?null:Template(true);
        normal=code=="zh-CN"?null:Template(false);
        if(Application.Current!=null)
            foreach(var win in Application.Current.Windows.OfType<Window>().Where(w=>w.IsVisible).ToList()){
                Apply(win);win.UpdateLayout();
            }
    }
}

// Native message boxes use the OS for button captions.
internal static class MessageBox
{
    internal static System.Windows.Forms.DialogResult Show(string text,string title,System.Windows.Forms.MessageBoxButtons buttons,System.Windows.Forms.MessageBoxIcon icon)=>
        System.Windows.Forms.MessageBox.Show(UiLanguage.Text(text),UiLanguage.Text(title),buttons,icon);
    internal static MessageBoxResult Show(Window? owner,string text,string title="棱镜截图",
        MessageBoxButton buttons=MessageBoxButton.OK,MessageBoxImage image=MessageBoxImage.None,
        MessageBoxResult choice=MessageBoxResult.None)=>owner==null?Show(text,title,buttons,image,choice):
        System.Windows.MessageBox.Show(owner,UiLanguage.Text(text),UiLanguage.Text(title),buttons,image,choice);
    internal static MessageBoxResult Show(string text,string title="棱镜截图",MessageBoxButton buttons=MessageBoxButton.OK,
        MessageBoxImage image=MessageBoxImage.None,MessageBoxResult choice=MessageBoxResult.None)=>
        System.Windows.MessageBox.Show(UiLanguage.Text(text),UiLanguage.Text(title),buttons,image,choice);
}
