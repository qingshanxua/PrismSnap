using System;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Threading.Tasks;
using static PrismSnap.Kit;

namespace PrismSnap;
internal sealed partial class App
{
    internal async Task Test(string root,string suite)
    {
        root = Path.GetFullPath(root);
        Directory.CreateDirectory(root); P.Folder = root;
        var log = Path.Combine(root, "checks.txt");
        void Message(string msg) => File.AppendAllText(log, msg + Environment.NewLine);
        void Assert(bool ok, string msg) { if (!ok) throw new InvalidDataException(msg); Message("PASS    " + msg); }
        void View(Window win, string name, int width = 0, int height = 0)
        {
            var element = (FrameworkElement)win.Content;
            if (width == 0 || height == 0) { element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); width = (int)Math.Ceiling(element.DesiredSize.Width); height = (int)Math.Ceiling(element.DesiredSize.Height); }
            element.Measure(new Size(width, height)); element.Arrange(new Rect(0, 0, width, height)); element.UpdateLayout();
            if(UiLanguage.Current!="zh-CN"){
                for(int i=0;i<2;i++){UiLanguage.Apply(element);element.Measure(new Size(width,height));element.Arrange(new Rect(0,0,width,height));element.UpdateLayout();}
            }
            var localHome=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if(localHome.Length>2)
            {
                var flagged=UiTree(element).Select(x=>x switch{TextBlock t=>t.Text,TextBox b=>b.Text,_=>null})
                    .Count(x=>x?.Contains(localHome,StringComparison.OrdinalIgnoreCase)==true);
                if(flagged>0)throw new InvalidDataException($"Local profile visible in {name}, controls {flagged}");
            }
            var pic = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); pic.Render(element);
            BitmapSource snapshot = win is Palette ? pic : Images.Draw(width, height, d => d.DrawImage(pic, new Rect(0, 0, width, height)), win.Background);
            Images.Save(Path.Combine(root, name + ".png"), snapshot);
            Message($"UI    {name}  {width} x {height}");
        }
        try
        {
            File.WriteAllText(log, "PrismSnap  " + DateTime.Now.ToString("s") + "\n");
            // Measure our own initial WPF process before any editor or media fixture is allocated.
            DockBar.Opacity=0;DockBar.ShowActivated=false;DockBar.Show();DockBar.UpdateLayout();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            if(suite=="--idle-test"){
                await IdleProof(root);Message("PASS    idle resources");Shutdown(0);return;
            }
            using(var proc=System.Diagnostics.Process.GetCurrentProcess()){
                proc.Refresh();
                var privateBytes=proc.PrivateMemorySize64;var resident=proc.WorkingSet64;
                if(privateBytes<=0||resident<=0)throw new InvalidDataException("缺少进程内存读数");
                File.WriteAllText(Path.Combine(root,"process.tsv"),$"memory.start\tPASS\t只载入透明悬浮栏，初始工作集 {resident/1048576d:0.0} MiB，进程专用内存 {privateBytes/1048576d:0.0} MiB，不含测试图片及剪辑器\n");
            }
            DockBar.Hide();
            Images.LocalClipboard=new DataObject();
            if(suite is "--self-test" or "--self-test-live" or "--components-test"){
                PinTextProof(root,View);
                if(suite=="--components-test")DecorationProof(root,View);
                PortableProof(root);await ComponentProof(root,View);Message("PASS    local components");
                if(suite=="--components-test"){Shutdown(0);return;}
            }
            if(suite is "--self-test" or "--self-test-live" or "--difference-test"){
                var compareDesk=new Desk(this);
                try{await compareDesk.DifferenceProof(root,View);Message("PASS    pixel comparison window and export");}
                finally{compareDesk.Docs.ForEach(d=>d.Editor.Dirty=false);compareDesk.Close();}
                if(suite=="--difference-test"){Shutdown(0);return;}
            }
            async Task RawSources(){
                var demo=new Desk(this);
                try{await demo.RawWindowProof(root,View);}finally{demo.Docs.ForEach(d=>d.Editor.Dirty=false);demo.Close();}
            }
            if(suite=="--codec-test"){CameraRaw.Check(Path.Combine(root,"camera"));PhotoProof.Check(Path.Combine(root,"orientation"));await RawSources();Message("PASS    raw sources");Shutdown(0);return;}
            if(suite is "--self-test" or "--self-test-live" or "--route-test"){InputProof(root);IndexedProof(root);ClipboardNativeProof.Verify(root);LocationProof(root);StartupProof(root);DockBar.ColorProof(root,View);await CommandProof(root);GuideExportProof(root);EditorKeyProof(root);DesktopKeys(root);}
            if(suite is "--history-test" or "--self-test" or "--self-test-live"){
                Artboard.HistoryProof(root);Message("PASS    revisions and 4K history");
                if(suite=="--history-test"){Shutdown(0);return;}
            }
            if(suite=="--key-test"){EditorKeyProof(root);DesktopKeys(root);Message("PASS    keyboard routes");Shutdown(0);return;}
            if(suite=="--page-test"){
                await PageCheck.Run(Path.Combine(root,"pages"));await PageStudio.Proof(this,root,View);
                Message("PASS    scan operations");Shutdown(0);return;
            }
            if(suite=="--guide-test"){
                await GuideSamples(root);Message("PASS    reference samples");Shutdown(0);return;
            }
            if(suite=="--shell-test"){
                await ShellProof(root);Message("PASS    shell tests");Shutdown(0);return;
            }
            if(suite is "--touch-test" or "--self-test" or "--self-test-live"){
                Finger.Prove(this,root);Message("PASS    WPF touch input");
                if(suite=="--touch-test"){Shutdown(0);return;}
            }
            if(suite is "--self-test" or "--self-test-live" or "--rich-test"){
                await Artboard.RichProof(root,View);Message("PASS    styled text");
                if(suite=="--rich-test"){Shutdown(0);return;}
            }
            if(suite is "--self-test" or "--self-test-live" or "--ocr-test"){
                await OcrStudio.VerifyLocations(this,root,View);Message("PASS    OCR coordinates and long pages");
                if(suite=="--ocr-test"){Shutdown(0);return;}
            }
            if(suite is "--area-test" or "--layout-test"){
                await PlanProof(Directory.CreateDirectory(Path.Combine(root,"schedule")).FullName,View);
                await CheckCaptureAreas(root,suite=="--area-test",View);Message("PASS    screen layouts");Shutdown(0);return;
            }
            if(suite=="--studio-test"){
                await VerifyStudioAccess(root,View);Message("PASS    studio");Shutdown(0);return;
            }
            if(suite=="--route-test"){
                var groups=new Desk(this);groups.VerifyWorkspaces(root,View);groups.Close();
                Artboard.VerifyMarkDetails(Directory.CreateDirectory(Path.Combine(root,"editor")).FullName);
                await RouteProof(root,View);Message("PASS    application routes");Shutdown(0);return;
            }
            if(suite=="--language-test"){
                VerifyInstruments(root);
                Message(EditorCheck.Run(Path.Combine(root,"editor")));
                await LocaleProof(root,View);Message("PASS    locale views");
                Exception? fault=null;
                _=Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                    var dlg=Windows.OfType<Window>().Last(w=>w.IsVisible&&w!=DockBar);
                    try{
                        var element=(FrameworkElement)dlg.Content;
                        var tabs=UiTree(dlg).OfType<TabControl>().First();
                        LocalizedSettings(root,dlg,tabs,View,(int)Math.Ceiling(element.ActualWidth+46),(int)Math.Ceiling(element.ActualHeight+39));
                        SettingsProof(root,dlg,tabs,"preferences");
                        tabs.SelectedIndex=8;dlg.UpdateLayout();
                        View(dlg,"preferences8",(int)Math.Ceiling(element.ActualWidth+46),(int)Math.Ceiling(element.ActualHeight+39));
                    }catch(Exception e){fault=e;}finally{dlg.Close();}
                }));
                P.Folder=@"C:\Pictures\PrismSnap";Settings(null);
                if(fault!=null)throw fault;
                Message("PASS    locale settings");Shutdown(0);return;
            }
            await CaptureExchangeProof(root,View);Message("PASS    FSC / FSCX structure, objects, editing and source protection");
            if(suite=="--interop-test"){Shutdown(0);return;}
            await RelayProof(root);Message("PASS    open files from another process");
            Artboard.ProveClipboard(root);Message("PASS    clipboard image, text, mask and mark objects");
            CameraRaw.Check(Path.Combine(root,"camera"));PhotoProof.Check(Path.Combine(root,"orientation"));await RawSources();Message("PASS    camera raw and original protection");
            CodecChecks.Run(Path.Combine(root,"codec"));Message("PASS    file encoding options");
            await ExchangeChecks.Run(Path.Combine(root,"exchange"));ExternalApps.Proof(Path.Combine(root,"exchange"));Message("PASS    drafts and FTP local integration");
            Message(EditorCheck.Run(Path.Combine(root, "editor")));
            ScheduleChecks(Path.Combine(root,"schedule"));var priorWindows=Windows.Count;await PlanProof(Path.Combine(root,"schedule"),View);Assert(priorWindows==Windows.Count,"scheduled task windows disposed");Message("PASS    scheduler and filename logic");
            await CheckCaptureAreas(root,suite=="--self-test-live",View);Message("PASS    screen layouts");
            await SheetProof(root);Message("PASS    native and paper size PDF, defaults, ranges, no physical printing");
            VerifyInstruments(root);Message("PASS    color formats and ruler units");
            await PageCheck.Run(Path.Combine(root,"pages"));await PageStudio.Proof(this,root,View);await RouteProof(root,View);Message("PASS    document scans and export");
            var img = Images.Draw(648, 208, d =>
            {
                d.DrawText(new FormattedText("棱镜截图   2026", CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 54, Brushes.Black, 1), new Point(31, 22));
                d.DrawText(new FormattedText("PrismSnap  12345", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 48, Brushes.Black, 1), new Point(31, 100));
            }, Brushes.White);
            foreach (var ext in Images.Formats.Take(8))
            {
                var path = Path.Combine(root, "test." + ext); Images.Save(path, img);
                var decoded = Images.Load(path);
                Assert(decoded.PixelWidth == img.PixelWidth && decoded.PixelHeight == img.PixelHeight, "encode and open " + ext);
            }
            var joined = Images.Join(new[] { img, img }, true, 10); Assert(joined.PixelHeight == 426 && joined.PixelWidth == 648, "vertical compose");
            Assert(Images.Join(new[] { img, img }, false, 6).PixelWidth == 1302, "horizontal compose");
            using (var pdf = File.Create(Path.Combine(root, "test.pdf"))) Images.WritePdf(pdf, new[] { img, joined });
            var text = await TextLens.Read(img); Message("OCR    " + text); Assert(text.Replace(" ", "").Contains("12345"), "Windows OCR");
            var ocrStudio=new OcrStudio(this,null,img);ocrStudio.Show();await ocrStudio.ReadText();
            Assert(ocrStudio.Result.Replace(" ","").Contains("12345"),"OCR viewer bound to recognized text");
            View(ocrStudio,"recognition",(int)Math.Ceiling(((FrameworkElement)ocrStudio.Content).ActualWidth+36),(int)Math.Ceiling(((FrameworkElement)ocrStudio.Content).ActualHeight+30));
            await ocrStudio.VerifyStudio(root,View);ocrStudio.Close();
            Assert(OcrStudio.Flatten("A\r\n B\nC")=="A B C","OCR line merge");
            Assert(OcrStudio.Match("ab ABA ab","ab",0,2,false,false)==3&&OcrStudio.Match("ab ABA ab","ab",0,2,true,true)==7,"OCR search both directions");
            Artboard.MoveProof(root);Message("PASS    drag, copy, nudge, resize and modifier wheel checks");
            Artboard.SessionProof(img,root,View);Message("PASS    isolated drawing session, rollback, shortcuts and project");
            DecorationProof(root,View);Message("PASS    title bands, reflection, shadows, directional effects and marks");
            Artboard.VerifyMovieBoard(img,root);Message("PASS    editable movie board, mask metadata and F1–F12 tools");
            Pinned.CheckPins(img,Path.Combine(root,"pins.tsv"));Message("PASS    pin editing");
            View(DockBar, "toolbar"); P.Compact = true; DockBar.Build(); View(DockBar, "mini"); P.Compact = false;
            var desk = new Desk(this); View(desk, "welcome", 1160, 732);
            desk.OpenPaths(new[] { Path.Combine(root, "editor", "artwork.prism") });
            Assert(desk.Current != null, "open project in desk");
            View(desk, "editing", 1280, 832); View(desk, "laptop", 920, 613);
            Assert(string.Join(",",new[]{System.Windows.Input.Key.D,System.Windows.Input.Key.T,System.Windows.Input.Key.G,System.Windows.Input.Key.O,System.Windows.Input.Key.B,System.Windows.Input.Key.E,System.Windows.Input.Key.X}.Select(desk.ClassicId))=="draw,band,trim,spotlight,blur,external,crop","classic commands D T G O B E X");
            P.Captions=false;P.ToolLocation=2;desk.ApplyProfile();View(desk,"bottom-tools",990,650);P.Captions=true;P.ToolLocation=0;desk.ApplyProfile();
            desk.Add(joined); Assert(desk.Docs.Count == 2, "tabs and bitmap import");
            Assert(desk.Save(desk.Current, dest: Path.Combine(root, "desk-save.png")), "save through editor");
            Assert(desk.Save(desk.Current, dest: Path.Combine(root, "desk-save.prism")), "save project through editor");
            Assert(Artboard.LoadProject(Path.Combine(root, "desk-save.prism")).Render().PixelHeight == 426, "roundtrip");
            var initialDoc=desk.Current!;var origin=P.Space;
            desk.Transfer("工作区 3",true,true);
            Assert(desk.Docs.Count==4&&desk.Current?.Space=="工作区 3"&&desk.Docs[2].Editor.HasMarks&&desk.Docs[2].Editor!=desk.Docs[0].Editor,"workspace copy group and editable marks");
            desk.Transfer("工作区 10",false,false);
            Assert(desk.Current?.Space=="工作区 10"&&desk.Docs.Count==4&&initialDoc.Space==origin,"workspace move tab without altering origin");
            desk.SelectWorkspace(0);desk.Reorder(desk.Docs[1],desk.Docs[0]);Assert(desk.Docs[0]==initialDoc,"tab ordering");
            desk.Navigate(1);Assert(desk.Current!=initialDoc,"tab navigation");P.Space=origin;
            desk.Docs.ForEach(d=>d.Editor.Dirty=false);desk.Close();
            var spaces=new Desk(this);spaces.VerifyWorkspaces(root,View);spaces.Close();Message("PASS    workspace ordering, metadata and shortcut dispatch");
            var documents=new Desk(this);documents.ProofDocuments(root,View);documents.Close();Message("PASS    tab management, series and full screen");
            var book=new Desk(this);book.FrameProof(root,View);book.Close();Message("PASS    paged images, playback, EXIF, protected save");
            var resolution=Images.WithResolution(img,144);
            Assert(Math.Abs(Images.Decode(new MemoryStream(Images.Bytes(resolution))).DpiX-144)<1,"144 dpi through PNG");
            Assert(Dimensions.ConvertSize(21,29.7,3,300,1,1)==(2480,3508),"centimetres at 300 dpi");
            Assert(Dimensions.ConvertSize(8.5,11,2,300,1,1)==(2550,3300),"inches at 300 dpi");
            Assert(Dimensions.ConvertSize(50,125,1,96,200,400)==(100,500),"asymmetric percentage");
            var resized=Dimensions.Paint(img,new(324,104,300,4,Colors.Transparent,true),false);
            var high=new Artboard(resized);high.PasteImage(img);Assert(Math.Abs(high.Render().DpiX-300)<.1,"300 dpi with editable object");
            for(int anchor=0;anchor<9;anchor++){
                var border=Dimensions.Paint(img,new(688,248,144,anchor,Colors.Transparent,false),true);
                var a=new byte[4];border.CopyPixels(new Int32Rect(anchor%3*20,anchor/3*20,1,1),a,4,0);
                Assert(a[3]==255&&border.DpiX==144,"canvas anchor "+anchor);
            }
            var controls=new ExportStudio(null,P,img,"jpg","demo.jpg"){Width=1120,Height=704};
            controls.Show();
            foreach(string f in new[]{"jpg","png","webp","pdf","fsc","fscx"}){
                var r=await controls.Inspect(f);
                Assert(r.Type==f&&r.Bytes.Length>140&&r.Preview.PixelWidth>0,"live format preview "+f);
                ImageCodec.Write(Path.Combine(root,"codec","preview."+f),r.Bytes);
                Assert(File.ReadAllBytes(Path.Combine(root,"codec","preview."+f)).SequenceEqual(r.Bytes),"preview bytes identical "+f);
                if(f=="jpg"||f=="png")View(controls,"export-"+f,(int)((FrameworkElement)controls.Content).ActualWidth+36,(int)((FrameworkElement)controls.Content).ActualHeight+30);
            }
            controls.Close();await ExportStudio.CompareProof(root,View);
            await VerifyStudioAccess(root,View);Message("PASS    recorder window, screen color and frame output routes");
            var rec = new RecorderWindow(@"C:\Pictures\PrismSnap", () => Task.FromResult<Rect?>(null), null); View(rec, "recorder", 570, 608);rec.SessionProof(root,View);
            var editor = new TimelineWindow(root); View(editor, "timeline", 990, 696);
            handle = new System.Windows.Interop.WindowInteropHelper(DockBar).EnsureHandle();
            Bind();
            Message("Hotkeys registered    " + string.Join("  ", hotkeys.Values.Select(KeyOf)));
            Message("Conflicts resolved    "+string.Join("  ",alternate.Select(p=>p.Key+"="+p.Value)));
            if (Failed.Count > 0) Message("Unavailable    " + string.Join("  ", Failed));
            Unbind();
            Assert(CaptureItems().Length > 10 && ToolItems().Length > 9 && OutputItems().Length >= 15, "menu creation");
            DockBar.Opacity = 0; DockBar.ShowActivated = false; DockBar.Topmost = false; DockBar.Reveal();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert(DockBar.IsLoaded && DockBar.ActualWidth > 300 && DockBar.ActualHeight > 50, "palette HWND and layout");
            DockBar.Hide(); DockBar.Show();
            Assert(DockBar.IsVisible, "palette redisplay");
            CheckLocales(root,View);Message("PASS    22 capture toolbar languages");
            await LocaleProof(root,View);Message("PASS    localized editor, menus, settings and recorder use stable model values");
            CheckSystemOptions(root);Message("PASS    classic hotkeys, tray and desktop link in isolated directory");
            await CheckInteraction(root,View);Message("PASS    UI actions, docking, help and canvas handles");
            static IEnumerable<System.Windows.DependencyObject> Walk(DependencyObject node)
            {
                int count = VisualTreeHelper.GetChildrenCount(node);
                for (int i = 0; i < count; ++i)
                {
                    var child = VisualTreeHelper.GetChild(node, i);
                    yield return child; foreach (var d in Walk(child)) yield return d;
                }
            }
            var open = Walk(DockBar).OfType<Button>().First(b => b.ToolTip is string s && s.StartsWith("图片编辑器"));
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, open));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert(Desk != null && Desk.IsVisible && !DockBar.IsVisible, "palette button opens editor");
            var main = Desk!;
            await main.VerifyDelivery(root,View,img);Message("PASS    editor output menus, settings and file delivery");
            main.Add(img); main.Add(joined);
            main.Current!.Editor.PasteImage(img);
            P.AutoProject = true;
            var export = Path.Combine(root, "layered.png");
            Assert(main.Save(main.Current, dest: export) && File.Exists(Path.ChangeExtension(export, "prism")), "automatic layered copy");
            void ProbeDialog(Action go, string name)
            {
                bool inspected = false;
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    var dialog = Windows.OfType<Window>().Last(w => w.IsVisible && w != main);
                    try
                    {
                        var content = (FrameworkElement)dialog.Content;
                        int width = (int)Math.Ceiling(content.ActualWidth + content.Margin.Left + content.Margin.Right);
                        int height = (int)Math.Ceiling(content.ActualHeight + content.Margin.Top + content.Margin.Bottom);
                        var tabs = Walk(content).OfType<TabControl>().FirstOrDefault();
                        if (tabs != null)
                        {
                            for (int i = 0; i < tabs.Items.Count; i++)
                            {
                                tabs.SelectedIndex = i; content.UpdateLayout();
                                View(dialog, name + i, width, height);
                            }
                            if(name=="preferences")LocalizedSettings(root,dialog,tabs,View,width,height);
                            SettingsProof(root,dialog,tabs,name);
                        }
                        else View(dialog, name, width, height);
                        inspected = true;
                    }
                    finally { dialog.Close(); }
                }));
                go(); Assert(inspected, name + " dialog");
            }
            var baseDir=P.Folder;P.Folder=@"C:\Pictures\PrismSnap";
            ProbeDialog(() => Settings(main), "preferences");P.Folder=baseDir;
            ProbeDialog(()=>{var opt=rec.CreateOptions();opt.Opacity=0;opt.ShowInTaskbar=false;opt.ShowActivated=false;opt.ShowDialog();},"recordOptions");
            ProbeDialog(()=>Artboard.DrawingDialog(main,img,null),"movie-board");
            ProbeDialog(()=>ExternalApps.Manage(main,P,true),"editors");
            ProbeDialog(()=>MessageDraft.DialogFor(main,P,img).ShowDialog(),"mail");
            ProbeDialog(()=>MessageDraft.DialogFor(main,P,null,Path.Combine(root,"codec","basic.png")).ShowDialog(),"attachment");
            ProbeDialog(()=>NetworkExport.Create(main,P,img).ShowDialog(),"transfer");
            P.Tuning.Split=true;
            foreach(string mode in new[]{"color","details","illumination","soften","spotsettings"})ProbeDialog(()=>main.Current!.Editor.Run(mode),"tune-"+mode);
            P.Tuning.Split=false;
            ProbeDialog(()=>main.Current!.Editor.Run("alphaoptions"),"alpha");
            ProbeDialog(()=>main.Current!.Editor.Run("clonesettings"),"cloning");
            ProbeDialog(()=>main.Current!.Editor.Run("style"),"object-style");
            ProbeDialog(()=>main.Current!.Editor.Run("swatches"),"swatches");
            ProbeDialog(()=>main.Current!.Editor.Run("angle"),"turn");
            ProbeDialog(()=>main.Current!.Editor.Run("numbers"),"area");
            ProbeDialog(()=>main.Current!.Editor.Run("extend"),"stretch");
            ProbeDialog(main.ExportInterchange,"export-layers");
            ProbeDialog(main.New,"newImage");ProbeDialog(main.NumberedTabs,"numbered");
            ProbeDialog(()=>SizePanel(main,new System.Drawing.Size(800,600),(_,_)=>{}).ShowDialog(),"presets");
            ProbeDialog(()=>Dimensions.Show(main,img),"resize");
            ProbeDialog(()=>Dimensions.Show(main,img,true),"canvas");
            var oldPlanFolder=P.Plan.Folder;P.Plan.Folder=@"C:\Pictures\PrismSnap\Schedule";
            try{ProbeDialog(() => CreateSchedulePanel().ShowDialog(), "schedulePanel");}
            finally{P.Plan.Folder=oldPlanFolder;}
            ProbeDialog(()=>ShowColor(System.Drawing.Color.FromArgb(23,113,97)),"color");
            ProbeDialog(PinOptions,"pinOptions");
            ProbeDialog(() => main.Batch(2), "batch");
            ProbeDialog(()=>main.Scan(),"scanner");
            ProbeDialog(()=>SheetPrint.Show(main,new[]{img,joined}),"print");
            ProbeDialog(()=>PrintOptions(main,true),"pdf-defaults");
            var tall = Images.Join(Enumerable.Repeat(img, 11).ToArray(), true);
            var plan = new SheetPrint.Plan(new[] { tall }, true, 0, false, 10, true);
            Assert(plan.Count == 3 && Enumerable.Range(0, plan.Count).Sum(i => plan.Slice(i).Height) == tall.PixelHeight, "A4 three-page split without missing rows");
            using (var pdf = File.Create(Path.Combine(root, "pages.pdf"))) Images.WritePdf(pdf, plan);
            Assert(plan.Document(new Size(794, 1123), new Rect(10, 10, 774, 1103), 0, 2).Pages.Count == 3, "three print pages");
            main.Docs.ForEach(d => d.Editor.Dirty = false); main.Close();
            Assert(Desk == null, "editor close");
            DockBar.Hide();
            Message("PASS    complete"); Shutdown(0);
        }
        catch (Exception ex) { Message("FAIL    " + ex); Shutdown(1); }
    }
}
