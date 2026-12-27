using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using System.Threading.Tasks;
using static PrismSnap.Kit;
namespace PrismSnap;

internal sealed partial class PageStudio:Window
{
    readonly Desk desk;
    readonly App app;
    Preferences P=>app.P;
    readonly List<PageSource> pages=new();
    readonly ListBox list=new(){SelectionMode=SelectionMode.Extended,BorderThickness=new Thickness(0),Background=Brushes.White};
    readonly ContentControl editor=new();
    readonly TextBlock count=T("",13,Teal,true),status=T("",12,Muted);
    readonly Button execute,compose;
    readonly ComboBox output,format,alignment,compression;
    readonly TextBox gap=BoxText("12"),scale=BoxText("100"),columns=BoxText("2"),prefix=BoxText("页面"),serial=BoxText("1"),step=BoxText("1"),digits=BoxText("3"),quality=BoxText("95"),heading=BoxText(""),back=BoxText("#FFFFFF");
    readonly CheckBox title=Flag("显示文件名"),number=Flag("添加序号"),shadow=Flag("图片投影"),uniform=Flag("统一尺寸"),duplex=Flag("扫描双面"),reverse=Flag("背面倒序"),
        angle=Flag("自动纠偏"),contrast=Flag("自动对比度"),gamma=Flag("自动伽马"),currentOnly=Flag("仅处理选中的项目"),remember=Flag("记住计数器"),skip=Flag("跳过已有文件",true),gray=Flag("转为灰度图");
    readonly FrameworkElement contactOptions,numberOptions,tiffOptions;
    readonly StackPanel body;
    readonly bool scanning;
    bool dirty,preview,loading;
    string family="Microsoft YaHei UI";int fontSize=17;bool bold=true;
    PageSource? Active=>list.SelectedIndex>=0&&list.SelectedIndex<pages.Count?pages[list.SelectedIndex]:null;
    static TextBox BoxText(string text)=>new(){Text=text,MinWidth=54,Padding=new Thickness(6,4,6,4)};
    static CheckBox Flag(string text,bool value=false)=>new(){Content=text,IsChecked=value,Margin=new Thickness(0,6,9,4),VerticalAlignment=VerticalAlignment.Center};
    static ComboBox Pick(string[] labels,int index=0)=>new(){ItemsSource=labels,SelectedIndex=Math.Max(0,index),MinHeight=30};
    static UIElement Field(string text,FrameworkElement input)
    {
        var title=T(text,12,Muted);title.Width=74;
        var row=new DockPanel();row.Children.Add(title);row.Children.Add(input);return row.Space(0,5,0,3);
    }
    public PageStudio(Desk owner,App application,IEnumerable<PageSource> items,int action)
    {
        app=application;desk=owner;scanning=action==6;
        if(owner.IsVisible)Owner=owner;
        if(!scanning)foreach(var item in items){pages.Add(item);item.Board.Changed+=()=>dirty=true;}
        Title=scanning?"扫描与整理   ·   棱镜截图":"批量处理   ·   棱镜截图";
        Background=B("#F2F6F8");Icon=App.Mark;FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");FontSize=13;
        Width=Math.Min(1390,SystemParameters.WorkArea.Width);Height=Math.Min(866,SystemParameters.WorkArea.Height);
        MinWidth=Math.Min(925,SystemParameters.WorkArea.Width);MinHeight=Math.Min(580,SystemParameters.WorkArea.Height);
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        if(App.Testing){Opacity=0;ShowActivated=false;ShowInTaskbar=false;}
        var root=new DockPanel();
        var controls=Row(Btn("添加文件…",async()=>await Open()),Btn("从扫描仪获取…",Scan),Btn("剪贴板",Paste),Rule(),
            Btn("撤销",()=>Edit("undo")),Btn("重做",()=>Edit("redo")),Btn("纠偏",()=>Edit("deskew")),Btn("调整",()=>Edit("color")),Btn("裁剪",()=>Edit("crop")),Btn("提取选区",Extract),Dropdown("更多",Extra));
        var top=new DockPanel{Background=Brushes.White};
        var logo=Row(Logo(25),T(scanning?"扫描与整理":"批量处理",17,Ink,true).Space(9),Rule().Space(18,0,8)).Space(16,10,0,10);
        DockPanel.SetDock(logo,Dock.Left);top.Children.Add(logo);
        top.Children.Add(new Viewbox{Child=controls,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,8,15,8)});
        DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        status.TextWrapping=TextWrapping.Wrap;status.Text="从左侧选择图片，在中央编辑。拖动缩略图可调整顺序。";
        DockPanel.SetDock(status,Dock.Bottom);root.Children.Add(status.Space(17,8,18,10));
        var frame=new Grid{Margin=new Thickness(10,10,10,0)};
        frame.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(192)});
        frame.ColumnDefinitions.Add(new ColumnDefinition());
        frame.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(237)});
        var left=new DockPanel();
        var listHeader=Row(count,Btn("全选",()=>list.SelectAll()),Btn("反选",InvertSelection));DockPanel.SetDock(listHeader,Dock.Top);left.Children.Add(listHeader);
        var listFooter=Col(Row(Btn("上移",()=>Move(-1)),Btn("下移",()=>Move(1)),Btn("移除",()=>Remove(false))),
            Row(Btn("仅留选中",()=>Remove(true)),Btn("重命名",Rename)));
        DockPanel.SetDock(listFooter,Dock.Bottom);left.Children.Add(listFooter);left.Children.Add(list);
        frame.Children.Add(Box(left,"White",10,7));Grid.SetColumn(editor,1);frame.Children.Add(editor.Space(8,0,8));
        output=Pick(new[]{"纵向拼接","横向拼接","多页 PDF","批量打印","按编号逐张导出","多页 TIFF","发送到编辑器","网格拼图","邮件草稿 · 多附件"},action);
        format=Pick(ImageCodec.ExportTypes.Select(x=>x.ToUpperInvariant()).ToArray(),Array.IndexOf(ImageCodec.ExportTypes,P.Format));
        compression=Pick(new[]{"ZIP 无损","LZW 无损","不压缩","G3 传真黑白","G4 传真黑白","JPEG 有损"});
        alignment=Pick(new[]{"起始对齐","居中","末端对齐"},1);
        contactOptions=Col(Field("间距 px",gap),Field("缩放 %",scale),Field("网格列数",columns),Field("位置",alignment),Field("背景色",back),Field("标题",heading),
            Row(title,number),Row(shadow,uniform),Btn("标题字体…",FontDialog));
        prefix.Text=P.PagePrefix;serial.Text=P.PageCounter.ToString();step.Text=P.PageStep.ToString();digits.Text=P.PageDigits.ToString();remember.IsChecked=P.KeepCounter;
        numberOptions=Col(Field("格式",format),Field("模板",prefix),Field("起始编号",serial),Field("增量",step),Field("位数",digits),Field("质量",quality),lossless,sharpYuv,skip,remember,openDirectory,Btn("重置编号",ResetCount));
        format.SelectionChanged+=(_,_)=>EncodingFields();lossless.Click+=(_,_)=>EncodingFields();
        tiffOptions=Col(Field("压缩",compression),Field("JPEG 质量",tiffQuality));
        tiffQuality.IsEnabled=false;compression.SelectionChanged+=(_,_)=>tiffQuality.IsEnabled=compression.SelectedIndex==5;
        body=Col(T("输出",15,Ink,true).Space(0,0,0,9),output,currentOnly,gray,contactOptions,numberOptions,tiffOptions);
        var extras=ScanInputs();
        body.Children.Add(extras);body.Children.Add(quickSave);quickSave.Click+=(_,_)=>SaveJoined();
        var right=new DockPanel();
        execute=Btn("处理",Execute,"primary");execute.MinHeight=36;
        compose=Btn("预览结果",Preview);var footer=Col(compose,execute.Space(0,6),Btn("取消",Close).Space(0,5)).Space(0,10);
        DockPanel.SetDock(footer,Dock.Bottom);right.Children.Add(footer);
        right.Children.Add(new ScrollViewer{Content=body,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var card=Box(right,"White",10,12);Grid.SetColumn(card,2);frame.Children.Add(card);
        root.Children.Add(frame);Content=root;
        list.SelectionChanged+=(_,_)=>{if(!loading)RefreshEditor();};
        list.AllowDrop=true;list.Drop+=async(_,e)=>{
            if(e.Data.GetData(DataFormats.FileDrop) is string[] files){await Import(files);e.Handled=true;}
        };
        output.SelectionChanged+=(_,_)=>Mode();
        foreach(var flag in new[]{gray,currentOnly,number,title,shadow,uniform})flag.Click+=(_,_)=>{if(preview)Preview();};
        Closing+=(_,e)=>{
            if(!App.Testing&&dirty&&pages.Count>0&&MessageBox.Show(this,"关闭后会放弃尚未输出的页面。确认关闭？","批量处理",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)e.Cancel=true;
            if(!e.Cancel)RememberScanSettings();
        };
        PreviewKeyDown+=(_,e)=>{
            if(Keyboard.FocusedElement is TextBox)return;
            if(e.Key==Key.S&&Keyboard.Modifiers==ModifierKeys.Control){Execute();e.Handled=true;}
            if(e.Key==Key.O&&Keyboard.Modifiers==ModifierKeys.Control){_=Open();e.Handled=true;}
        };
        Mode();Refresh(0);
    }
    void Mode(){
        int mode=output.SelectedIndex;
        contactOptions.Visibility=mode is 0 or 1 or 7 or 2 or 3?Visibility.Visible:Visibility.Collapsed;
        foreach(FrameworkElement opt in new FrameworkElement[]{gap,columns,scale,alignment})((FrameworkElement)opt.Parent).Visibility=mode is 2 or 3?Visibility.Collapsed:Visibility.Visible;
        uniform.Visibility=mode is 2 or 3?Visibility.Collapsed:Visibility.Visible;
        numberOptions.Visibility=mode is 4 or 8?Visibility.Visible:Visibility.Collapsed;
        quickSave.Visibility=mode is 0 or 1 or 7?Visibility.Visible:Visibility.Collapsed;EncodingFields();
        tiffOptions.Visibility=mode==5?Visibility.Visible:Visibility.Collapsed;
        columns.IsEnabled=mode==7;
        compose.Content=mode is 2 or 3?"页面与页脚设置…":"预览结果";
        execute.Content=mode switch{0 or 1 or 7=>"生成并打开",2=>"保存 PDF…",3=>"打印预览…",4=>"选择目录并导出…",5=>"保存多页 TIFF…",8=>"制作本地草稿…",_=>"发到编辑器"};
        if(preview)RefreshEditor();
    }
    object[] Extra()=>new object[]{
        Item("向左旋转",()=>Edit("rotateleft")),Item("向右旋转",()=>Edit("rotate")),Item("手动校正倾角…",()=>Edit("angle")),
        Item("自动去白边",()=>Edit("trim.white")),Item("自动对比度",()=>Edit("enhance")),Item("自动伽马",()=>Edit("gamma.auto")),
        Item("调整光照…",()=>Edit("illumination")),Item("调整尺寸…",()=>Edit("resize")),Item("复制到剪贴板",()=>Edit("copy")),
        Item("插入文字",()=>Edit("text")),Item("画笔",()=>Edit("pen")),Item("橡皮擦",()=>Edit("eraser")),Item("模糊",()=>Edit("blur")),
        Item("适合宽度",()=>Edit("fitwidth")),Item("适合窗口",()=>Edit("fit")),Item("实际大小",()=>Edit("100")),
        Item("放大",()=>Edit("+")),Item("缩小",()=>Edit("-")),Item("平移与滚动",()=>Edit("pan")),Item("绘图窗口…",PageDraw),Item("刷新缩略图",()=>Refresh(list.SelectedIndex)),Item("全部移除",()=>{if(pages.Count>0&&MessageBox.Show(this,"从本次列表移除所有图片吗？","整理页面",MessageBoxButton.YesNo)==MessageBoxResult.Yes){pages.Clear();Refresh(0);}})};
    void RefreshEditor(){
        preview=false;
        if(Active is {} p)editor.Content=p.Board;
        else{var help=T(scanning?"添加扫描件或导入已有页面":"添加图片、PDF 或多页 TIFF 开始",15,Muted,true);help.HorizontalAlignment=HorizontalAlignment.Center;editor.Content=help;}
        count.Text=$"{pages.Count} 张";execute.IsEnabled=compose.IsEnabled=pages.Count>0;
    }
    void Refresh(int index)
    {
        loading=true;list.Items.Clear();
        for(int i=0;i<pages.Count;i++){
            var page=pages[i];var picture=new Image{Source=page.Render(),Height=72,Stretch=Stretch.Uniform,Width=133};
            var caption=UiLanguage.Preserve(T($"{i+1:00}   {page.Title}",12,Ink,true));caption.TextTrimming=TextTrimming.CharacterEllipsis;caption.MaxWidth=142;
            var row=new ListBoxItem{Tag=page,Content=Col(Box(picture,"#EEF2F4",6,5,false),caption.Space(3,6,0,4)),Margin=new Thickness(0,2,0,4),AllowDrop=true,ToolTip=UiLanguage.Preserve(T(page.Title))};
            Point? origin=null;PageTransfer? group=null;
            row.PreviewMouseLeftButtonDown+=(_,e)=>{
                origin=e.GetPosition(this);
                group=TakePages(page);
            };
            row.PreviewMouseMove+=(_,e)=>{
                if(e.LeftButton!=MouseButtonState.Pressed){origin=null;return;}
                if(origin is not {} start||(e.GetPosition(this)-start).Length<6)return;
                origin=null;DragDrop.DoDragDrop(row,new DataObject(typeof(PageTransfer),group??TakePages(page)),DragDropEffects.Move);group=null;
            };
            row.Drop+=(_,e)=>{
                if(!e.Data.GetDataPresent(typeof(PageTransfer)))return;
                e.Effects=DropPages(e.Data,page)?DragDropEffects.Move:DragDropEffects.None;
                e.Handled=true;
            };
            list.Items.Add(row);
        }
        if(pages.Count>0)list.SelectedIndex=Math.Clamp(index,0,pages.Count-1);
        if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
        loading=false;RefreshEditor();
    }
    sealed record PageTransfer(PageStudio Owner,PageSource Anchor,PageSource[] Pages);
    PageTransfer TakePages(PageSource item)
    {
        var group=Selected();
        return new(this,item,group.Contains(item)?group.ToArray():new[]{item});
    }
    void Reselect(PageSource anchor,IEnumerable<PageSource> selected)
    {
        int index=pages.IndexOf(anchor);
        dirty=true;Refresh(index);
        loading=true;
        try{
            foreach(var p in selected){
                int at=pages.IndexOf(p);
                if(at>=0&&at!=index)list.SelectedItems.Add(list.Items[at]);
            }
        }finally{loading=false;}
        RefreshEditor();
    }
    bool DropPages(IDataObject data,PageSource target)
    {
        if(data.GetData(typeof(PageTransfer)) is not PageTransfer group||!ReferenceEquals(group.Owner,this)
            ||!pages.Contains(target)||!group.Pages.Contains(group.Anchor)||group.Pages.Contains(target)
            ||group.Pages.Any(x=>!pages.Contains(x)))return false;
        bool down=pages.IndexOf(group.Anchor)<pages.IndexOf(target);
        var batch=pages.Where(group.Pages.Contains).ToList();
        pages.RemoveAll(p=>batch.Contains(p));
        int at=pages.IndexOf(target)+(down?1:0);
        pages.InsertRange(at,batch);Reselect(group.Anchor,batch);return true;
    }
    void Move(int delta)
    {
        if(delta is not (1 or -1)||Active is not {} anchor)return;
        var group=Selected().ToHashSet();
        bool changed=false;
        // Traverse towards the tail for upward moves (towards the head when
        // moving down), so disjoint selections retain their internal order.
        for(int i=delta<0?1:pages.Count-2;i>=0&&i<pages.Count;i-=delta){
            if(!group.Contains(pages[i])||group.Contains(pages[i+delta]))continue;
            (pages[i],pages[i+delta])=(pages[i+delta],pages[i]);changed=true;
        }
        if(changed)Reselect(anchor,group);
    }
    void InvertSelection(){var old=list.SelectedItems.Cast<object>().ToHashSet();list.UnselectAll();foreach(var item in list.Items)if(!old.Contains(item))list.SelectedItems.Add(item);}
    List<PageSource> Selected(){
        var set=list.SelectedItems.OfType<ListBoxItem>().Select(i=>i.Tag).ToHashSet();
        return pages.Where(p=>set.Contains(p)).ToList();
    }
    void Remove(bool others){
        var s=Selected();if(s.Count==0)return;int active=list.SelectedIndex;
        if(!App.Testing&&pages.Any(p=>(p.Board.Dirty||dirty)&&s.Contains(p)!=others)&&MessageBox.Show(this,"要移除尚未保存的页面吗？","移除页面",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        pages.RemoveAll(x=>s.Contains(x)!=others);Refresh(active);
    }
    void Rename(){
        var p=Active;if(p==null)return;var name=Input(this,"重命名","仅更改本次输出中的标题",p.Title);
        if(string.IsNullOrWhiteSpace(name))return;var at=list.SelectedIndex;pages[at]=p with{Title=name};dirty=true;Refresh(at);
    }
    void Edit(string command){
        if(preview)RefreshEditor();
        if(Active==null)return;
        Active.Board.AdjustPage(command);if(Active.Board.Dirty)dirty=true;
    }
    void Extract(){
        if(Active is not {} p||!p.Board.HasArea){status.Text="先在页面中选择要提取的区域。";return;}
        int next=list.SelectedIndex+1;pages.Insert(next,New(p.Title+" · 选区",p.Board.SelectionOrAll()));dirty=true;Refresh(next);
    }
    void FontDialog(){
        using var selector=new System.Windows.Forms.FontDialog{MinSize=6,MaxSize=160,ShowEffects=false};
        if(selector.ShowDialog()!=System.Windows.Forms.DialogResult.OK)return;
        family=selector.Font.Name;fontSize=(int)Math.Round(selector.Font.SizeInPoints*4d/3);bold=selector.Font.Bold;
        if(preview)Preview();
    }
    PageSource New(string name,BitmapSource b)
    {
        var board=new Artboard(b);board.Configure(P,true);
        board.Changed+=()=>{dirty=true;};
        return new PageSource(name,board);
    }
    async Task Open(){
        var file=new OpenFileDialog{Title="添加图片或文档",Multiselect=true,Filter="图像与文档|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.tif;*.tiff;*.tga;*.pcx;*.prism;*.fsc;*.fscx;*.pdf;*.ico;*.avif;*.jp2;*.psd;*.jxl;"+Images.RawPatterns+"|所有文件|*.*"};
        if(file.ShowDialog(this)==true)await Import(file.FileNames);
    }
    async Task Import(string[] paths)
    {
        if(loading)return;
        int first=pages.Count;loading=true;
        try{
            foreach(var file in paths){
                status.Text="正在加载 "+Path.GetFileName(file);
                var frames=await PageIO.Read(file);
                for(int n=0;n<frames.Count;n++)pages.Add(New(Path.GetFileName(file)+(frames.Count>1?$" · {n+1}":""),frames[n]));
            }
            status.Text=$"新加入 {pages.Count-first} 页";
        }catch(Exception ex){Warn(ex.GetBaseException().Message);}finally{loading=false;Refresh(first);}
    }
    void Paste(){if(Images.Paste() is {} img){pages.Add(New("剪贴板",img));dirty=true;Refresh(pages.Count-1);}}
    void Scan()
    {
        try{ScanPair(Acquire,()=>MessageBox.Show(this,"请翻转原稿，确认后扫描背面。","双面扫描",MessageBoxButton.OKCancel)==MessageBoxResult.OK);}
        catch(Exception ex){Warn(ex.GetBaseException().Message);}
    }
    void ScanPair(Func<BitmapSource?> acquire,Func<bool> turn){
            ValidateAdjustments();if(acquire() is not {} front)return;
            var p=New($"扫描 {pages.Count+1:000}",front);Correct(p);pages.Add(p);dirty=true;Refresh(pages.Count-1);
            if(duplex.IsChecked==true&&turn()&&acquire() is {} other){
                var q=New($"扫描 {pages.Count+1:000}",other);Correct(q);pages.Add(q);Refresh(pages.Count-1);
            }
    }
    void Correct(PageSource p)
    {
        if(angle.IsChecked==true)p.Board.AdjustPage("deskew");
        if(contrast.IsChecked==true)p.Board.ScanContrast(Int(contrastLevel,-100,100));
        if(gamma.IsChecked==true)p.Board.AdjustPage("gamma.manual",GammaInput(gammaLevel));
    }
    void ValidateAdjustments(){
        if(contrast.IsChecked==true)Int(contrastLevel,-100,100);
        if(gamma.IsChecked==true)GammaInput(gammaLevel);
    }
    void Enhance(){
        try{ValidateAdjustments();}catch(ArgumentException ex){status.Text=ex.Message;return;}
        if(angle.IsChecked!=true&&contrast.IsChecked!=true&&gamma.IsChecked!=true){status.Text="请先选择自动纠偏、对比度或伽马。";return;}
        var selected=Selected();foreach(var item in selected)Correct(item);Refresh(list.SelectedIndex);status.Text=$"已校正 {selected.Count} 页。";
    }
    void Duplex(){
        string? answer=Input(this,"双面重排","请先依次放入正面和背面，输入其中正面页数。",(pages.Count/2).ToString());
        if(!int.TryParse(answer,out int n)||n<=0||n>=pages.Count)return;
        var ordered=PageIO.Interleave(pages.Take(n).ToArray(),pages.Skip(n).ToArray(),reverse.IsChecked==true).ToArray();
        pages.Clear();pages.AddRange(ordered);dirty=true;Refresh(0);
    }
    static int Int(TextBox box,int lo,int hi)=>int.TryParse(box.Text,out int n)&&n>=lo&&n<=hi?n:throw new ArgumentException($"请输入 {lo} 至 {hi} 之间的数值。");
    ContactOptions Layout()=>new(output.SelectedIndex,Int(gap,0,2000),Int(columns,1,64),Int(scale,1,800),back.Text,family,fontSize,bold,number.IsChecked==true,title.IsChecked==true,shadow.IsChecked==true,heading.Text,alignment.SelectedIndex,uniform.IsChecked==true);
    List<PageSource> Target(){
        var s=currentOnly.IsChecked==true?Selected():pages;
        if(s.Count==0)throw new ArgumentException("请选择要处理的图片。");
        return s;
    }
    BitmapSource Render(PageSource page)=>GrayMaybe(page.Render());
    BitmapSource GrayMaybe(BitmapSource b)=>gray.IsChecked==true?Artboard.Gray(b):b;
    void Preview(){
        try{
            var items=Target();
            if(output.SelectedIndex is 2 or 3){SheetPrint.Show(this,items.Select(DocumentPage).ToList(),items.Select(i=>i.Title).ToArray(),pdf:output.SelectedIndex==2);return;}
            var img=output.SelectedIndex is 0 or 1 or 7?GrayMaybe(ContactSheet.Compose(items,Layout(),1450)):Render(Active??items[0]);
            var previewImage=new Image{Source=img,Stretch=Stretch.Uniform};
            editor.Content=Box(previewImage,"#E5ECF1",10,17,false);preview=true;
            status.Text="预览已更新。选择左侧缩略图即可继续编辑。";
        }catch(Exception ex){Warn(ex.GetBaseException().Message);}
    }
    Func<OpenFolderDialog,string?>? OutputFolder {get;set;}
    void Execute()
    {
        try
        {
            var items=Target();
            switch(output.SelectedIndex)
            {
                case 0:case 1:case 7:desk.Add(GrayMaybe(ContactSheet.Compose(items,Layout())));break;
                case 2:case 3:Preview();return;
                case 5:
                    var file=new SaveFileDialog{Filter="多页 TIFF|*.tif",FileName="文档"};
                    if(file.ShowDialog(this)!=true)return;
                    if(compression.SelectedIndex==5)PageIO.JpegTiff(file.FileName,items.Select(Render).ToArray(),Int(tiffQuality,1,100));
                    else PageIO.MultiTiff(file.FileName,items.Select(Render).ToArray(),new[]{TiffCompressOption.Zip,TiffCompressOption.Lzw,TiffCompressOption.None,TiffCompressOption.Ccitt3,TiffCompressOption.Ccitt4}[compression.SelectedIndex]);
                    app.Remember(file.FileName);break;
                case 8:MailPages(items);return;
                case 4:
                    var choose=new OpenFolderDialog{Title="选择输出目录",InitialDirectory=P.Folder};
                    var folder=OutputFolder!=null?OutputFolder(choose):choose.ShowDialog(this)==true?choose.FolderName:null;
                    if(string.IsNullOrEmpty(folder))return;
                    var result=NumberExport(folder,items);
                    if(openDirectory.IsChecked==true)app.Explore(folder);
                    app.Notify($"已导出 {result.Count} 页到 {folder}");break;
                default:foreach(var item in items)desk.Add(Render(item));break;
            }
            RememberScanSettings();if(items.Count==pages.Count){dirty=false;Close();}else status.Text=$"已处理 {items.Count} 页。";
        }catch(Exception ex){Warn(ex.GetBaseException().Message);}
    }
}
