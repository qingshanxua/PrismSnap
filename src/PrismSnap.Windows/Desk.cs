using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static PrismSnap.Kit;

namespace PrismSnap;
internal sealed partial class Desk : Window
{
    internal sealed class Document(Artboard board, string title, string space, string? path)
    {
        public Artboard Editor = board;
        public string Title = title, Space = space;
        public string? Path = path;
        public RawPreview.Kind ImportSource = RawPreview.Kind.Camera;
        string RawHint=>ImportSource==RawPreview.Kind.Camera?"":"   ·  "+RawName(ImportSource);
        public string? RawBadge=>Path!=null&&Images.CameraSource(Path)?
            (ImportSource switch{RawPreview.Kind.Camera=>"RAW",RawPreview.Kind.Jpeg=>"JPEG",_=>"CFA"}):null;
        public string Tooltip=>Path==null?Title:RawBadge!=null?Title+"\n"+Path:Path;
        public string RawTitle(string filename)=>System.IO.Path.GetFileName(filename)+RawHint+"   ·  "+UiLanguage.Text("RAW 只读");
        public string? FinishTo;
        public FrameSet? Frames;
        public bool Dirty=>Frames?.Dirty??Editor.Dirty;
    }
    readonly App app;
    Preferences P => app.P;
    internal readonly List<Document> Docs = new();
    internal Document? Current;
    readonly ContentControl body = new();
    readonly StackPanel tabs = Row();
    readonly StackPanel workStrip=Row();
    readonly StackPanel tools = Row();
    readonly TextBlock space = UiLanguage.SpaceLabel(T("", 13, Teal, true));
    readonly ScrollViewer strip;
    readonly Grid root = new();
    readonly List<(Button Control,string Name,string Icon)> primaryTools=new();
    internal void QuickSave(bool ask=false,bool project=false)
    {
        var d=Current;if(d==null||!Save(d,ask,project))return;
        if(d.Dirty)return;
        if(P.AfterSave==1)CloseDoc(d);
        else if(P.AfterSave==2)Close();
        else if(P.AfterSave==3)WindowState=WindowState.Minimized;
    }
    int serial;
    bool confirmed;
    string Folder
    {
        get => WorkspaceLocation(P.Space,false);
        set { P.Spaces[P.Space] = value; }
    }
    internal Desk(App app)
    {
        this.app = app; root.Background = B("#F3F6F8");
        Title = "棱镜截图   ·   PrismSnap"; Icon = App.Mark; Background = B("#F3F6F8");
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"); FontSize = 14; Foreground = B(Ink);
        UseLayoutRounding = true; TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var work = SystemParameters.WorkArea; MinWidth = Math.Min(860, work.Width); MinHeight = Math.Min(560, work.Height);
        Width = Math.Min(work.Width, 1280); Height = Math.Min(work.Height, 824);
        if (!App.Testing&&(work.Width < 1150 || work.Height < 740)) WindowState = WindowState.Maximized;
        var header = new DockPanel { LastChildFill = true, Background = Brushes.White };
        var right = Row(Btn(Glyph("settings", 19), () => app.Settings(this), "flat", "设置与快捷键").Space(2, 0, 8),
             Btn(Label("rect", "截图", "White", 19), () => app.EditorCapture(), "primary", "截图到新标签  Q"), Dropdown(Glyph("down", 15, "White"), app.EditorCaptureItems, "primary", "更多截图方式").Space(2));
        ((Button)right.Children[1]).Name="NewTabCapture";
        ((Button)right.Children[2]).Name="NewTabModes";
        foreach (Button b in right.Children) b.Height = 34;
        ((Button)right.Children[2]).Padding = new Thickness(6);
        DockPanel.SetDock(right, Dock.Right); header.Children.Add(right);
        var logo = Row(Logo(27), T("棱镜截图", 16, Ink, true).Space(9), Rule(20).Space(21, 0, 13));
        var menus = Row(logo, Dropdown("文件", FileItems), Dropdown("图像", ImageItems), Dropdown("效果", Effects), Dropdown("批处理", BatchItems),
            Dropdown("发送到", SendItems), Dropdown("工具", app.ToolItems), Btn(Label("rec", "录屏", "#B44240"), () => app.Start("rec")));
        header.Children.Add(new Viewbox { StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Child = menus });
        var workHost=new ScrollViewer {Content=workStrip,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,Margin=new Thickness(12,0,12,3)};
        workHost.PreviewMouseWheel+=(_,e)=>{workHost.ScrollToHorizontalOffset(workHost.HorizontalOffset-e.Delta);e.Handled=true;};
        var top = Box(Col(header,workHost), "White", 0, 0, false); header.Margin = new Thickness(20, 10, 17, 9);
        var folder = Dropdown(Row(space, Glyph("down", 16, Teal).Space(6)), Workspaces, "flat", "切换工作区");
        space.MaxWidth = 120; space.TextTrimming = TextTrimming.CharacterEllipsis;
        var tabrow = new DockPanel{Name="PageTabs"};
        DockPanel.SetDock(pager,Dock.Right);tabrow.Children.Add(pager.Space(0,2,9,2));
        DockPanel.SetDock(folder, Dock.Left); tabrow.Children.Add(folder.Space(8, 2, 7, 2));
        var plus = Btn(Glyph("new", 16), New, "flat", "新建画布  Ctrl+N"); DockPanel.SetDock(plus, Dock.Right); tabrow.Children.Add(plus.Space(0, 2, 15, 2));
        var all = Dropdown(Glyph("down", 17), TabItems, "flat", "所有标签"); DockPanel.SetDock(all, Dock.Right); tabrow.Children.Add(all);
        strip = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = tabs };
        strip.PreviewMouseWheel += (_, e) => { strip.ScrollToHorizontalOffset(strip.HorizontalOffset - e.Delta); e.Handled = true; };
        tabrow.Children.Add(strip);
        var bar = new DockPanel(); var buttons = Row(Btn(Label("copy", "复制"), Copy, "flat", "复制选区或完整图片  Ctrl+C"),
            Btn(Label("save", "保存", "White"), () => QuickSave(), "primary", "保存  Ctrl+S").Space(6), Dropdown(Glyph("down", 14, "White"), () => new object[] { Item("另存为…", () => QuickSave(true), "Alt+S"),Item("格式预览与导出…",ExportCopy,"Ctrl+Shift+E"), Item("保存可编辑工程…", () => QuickSave(true, true)),Item("兼容工程副本…",ExportInterchange), Item("全部保存", SaveAll, "Ctrl+Shift+S"),Item("同名连续编号保存…",NumberedTabs) }, "primary", "保存选项").Space(2));
        foreach (Button b in buttons.Children) b.Height = 33; ((Button)buttons.Children[2]).Padding = new Thickness(6);
        DockPanel.SetDock(buttons, Dock.Right); bar.Children.Add(buttons);
        void Cmd(string name,string id,Action? act=null)
        {
            var b=Btn(name,act??(()=>Run(id)),"flat",name);
            primaryTools.Add((b,name,id));tools.Children.Add(b);
        }
        tools.Children.Add(Btn(Glyph("undo"), () => Run("undo"), "flat", "撤销  Ctrl+Z"));
        tools.Children.Add(Btn(Glyph("redo"), () => Run("redo"), "flat", "重做  Ctrl+Y"));
        tools.Children.Add(Rule(19)); Cmd("绘图","edit",Draw); Cmd("裁剪", "crop"); Cmd("尺寸", "resize"); Cmd("旋转", "rotate"); Cmd("调色", "color"); Cmd("水印", "watermark"); Cmd("边缘","trim");
        tools.Children.Add(Rule(19)); Cmd("识别文字","ocr",Recognize);Cmd("贴图","pin",Pin);
        bar.Children.Add(new Viewbox { Child = tools, HorizontalAlignment = HorizontalAlignment.Left, StretchDirection = StretchDirection.DownOnly });
        bar.Margin = new Thickness(13, 7, 17, 7);
        var tb = Box(bar, "White", 0, 0, false);tb.Name="EditToolbar";
        void Place(UIElement child, bool fill = false)
        {
            int row = root.RowDefinitions.Count;
            root.RowDefinitions.Add(new RowDefinition { Height = fill ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            Grid.SetRow(child, row); root.Children.Add(child);
        }
        Place(top); Place(new Border { Background = B(Line), Height = 1 }); Place(tabrow); Place(tb); Place(body, true); Content = root;

        void ShowTools()
        {
            for(int i=1;i<right.Children.Count;i++)right.Children[i].Visibility=P.HideCaptureButton?Visibility.Collapsed:Visibility.Visible;
            foreach(var (btn,name,id) in primaryTools)btn.Content=!P.Captions?Glyph(id,18):id is "ocr" or "pin" or "edit"?Label(id,name):name;
            int pos=P.ToolLocation;Grid.SetRow(tabrow,pos==1?3:2);Grid.SetRow(tb,pos==2?4:pos==1?2:3);
            Grid.SetRow(body,pos==2?3:4);root.RowDefinitions[3].Height=pos==2?new GridLength(1,GridUnitType.Star):GridLength.Auto;
            root.RowDefinitions[4].Height=pos==2?GridLength.Auto:new GridLength(1,GridUnitType.Star);
            tb.Visibility = Current == null ? Visibility.Collapsed : Visibility.Visible;
            foreach (int index in new[] { 2, 3, 5 }) menus.Children[index].IsEnabled = Current != null;
        }
        toolMenu=()=>{
            void Set(int n){P.ToolLocation=n;P.Save();ShowTools();}
            var items=new List<object>{Item("显示按钮名称",()=>{P.Captions=!P.Captions;P.Save();ShowTools();},"",P.Captions),
                Item("锁定工具栏位置",()=>{P.LockTools=!P.LockTools;P.Save();},"",P.LockTools)};
            if(!P.LockTools){items.Add("");items.Add(Item("标签上方",()=>Set(1),"",P.ToolLocation==1));items.Add(Item("标签下方",()=>Set(0),"",P.ToolLocation==0));items.Add(Item("编辑器底部",()=>Set(2),"",P.ToolLocation==2));}
            return items.ToArray();
        };
        tb.MouseRightButtonUp+=(_,e)=>{Popup(tb,toolMenu());e.Handled=true;};
        refresh = ShowTools;
        AllowDrop = true;
        PreviewDragOver += (_, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.Copy; e.Handled = true; } };
        PreviewDrop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) { e.Handled = true; ImportDrop(paths,e.KeyStates,e.OriginalSource as DependencyObject); } };
        PreviewKeyDown += Shortcut;
        PreviewMouseWheel+=(_,e)=>{if(SwitchByWheel(e.Delta,Keyboard.Modifiers))e.Handled=true;};
        Closing += (_, e) => { if (!App.Testing&&!confirmed && !CanExit()) e.Cancel = true; };
        StateChanged += (_, _) =>
        {
            if (!app.HiddenForEditor) return;
            if (WindowState == WindowState.Minimized) app.DockBar.Reveal();
            else app.DockBar.Hide();
        };
        Closed += (_, _) =>
        {
            app.Desk = null;
            if (!App.Testing && !app.quitting && app.HiddenForEditor) app.DockBar.Reveal();
            app.HiddenForEditor = false;
        };
        Redraw();
    }
    readonly Action refresh;
    readonly Func<object[]> toolMenu;
    internal void Add(BitmapSource b) => AddBoard(new Artboard(b) { Dirty = true }, null);
    void AddBoard(Artboard board, string? path,string postfix="",RawPreview.Kind rawSource=RawPreview.Kind.Camera)
    {
        board.Configure(P,true);
        var doc = new Document(board, path != null ? Path.GetFileName(path)+postfix : $"截图 {++serial:00}", P.Space, path);
        if(path!=null&&Images.CameraSource(path)){doc.ImportSource=rawSource;doc.Title=doc.RawTitle(path);}
        Docs.Add(doc); board.Changed += RefreshTabs;board.Changed+=SpaceBadges; Pick(doc);
    }
    void Pick(Document? doc) { Current = doc; if (doc != null) P.Space = doc.Space; Redraw(); }
    void Redraw()
    {
        space.Text = P.Space; Title = Current == null ? "棱镜截图   ·   PrismSnap" : (P.FullTitle?Current.Path??Current.Title:Current.Title) + "   —   棱镜截图";
        RefreshSpaces();FrameToolbar();
        body.Content = Current == null ? Home() : Current.Editor;
        refresh(); RefreshTabs();ShowFinish();
    }
    IEnumerable<Document> Group => Docs.Where(d => d.Space == P.Space);
    void RefreshTabs()
    {
        tabs.Children.Clear();
        foreach (var doc in Group)
        {
            bool active = doc == Current;
            var text = T((doc.Dirty ? "•  " : "") + doc.Title, 12.5, active&&P.HighlightTab ? P.ActiveColor : Muted, active&&P.HighlightTab);
            text.MaxWidth = 148; text.TextTrimming = TextTrimming.CharacterEllipsis;
            UiLanguage.Preserve(text);
            FrameworkElement caption=doc.RawBadge is { } badge?
                Row(Box(T(badge,10,Teal,true),"#E0F3EA",4,3,false).Space(0,0,5),text):text;
            var name = UiLanguage.Preserve(Btn(caption, () => {if(!active)Pick(doc);}, "flat", doc.Tooltip));
            name.PreviewMouseDoubleClick+=(_,e)=>{if(P.DoubleClose){e.Handled=true;CloseDoc(doc);}};
            var close = Btn(Glyph("close", 14, Muted), () => CloseDoc(doc), "flat", "关闭标签"); close.Padding = new Thickness(5);
            var tab = Box(Row(name, close), active ? "White" : "Transparent", 7, 1, false).Space(0, 4, 3, 2);
            tab.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) CloseDoc(doc); };
            ConfigureTab(tab,doc);
            tabs.Children.Add(tab);
            if (active) tab.Loaded += (_, _) => tab.BringIntoView();
        }
        if (!Group.Any()) tabs.Children.Add(T("开始", 12, Muted).Space(10));
    }
    void Run(string cmd)
    {
        if(Current is not {} doc)return;
        if(cmd is "band" or "trim")
        {
            app.DecorPanel(this,doc.Editor.Render(),cmd=="band",P.Heading,P.Trim,(h,e,b)=>{
                doc.Editor.ApplyDecoration(b);P.Heading=h;P.Trim=e;P.Save();
            }).ShowDialog();
            return;
        }
        if(cmd=="customdate"){
            var b=App.OverlayText(doc.Editor.Render(),DateTime.Now.ToString(P.StampTemplate),P.StampSize,P.StampColor,P.StampPosition,P.StampShadow);
            doc.Editor.ApplyDecoration(b);return;
        }
        doc.Editor.Run(cmd);
    }
    void Copy() { if (Current != null) { Run("copy"); app.Notify("已复制到剪贴板"); } }
    void Pin() { if (Current != null) app.Pin(Current.Editor.SelectionOrAll()); }
    async void Recognize()=>await ReadSelection();
    private System.Threading.Tasks.Task ReadSelection()=>Current==null?System.Threading.Tasks.Task.CompletedTask:OcrStudio.Open(this,Current.Editor.SelectionOrAll());
    internal Func<OpenFileDialog,string[]?>? TestOpenImages;
    internal void OpenFiles()
    {
        var file = new OpenFileDialog { Filter = Images.OpenFilter, Multiselect = true, InitialDirectory = Folder, Title = "打开图片或工程" };
        bool? keep=null;
        file.FileOk+=(_,_)=>keep=KeepWorkspace(Keyboard.Modifiers);
        if(App.Testing&&TestOpenImages!=null){if(TestOpenImages(file) is {} files)OpenPaths(files,keep);return;}
        if (file.ShowDialog(this) == true) OpenPaths(file.FileNames,keep);
    }
    internal static bool KeepWorkspace(DragDropKeyStates state)=>state.HasFlag(DragDropKeyStates.ControlKey);
    internal static bool KeepWorkspace(ModifierKeys state)=>state.HasFlag(ModifierKeys.Control);
    internal void OpenPaths(IEnumerable<string> files,bool? keepCurrent=null,string? explicitSpace=null)
    {
        // Read once, before decoding any files. Releasing Ctrl while a large
        // image opens must not split a multi-file drop between workspaces.
        string? forced=explicitSpace??((keepCurrent??(!App.Testing&&KeepWorkspace(Keyboard.Modifiers)))?P.Space:null);
        foreach (string f in files.ToArray())
        {
            try
            {
                var frames=FrameSet.Open(f);
                string postfix="";var source=RawPreview.Kind.Camera;
                var board=frames!=null?new Artboard(frames.Pictures[0]):CaptureFile.Supports(f)?ReadInterchange(f,out postfix):Path.GetExtension(f).Equals(".prism", StringComparison.OrdinalIgnoreCase) ? Artboard.LoadProject(f) : ReadPhoto(f,out source);
                P.Space=forced??P.SpaceFor(f);
                AddBoard(board,f,postfix,source);if(frames!=null){frames.Edited[0]=board;Current!.Frames=frames;FrameToolbar();}
                Folder = Path.GetDirectoryName(f)!; app.Remember(f);
            }
            catch(OperationCanceledException){}
            catch (Exception ex) { Warn(Path.GetFileName(f) + "\n" + ex.GetBaseException().Message); }
        }
    }
    internal void Paste(bool layer = false)
    {
        if(Current?.Editor.PasteMark()==true)return;
        if (Images.Paste() is { } b) { if (layer && Current != null) Current.Editor.PasteImage(b); else Add(b); }
        else if (Images.FileData() is {Length:>0} files) OpenPaths(files);
        else if (Current != null && Images.HasText()) Run("paste");
        else Warn("剪贴板里还没有图片。");
    }
    internal void New(){if(Dimensions.Show(this) is {} b)Add(b);}
    internal void Scan()=>Batch(6);
    internal bool Save(Document? doc, bool ask = false, bool project = false, string? dest = null)
    {
        if (doc == null) return false;
        try
        {
            if(doc.Frames!=null)return SaveSequence(doc,dest,project);
            var path = dest ?? doc.Path;
            if(CaptureFile.Supports(doc.Path)&&(dest==null||IsSourceFile(doc.Path,dest))){
                if(App.Testing)return false;
                ask=true;dest=null;project=true;
            }
            if(Images.CameraSource(path)){ask=true;dest=null;}
            bool exported=false;
            if(!project&&P.AdvancedSave&&dest==null&&(ask||path==null)){
                string preferred=Images.CameraSource(path)?"png":path==null?P.Format:Path.GetExtension(path);
                var dialog=new ExportStudio(this,P,doc.Editor.Render(),preferred,path??P.NewFile(Folder),false,path,doc.Editor);
                if(dialog.ShowDialog()!=true||dialog.Saved==null)return false;
                path=dialog.Saved;exported=true;
            }
            if(!exported&&(path==null||ask||!(ImageCodec.Types.Contains(ImageCodec.Extension(Path.GetExtension(path)))||path.EndsWith(".prism",StringComparison.OrdinalIgnoreCase))))
            {
                string ext = project ? "prism" : path == null ? P.Format : Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
                var dlg = new SaveFileDialog
                {
                    InitialDirectory = Folder,
                    FileName = path == null ? Path.GetFileNameWithoutExtension(P.NewFile()) : Path.GetFileNameWithoutExtension(path),
                    Filter = ImageCodec.ProjectFilter,
                    FilterIndex = Math.Max(1, Array.IndexOf(ImageCodec.ExportTypes, ImageCodec.Extension(ext)) + 1),
                    AddExtension = true,
                    OverwritePrompt = true
                };
                if (!ChooseDocumentTarget(dlg)) return false; path = dlg.FileName;
            }
            if(path==null)return false;
            if(CaptureFile.Supports(path)&&IsSourceFile(path,doc.Path))throw new InvalidOperationException("请使用新文件名保留原件。");
            if(!exported&&!ask&&dest==null&&P.ConfirmOverwrite&&File.Exists(path)&&MessageBox.Show(this,"要覆盖现有文件吗？\n"+path,"确认覆盖",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return false;
            if(CaptureFile.Supports(path)){
                if(!exported){
                    if(!App.Testing&&doc.Editor.HasMarks&&MessageBox.Show(this,"实验格式，保留原始底图。特殊样式将转为可移动的图片层。","FSC / FSCX",MessageBoxButton.OKCancel,MessageBoxImage.Information)!=MessageBoxResult.OK)return false;
                    SaveInterchange(doc,path);
                }
                if(doc.Editor.HasMarks&&(P.AutoProject||doc.Editor.PictureSubstitutions>0))
                    doc.Editor.WriteProjectCopy(CaptureCopyName(path,"prism"));
            }
            else if (path.EndsWith(".prism", StringComparison.OrdinalIgnoreCase)) doc.Editor.SaveProject(path);
            else
            {
                if(!exported)ImageCodec.Save(path,doc.Editor.Render(),P);
                if(P.AutoProject&&doc.Editor.HasMarks)SaveCompanion(doc,path);
            }
            doc.Editor.Dirty = false; doc.Path = path; doc.ImportSource=RawPreview.Kind.Camera; doc.Title = Path.GetFileName(path); P.Spaces[doc.Space] = Path.GetDirectoryName(path)!;
            app.Remember(path); RefreshTabs();SpaceBadges(); if (Current == doc) Title = (P.FullTitle?doc.Path:doc.Title) + "   —   棱镜截图";
            return true;
        }
        catch (Exception ex) { Warn("保存失败\n" + ex.GetBaseException().Message); return false; }
    }
    void SaveCompanion(Document doc,string path)
    {
        string ext=P.CompanionType is "fsc" or "fscx"?P.CompanionType:"prism";
        string backup=CaptureCopyName(path,ext);
        if(ext=="prism")doc.Editor.WriteProjectCopy(backup);else SaveInterchange(doc,backup);
    }
    void ExportCopy()
    {
        if(Current is not {} doc)return;
        string name=doc.Frames==null?doc.Path??P.NewFile(Folder):Path.Combine(Folder,Path.GetFileNameWithoutExtension(doc.Title)+"_第"+(doc.Frames.Index+1)+"页.png");
        var dlg=new ExportStudio(this,P,doc.Editor.SelectionOrAll(),doc.Path==null||doc.Frames!=null?P.Format:Path.GetExtension(doc.Path),name,false,doc.Path,doc.Editor.HasArea?null:doc.Editor);
        if(doc.Frames!=null||CaptureFile.Supports(doc.Path))dlg.ProtectPath=doc.Path;
        if(dlg.ShowDialog()==true&&dlg.Saved is {} path){app.Remember(path);app.Notify("已导出副本  "+Path.GetFileName(path));}
    }
    internal Func<SaveFileDialog,bool>? TestSaveTarget;
    bool ChooseDocumentTarget(SaveFileDialog picker)=>App.Testing&&TestSaveTarget!=null?TestSaveTarget(picker):picker.ShowDialog(this)==true;
    internal Func<int,bool>? TestSaveMany;
    void SaveAll()
    {
        var docs = Group.Where(d => d.Dirty).ToArray(); if (docs.Length == 0) return;
        if (App.Testing&&TestSaveMany!=null?!TestSaveMany(docs.Length):MessageBox.Show(this, $"保存此工作区的 {docs.Length} 张图片？已有单页图片将写回原路径，RAW、FSC、FSCX 和多页图片按提示另存。新图片保存在\n{Folder}", "全部保存", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        SaveGroup(docs);
    }
    internal int SaveGroup(IEnumerable<Document> docs)
    {
        int saved=0;
        foreach(var doc in docs.ToArray()){
            if(!Save(doc,dest:doc.Frames==null?doc.Path??P.NewFile(Folder):null))break;
            saved++;
        }
        return saved;
    }
    bool Discard(Document d)
    {
        if (!d.Dirty||!P.ConfirmClose) return true;
        var answer = CloseAnswer?.Invoke()??MessageBox.Show(this, $"是否保存「{d.Title}」的更改？", "关闭图片", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return answer == MessageBoxResult.No || answer == MessageBoxResult.Yes && Save(d);
    }
    private Func<MessageBoxResult>? CloseAnswer{get;set;}
    internal bool CanExit() { if (Docs.ToArray().Any(d => !Discard(d))) return false; confirmed = true; return true; }
    internal bool CloseDoc(Document? d)
    {
        if(d==null||!(P.AltCloseSilent&&Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))&&!Discard(d))return false;
        Docs.Remove(d); Pick(Current == d ? Group.LastOrDefault() : Current); return true;
    }
    void CloseWhere(Func<Document, bool> predicate) { foreach (var d in Docs.Where(predicate).ToArray()) if (!CloseDoc(d)) break; }
    void Shift(string newSpace)
    {
        P.Spaces.TryAdd(newSpace, ""); P.Space = newSpace; P.Save(); Pick(Group.LastOrDefault());
    }
    void MoveDoc(Document doc)
    {
        string? group = Input(this, "移动标签", "输入已有或新的工作区名称", P.Space);
        if (string.IsNullOrWhiteSpace(group)) return;
        doc.Space = group; Shift(group); Pick(doc);
    }
    object[] Workspaces() => P.Spaces.Keys.Select(x => (object)Item(x, () => Shift(x), Docs.Count(d => d.Space == x) + " 张", P.Space == x))
        .Concat(new object[]{"", Item("新建工作区…",()=>{var n=Input(this,"新建工作区","工作区名称","工作区 "+(P.Spaces.Count+1));if(!string.IsNullOrWhiteSpace(n))Shift(n);}),
        Item("工作区选项…",()=>WorkspaceOptions().ShowDialog(),"Ctrl+F12"),Item("重命名工作区…",RenameWorkspace),Item("更改工作区文件夹…",WorkspaceFolder),Item("移动当前标签…",()=>{if(Current!=null)MoveDoc(Current);}),SpaceMenu("复制当前标签到",false,true),SpaceMenu("移动所有标签到",true,false),SpaceMenu("复制所有标签到",true,true),Item("移除空工作区",()=>{
            if(P.Spaces.Count<2||Group.Any()){Warn("请先移走此工作区的标签，并保留至少一个工作区。");return;}
            P.Spaces.Remove(P.Space);P.SpaceFolders.Remove(P.Space);Shift(P.Spaces.Keys.First());})}).ToArray();
    object[] TabItems() => Group.Select(d => (object)Item(d.Title, () => Pick(d), "", d == Current)).Concat(new object[]{"",Item("复制到新标签",()=>CloneTab(Current),"Alt+C"),
        Item("第一个标签",()=>Navigate(-2)),Item("上一个标签",()=>Navigate(-1),"PageUp"),Item("下一个标签",()=>Navigate(1),"PageDown"),Item("最后一个标签",()=>Navigate(2)),
        Item("关闭左侧标签",()=>CloseSide(Current,true)),Item("关闭右侧标签",()=>CloseSide(Current,false)),
        Item("关闭已保存标签",()=>CloseWhere(d=>d.Space==P.Space&&!d.Dirty),"Ctrl+Q"),Item("关闭工作区所有标签",()=>CloseWhere(x=>x.Space==P.Space))}).ToArray();
    void RenameCurrent()
    {
        if (Current is not { } doc) return;
        var old = doc.Path;
        var proposed = Input(this, "重命名", old == null ? "新标签名" : "新文件名（保留原扩展名）", old == null ? doc.Title : Path.GetFileNameWithoutExtension(old));
        if (string.IsNullOrWhiteSpace(proposed)) return;
        RenameTabFile(doc,proposed);
    }
    void RenameTabFile(Document doc,string proposed)
    {
        var old=doc.Path;
        if (proposed!=proposed.Trim()||proposed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || proposed.EndsWith('.')) { Warn("请使用有效的文件名。"); return; }
        if (old == null) { doc.Title = proposed; Redraw(); return; }
        string file = Path.Combine(Path.GetDirectoryName(old)!, proposed + Path.GetExtension(old));
        if (file == old) return;
        File.Move(old, file);
        foreach (var tab in Docs.Where(d => string.Equals(d.Path, old, StringComparison.OrdinalIgnoreCase)))
        {
            tab.Title = Images.CameraSource(file)?tab.RawTitle(file):Path.GetFileName(file); tab.Path = file;
        }
        P.Recent.Remove(old); app.Remember(file); Redraw();
    }
    void RecycleCurrent()
    {
        if (Current?.Path is not { } path || !File.Exists(path)) return;
        if (MessageBox.Show(this, "将以下文件移到回收站？当前图像会保留在编辑器里。\n" + path, "移到回收站", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        try{using var moved=MoveToBin(path);}
        catch(Exception e){Warn(e.GetBaseException().Message);}
    }
    void DetachFile(string path)
    {
        foreach (var doc in Docs.Where(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase))) { doc.Path = null; doc.Editor.Dirty = true; }
        P.Recent.RemoveAll(v=>string.Equals(v,path,StringComparison.OrdinalIgnoreCase)); P.Save(); Redraw();
    }
    object[] FileItems()
    {
        var recent = new MenuItem { Header = "最近打开" };
        foreach (string f in P.Recent.Where(File.Exists)) { var m = Item(Path.GetFileName(f), () => OpenPaths(new[] { f })); m.ToolTip = f; recent.Items.Add(m); }
        recent.IsEnabled = recent.Items.Count > 0;
        if (recent.IsEnabled) { recent.Items.Add(new Separator()); recent.Items.Add(Item("全部打开",()=>OpenPaths(P.Recent.Where(File.Exists).ToArray())));recent.Items.Add(Item("清空最近记录", () => { P.Recent.Clear(); P.Save(); Redraw(); })); }
        var recycle = Item("移到回收站…", RecycleCurrent, "Ctrl+Del"); recycle.IsEnabled = Current?.Path != null;
        return new object[]{Item("打开图片或工程…",OpenFiles,"Ctrl+O"),Item("导入相机原片…",RawImport),recent,Item("新建空白画布…",New,"Ctrl+N"),Item("从剪贴板新建",()=>Paste(),"Ctrl+V"),Item("扫描仪获取…",Scan),"",
            Item("保存",()=>QuickSave(),"Ctrl+S"),Item("另存为…",()=>QuickSave(true),"Alt+S"),Item("格式预览与导出副本…",ExportCopy,"Ctrl+Shift+E"),Item("保存可编辑工程…",()=>QuickSave(true,true)),Item("兼容工程副本…",ExportInterchange),
            Item("保存选区…",SaveArea),Item("保存工作区所有更改",SaveAll,"Ctrl+Shift+S"),Item("同名连续编号保存…",NumberedTabs),Item("打开保存目录",app.OpenFolder),Item("打开上次使用的目录",app.LastFolder),Item("打开文件所在位置",LocateFile),Item("图片与文件属性…",InspectFile,"Alt+Enter"),"",Item("打印…",()=>{if(Current!=null)SheetPrint.Show(this,new[]{Current.Editor.SelectionOrAll()},new[]{Current.Title});},"Ctrl+P"),
            Item("重命名…",RenameCurrent,"F2"),recycle,Item("关闭当前图片",()=>CloseDoc(Current),"Ctrl+W"),Item("设置与快捷键…",()=>app.Settings(this)),Item("退出棱镜截图",app.Quit)};
    }
    MenuItem Cmd(string name, string id, string key = "") => Item(name, () => Run(id), key);
    object[] ImageItems() => new object[]{Item("绘图…",Draw,"D"),Cmd("撤销","undo","Ctrl+Z"),Cmd("重做","redo","Ctrl+Y"),"",SelectionMenu(),Cmd("剪切","cut","Ctrl+X"),Cmd("复制","copy","Ctrl+C"),Cmd("删除","delete","Del"),Cmd("裁剪选区","crop"),StripMenu(),Cmd("调整尺寸…","resize","Ctrl+R"),Cmd("画布大小…","canvas"),Cmd("按边扩展画布…","extend"),
        Cmd("顺时针旋转","rotate"),Cmd("逆时针旋转","rotateleft"),Cmd("任意角度旋转…","angle"),Cmd("左右翻转","flip"),Cmd("上下翻转","flipv"),"",Cmd("插入图片…","image"),Item("从剪贴板插入图层",()=>Paste(true),"Ctrl+Shift+V"),
        Cmd("合并标注","flatten"),Cmd("选区统计","stats"),Item("像素对比…",CompareImages),"",ZoomMenu(),Item("全屏预览",Preview,"F11")};
    object[] Effects() => new object[]{Cmd("亮度与颜色…","color"),Cmd("自动对比度","enhance"),Cmd("调整光照…","illumination"),Cmd("减少颜色…","reduce"),Cmd("锐化与 USM…","details"),Cmd("柔化与模糊…","soften"),Cmd("灰度","gray"),Cmd("黑白二值","mono"),Cmd("反色","invert"),Cmd("旧照片","sepia"),Cmd("素描","sketch"),Cmd("油画","oil"),Cmd("预设颜色…","swatches"),Cmd("仿制图章…","clonesettings"),Cmd("背景透明…","alphaoptions"),Cmd("聚光灯设置…","spotsettings"),"",
        Cmd("模糊","blur"),Cmd("马赛克","mosaic"),Cmd("聚光","spotlight"),Cmd("阴影","shadow"),Cmd("边框","frame"),Cmd("自定义边框和阴影…","edge"),Cmd("倒影…","reflection"),Cmd("撕边","tear"),Cmd("渐隐边缘","fade"),"",
        Cmd("图外标题…","band","T"),Cmd("边缘与图片水印…","trim","G"),Cmd("可编辑水印…","watermark"),Cmd("简易标题…","caption"),Cmd("日期时间戳 · 预设样式","customdate"),Cmd("可编辑时间戳","stamp")};
    object[] BatchItems() => new object[] { Item("拼接多张图片…", () => Batch()),Item("网格拼图…",()=>Batch(7)), Item("生成多页 PDF…", () => Batch(2)),Item("创建多页 TIFF…",()=>Batch(5)), Item("批量打印…", () => Batch(3)), Item("批量转换与编号…", () => Batch(4)),Item("扫描与整理…",Scan) };
    object[] SendItems() => App.Dest.Where(x => x.Key is not ("editor" or "save" or "as" or "draw")).Select(x => (object)Item(x.Value, () =>
    {
        if (Current == null) return; var img = Current.Editor.SelectionOrAll();
        switch (x.Key)
        {
            case "copy": Copy(); break;
            case "pin": Pin(); break;
            case "ocr": Recognize(); break;
            case "print": SheetPrint.Show(this, new[] { img }); break;
            default: Send.To(this, x.Key, img); break;
        }
    })).ToArray();
    internal void Preview()
    {
        if (Current == null) return;
        FullPreview();
    }
    internal bool SwitchByWheel(int delta,ModifierKeys modifiers)
    {
        if(delta==0||!modifiers.HasFlag(ModifierKeys.Alt))return false;
        Navigate(delta>0?-1:1);return true;
    }
    void Shortcut(object sender, KeyEventArgs e)
    {
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        if(DispatchShortcut(key,Keyboard.Modifiers,Keyboard.FocusedElement))e.Handled=true;
    }
    internal bool DispatchShortcut(Key key,ModifierKeys m,IInputElement? focus)
    {
        if(focus is System.Windows.Controls.Primitives.TextBoxBase or PasswordBox or ComboBoxItem or ComboBox{IsDropDownOpen:true}) return false;
        bool field=focus is ComboBox;
        if(field&&m==ModifierKeys.None&&key is Key.Space or Key.Home or Key.End or Key.Up or Key.Down or Key.Enter or Key.Tab or Key.F4)return false;
        if(!field&&key>=Key.NumPad0&&key<=Key.NumPad9)key=(Key)((int)Key.D0+((int)key-(int)Key.NumPad0));
        if((!field||m!=ModifierKeys.None)&&ExtraKeys(key,m))return true;
        if(m==ModifierKeys.None&&!field&&Classic(key))return true;
        if(P.UseSpaces&&(m==ModifierKeys.Control||m==ModifierKeys.Shift||m==(ModifierKeys.Shift|ModifierKeys.Control))&&key>=Key.D0&&key<=Key.D9){
            int i=key==Key.D0?9:(int)key-(int)Key.D1;
            if(m.HasFlag(ModifierKeys.Shift)&&Current!=null&&P.Spaces.Count>i)Transfer(P.Spaces.Keys.ElementAt(i),false,m.HasFlag(ModifierKeys.Control));
            else SelectWorkspace(i);
            return true;
        }
        Action? call = (m, key) switch
        {
            (ModifierKeys.Control, Key.O) => OpenFiles,
            (ModifierKeys.Control, Key.N) => New,
            (ModifierKeys.Control, Key.W) => () => CloseDoc(Current),
            (ModifierKeys.Control|ModifierKeys.Shift,Key.E)=>ExportCopy,
            (ModifierKeys.Control, Key.S) => () => QuickSave(),
            (ModifierKeys.Alt, Key.S) => () => QuickSave(true),
            (ModifierKeys.Control | ModifierKeys.Shift, Key.S) => SaveAll,
            (ModifierKeys.Control, Key.P) => () => { if (Current != null) SheetPrint.Show(this, new[] { Current.Editor.SelectionOrAll() },new[]{Current.Title}); }
            ,
            (ModifierKeys.Control, Key.V) => () => Paste(),
            (ModifierKeys.Control | ModifierKeys.Shift, Key.V) => () => Paste(true),
            (ModifierKeys.Control, Key.C) => Copy,
            (ModifierKeys.Control, Key.Z) => () => Run("undo"),
            (ModifierKeys.Control, Key.Y) => () => Run("redo"),
            (ModifierKeys.Control, Key.A) => () => Run("select"),
            (ModifierKeys.Control, Key.T) => () => Run("transparent"),
            (ModifierKeys.Control, Key.Delete) => RecycleCurrent,
            (ModifierKeys.None, Key.F2) when Current?.Editor.HasSelectedObject == false => RenameCurrent,
            (ModifierKeys.Control, Key.Q) => () => CloseWhere(d => d.Space == P.Space && !d.Dirty),
            (ModifierKeys.Control, Key.X) => () => Run("cut"),
            (ModifierKeys.Control, Key.R) => () => Run("resize"),
            (ModifierKeys.Control, Key.G) => () => Batch(2),
            (ModifierKeys.Control, Key.H) => () => Batch(0),
            (ModifierKeys.Control, Key.M) => () => {if(Current!=null)Send.To(this,"email",Current.Editor.SelectionOrAll());},
            (ModifierKeys.Control|ModifierKeys.Shift, Key.I) => () => Run("inverse"),
            (ModifierKeys.Control|ModifierKeys.Shift, Key.Tab) => () => {if(P.UseSpaces)CycleSpaces(-1);else Navigate(-1);},
            (ModifierKeys.Control, Key.Left or Key.Right) => () => CycleSpaces(key==Key.Left?-1:1),
            (ModifierKeys.None, Key.PageDown or Key.PageUp)=>()=>PageBy(key==Key.PageUp?-1:1),
            (ModifierKeys.Control, Key.Home or Key.End) when Current?.Frames!=null=>()=>GoPage(Current,key==Key.Home?0:Current.Frames.Count-1),
            (ModifierKeys.None,Key.Space) when Current?.Frames?.Animated==true=>()=>PlayFrames(Current),
            (ModifierKeys.None, Key.W) => ()=>{LocateFile();if(P.MinForLocation)WindowState=WindowState.Minimized;},
            (ModifierKeys.None,Key.F1)=>()=>app.Help(this),
            (ModifierKeys.None,Key.Q)=>()=>app.EditorCapture(),
            (ModifierKeys.None, Key.D0) => () => Run("100"),
            (ModifierKeys.Alt,Key.Enter) => InspectFile,
            (ModifierKeys.None,Key.Add or Key.OemPlus)=>()=>Run("+"),
            (ModifierKeys.None,Key.Subtract or Key.OemMinus)=>()=>Run("-"),
            (ModifierKeys.None, Key.F11) => Preview,
            (ModifierKeys.Alt, Key.C) => () => CloneTab(Current)
            ,
            (ModifierKeys.Control, Key.Tab) => () => {if(P.UseSpaces)CycleSpaces(1);else Navigate(1);}
            ,
            _ => null
        };
        if(call==null)return false;
        call();return true;
    }
}



