using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using static PrismSnap.Kit;

namespace PrismSnap;
internal sealed partial class App
{
    static TextBox Field(object s, double width = 88) => new() { Text = s.ToString(), Width = width, Margin = new Thickness(0, 2, 0, 2) };
    static CheckBox Flag(string label, bool on) => new() { Content = label, IsChecked = on, MinHeight = 24 };
    static StackPanel Setting(string caption, params UIElement[] fields)
    {
        var t = T(caption, 13, Muted); t.Width = 110;
        var row = Row(t); foreach (var field in fields) row.Children.Add(field); return row.Space(0, 5, 0, 5);
    }
    static bool Range(TextBox field, int min, int max, out int n)
    {
        if (int.TryParse(field.Text, out n) && n >= min && n <= max) return true;
        Warn($"请输入 {min} 至 {max} 之间的整数。"); field.Focus(); field.SelectAll(); return false;
    }
    internal bool IntervalOptions()=>CreateSchedulePanel().ShowDialog()==true;
    internal void Settings(Window? parent)
    {
        var resets=new Dictionary<string,Action>();
        var d=new Preferences();
        var width = Field(P.Width); var height = Field(P.Height); var delay = Field(P.Delay);
        width.Name="FixedWidth";height.Name="FixedHeight";delay.Name="WaitSeconds";
        var cursor = Flag("截图包含鼠标指针", P.Cursor);cursor.Name="IncludeCursor";
        var top = Flag("悬浮栏始终置顶", P.KeepTop); var compact = Flag("紧凑图标模式", P.Compact); var fold = Flag("贴顶自动收起", P.AutoFold);
        var autoWas=LoginEnabled();
        var boot = Flag("登录 Windows 时启动", autoWas);boot.Name="StartWhenSignedIn";
        var hidden = Flag("启动时隐藏到托盘", P.StartHidden);hidden.Name="StartInTray";
        var general = Col(T("截取方式", 15, Ink, true).Space(0, 0, 0, 9),
            Setting("固定尺寸", width, T("×").Space(10, 0, 10), height, T("px", 12, Muted).Space(9)),
            Setting("截图延迟", delay, T("秒   ·   0 至 60", 12, Muted).Space(12)), Setting("鼠标", cursor),
            T("悬浮栏", 15, Ink, true).Space(0, 15, 0, 6), Row(top, compact.Space(16, 5, 0, 5), fold.Space(16, 5, 0, 5)), Row(boot, hidden.Space(18, 5, 0, 5)),
            T("快捷按钮", 15, Ink, true).Space(0, 16, 0, 6));
        var actions = new UniformGrid { Columns = 4, Name="QuickActions" };
        var selected = new Dictionary<string, CheckBox>();
        foreach (string cmd in QuickButtons)
        {
            var box = Flag(cmd=="workarea"?"去任务栏":Names[cmd], P.Actions.Contains(cmd)); box.Name="Quick_"+cmd;box.ToolTip=Names[cmd]; selected.Add(cmd, box); actions.Children.Add(box);
        }
        actions.SizeChanged+=(_,e)=>{if(e.WidthChanged)UiLanguage.FitQuickActions(actions);};
        UiLanguage.FitQuickActions(actions);
        general.Children.Add(actions);general.Children.Add(ShortcutButton().Space(0,10));
        var folder = Field(P.Folder, 295); var naming = Field(P.Naming, 367);
        var formats = new ComboBox { ItemsSource = ImageCodec.Types.ToList(), SelectedItem = P.Format, Width = 103 };
        var quality = Field(P.Quality, 60); var destination = new ComboBox { ItemsSource = Dest.Values.ToList(), SelectedItem = Dest[P.Destination], Width = 160 };
        var copy = Flag("同时复制到剪贴板", P.Copy); var save = Flag("同时保存文件", P.AutoSave);
        var stamp = Flag("添加日期和时间", P.Date); var text = Field(P.Watermark, 340);
        var project = Flag("另存可编辑副本", P.AutoProject);
        var companion=new ComboBox{Width=165,ItemsSource=new[]{"PRISM","FSC · 实验","FSCX · 实验"},SelectedIndex=P.CompanionType switch{"fsc"=>1,"fscx"=>2,_=>0},ToolTip="包含原始底图和标注。FSC / FSCX 为实验性兼容格式。"};
        string[] styles = { "", "shadow", "frame", "tear", "fade" };
        var edge = new ComboBox { Width = 145, ItemsSource = new[] { "无", "投影", "边框", "撕边", "边缘渐隐" }, SelectedIndex = Math.Max(0, Array.IndexOf(styles, P.BorderEffect)) };
        var tab = new TabControl { TabStripPlacement=Dock.Left, BorderBrush = B(Line), Background = B("White"), Height = Math.Max(312,Math.Min(550, SystemParameters.WorkArea.Height - 192)) };
        void Add(string name, UIElement content) => tab.Items.Add(new TabItem { Header = name, Padding = new Thickness(16, 8, 16, 8), Content = new ScrollViewer { Content = content, Padding = new Thickness(18), VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        Add("常规与悬浮栏", general);
        var content = Col(T("截图输出", 15, Ink, true).Space(0, 0, 0, 6));
        var main = Col(T("偏好设置", 21, Ink, true).Space(0, 0, 0, 17), tab).Space(23, 19, 23, 20);
        var win = Dialog(parent, "偏好设置", Math.Min(794,SystemParameters.WorkArea.Width-12), main);
        if (parent == DockBar) win.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var browse = Btn("浏览…", () =>
        {
            var dlg = new OpenFolderDialog { InitialDirectory = FilePattern.DirectoryName(folder.Text,DateTime.Now,P.Space), Title = "选择截图保存目录" };
            if (dlg.ShowDialog(win) == true) folder.Text = dlg.FolderName;
        });
        content.Children.Add(Setting("输出到", destination));
        content.Children.Add(Setting("附加操作", copy, save.Space(10, 5, 0, 5)));
        content.Children.Add(Setting("保存目录", folder, browse));
        content.Children.Add(T("%MYDOCUMENTS%   %MYDESKTOP%   %ONEDRIVE%   {date}",12,Muted).Space(110,1,0,5));
        content.Children.Add(Setting("图片格式", formats, T("JPEG 质量", 13, Muted).Space(17, 0, 10), quality));
        content.Children.Add(Setting("文件名模板", naming));
        content.Children.Add(T("{date} 日期      {time} 时间      {ms} 毫秒      重名自动编号", 12, Muted).Space(110, 0, 0, 12));
        content.Children.Add(T("自动标注", 15, Ink, true).Space(0, 9, 0, 5));
        content.Children.Add(Setting("时间戳", stamp)); content.Children.Add(Setting("文字水印", text));
        content.Children.Add(Setting("边缘效果", edge)); content.Children.Add(Setting("工程副本", project,companion.Space(12))); Add("保存与输出", content);
        var keys = Col(T("全局快捷键", 15, Ink, true), T("点击输入框后按组合键，按退格键清空。", 13, Muted).Space(0, 5, 0, 8));
        if (Failed.Count > 0) keys.Children.Add(T("不可用    " + string.Join("    ", Failed), 12, "#BA423D").Space(0, 1, 0, 9));
        var inputs = new Dictionary<string, TextBox>();
        keys.Children.Add(Row(Btn("经典 PrtSc 组合",()=>SetKeys(inputs,ClassicCaptureKeys,true)),
            Btn("恢复默认",()=>SetKeys(inputs,new Preferences().Keys)).Space(8),
            Btn("全部清空",()=>SetKeys(inputs,new Dictionary<string,string>())).Space(8)).Space(0,0,0,10));
        keys.Children.Add(T("经典预设会替换七项捕捉键。系统或其他程序可能已使用 PrtSc。",12,Muted).Space(0,0,0,9));
        foreach (var (cmd, name) in Names)
        {
            var input = Field(P.Keys.GetValueOrDefault(cmd,""), 215); input.IsReadOnly = true;input.Tag="gesture";
            input.PreviewKeyUp+=(_,ev)=>{if(ev.Key==Key.Snapshot){input.Text=FormatShortcut(new KeyGesture(Key.Snapshot,Keyboard.Modifiers));ev.Handled=true;}};
            if(alternate.TryGetValue(cmd,out var current))input.ToolTip="本次运行使用 "+current;
            input.PreviewKeyDown += (_, e) =>
            {
                Key key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key == Key.Tab || key == Key.Escape) return;
                e.Handled = true;
                if (key is Key.Delete or Key.Back) { input.Text = ""; return; }
                if (key is Key.LeftAlt or Key.RightAlt or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
                try
                {
                    var g = new KeyGesture(key, Keyboard.Modifiers);
                    input.Text = FormatShortcut(g);
                }
                catch { System.Media.SystemSounds.Beep.Play(); }
            };
            inputs.Add(cmd, input); keys.Children.Add(Setting(name, input, Btn("清空", () => input.Text = "").Space(6)));
        }
        Add("快捷键", keys);
        resets["常规与悬浮栏"]=()=>{
            width.Text=d.Width.ToString();height.Text=d.Height.ToString();delay.Text=d.Delay.ToString();cursor.IsChecked=d.Cursor;
            top.IsChecked=d.KeepTop;compact.IsChecked=d.Compact;fold.IsChecked=d.AutoFold;hidden.IsChecked=d.StartHidden;boot.IsChecked=false;
            foreach(var item in selected)item.Value.IsChecked=d.Actions.Contains(item.Key);
        };
        resets["保存与输出"]=()=>{
            folder.Text=d.Folder;formats.SelectedItem=d.Format;quality.Text=d.Quality.ToString();naming.Text=d.Naming;
            copy.IsChecked=d.Copy;save.IsChecked=d.AutoSave;stamp.IsChecked=d.Date;text.Text=d.Watermark;
            edge.SelectedIndex=0;destination.SelectedItem=Dest[d.Destination];project.IsChecked=d.AutoProject;companion.SelectedIndex=0;
        };
        resets["快捷键"]=()=>SetKeys(inputs,d.Keys);
        var more=MoreOptions(Add,naming,resets,destination);var desktop=DesktopPanel(Add,resets);
        var instruments=InstrumentOptions(Add,resets);
        var previewFiles=Flag("另存为时默认显示保存前后对比",P.AdvancedSave);
        var peek=Flag("在导出预览中按住 Alt 查看后方内容",P.AltPeek);
        var table=Flag("剪贴板与 Office 输出转换为 256 色",P.IndexedClipboard);
        var saving=Flag("显示正在保存提示",P.ShowSaveProgress);
        Add("格式与分享",Col(T("图片格式",15,Ink,true),previewFiles.Space(0,8),peek.Space(0,8),table.Space(0,8),saving.Space(0,8),
            T("默认格式设置也适用于自动保存。可在编辑器中按 Ctrl+Shift+E 预览。",12,Muted).Space(0,6,0,11),
            Btn("预览示例并设置格式…",()=>new ExportStudio(win,P,CodecChecks.Fixture(),formats.Text,"示例",true).ShowDialog()),
            T("发送到",15,Ink,true).Space(0,21,0,7),Row(Btn("管理外部编辑器…",()=>ExternalApps.Manage(win,P,false)),
            Btn("FTP 连接设置…",()=>NetworkExport.Create(win,P,null).ShowDialog()).Space(12)),
            T("FTP 密码只在当前对话框使用。邮件操作只创建本地草稿。",12,Muted).Space(0,12)));
        var direct=Toggle("输出到打印机时直接提交 1 份到默认打印机",P.QuietPrint);
        var customPdf=Toggle("常规保存和自动保存 PDF 时套用默认页面设置",P.PagePdf);
        Add("打印与 PDF",Col(T("打印",15,Ink,true),direct,T("仅作用于截图的打印输出。文件菜单中的打印始终显示预览。",12,Muted),
            Row(Btn("打印页面设置…",()=>PrintOptions(win,false)),Btn("选择系统默认打印机…",()=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:printers"){UseShellExecute=true}))).Space(0,12),
            T("PDF 页面",15,Ink,true).Space(0,22),customPdf,T("原尺寸模式保留各页像素。也可选择 A4、A5、Letter 或长图分页。",12,Muted),
            Btn("PDF 页面设置…",()=>PrintOptions(win,true)).Space(0,12),T("通过预览中的保存按钮单独确认页面设置。",12,Muted).Space(0,10)));
        resets["格式与分享"]=()=>{peek.IsChecked=d.AltPeek;previewFiles.IsChecked=d.AdvancedSave;table.IsChecked=d.IndexedClipboard;saving.IsChecked=d.ShowSaveProgress;};
        resets["打印与 PDF"]=()=>{direct.IsChecked=d.QuietPrint;customPdf.IsChecked=d.PagePdf;};
        var feedback=T("",12,Teal,true);feedback.VerticalAlignment=VerticalAlignment.Center;
        bool ResetActive(bool ask)
        {
            if(tab.SelectedItem is not TabItem {Header:string page}||!resets.TryGetValue(page,out var restore))return false;
            if(ask&&MessageBox.Show(win,"恢复“"+page+"”页的默认值？\n本页更改将在点击应用或确定后保存。独立对话框保存的配置不受影响。","重置本页",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return false;
            restore();feedback.Text="本页已重置，等待应用";return true;
        }
        tab.SelectionChanged+=(_,e)=>{if(e.Source==tab)feedback.Text="";};
        void Apply(bool close)
        {
            if (!Range(width, 1, 32766, out int w) || !Range(height, 1, 32766, out int h) || !Range(delay, 0, 60, out int seconds) || !Range(quality, 1, 100, out int q)) return;
            if (!Path.IsPathFullyQualified(FilePattern.DirectoryName(folder.Text,DateTime.Now,P.Space)) || string.IsNullOrWhiteSpace(naming.Text)) { Warn("请填写完整目录和文件名模板。"); return; }
            if (inputs.Values.Where(x => x.Text != "").GroupBy(x => BindingId(x.Text)).Any(g => g.Count() > 1)) { Warn("多个操作使用了相同的快捷键。"); return; }
            var toolsSave=instruments();if(toolsSave==null)return;
            var moreSave=more();if(moreSave==null)return;
            var desktopSave=desktop();if(desktopSave==null)return;
            if (boot.IsChecked == true != autoWas)
            {
                try{
                    ChangeLogin(boot.IsChecked==true);
                    autoWas=boot.IsChecked==true;
                }catch(Exception ex){Warn("设置登录启动失败。\n"+ex.GetBaseException().Message);return;}
            }
            toolsSave();moreSave();desktopSave();
            P.QuietPrint=IsOn(direct);P.PagePdf=IsOn(customPdf);
            P.AltPeek=IsOn(peek);P.AdvancedSave=previewFiles.IsChecked==true;P.ShowSaveProgress=saving.IsChecked==true;P.IndexedClipboard=table.IsChecked==true;
            P.Width = w; P.Height = h; P.Delay = seconds; P.Quality = q;
            P.Format = (string)formats.SelectedItem; P.Folder = folder.Text.Trim(); P.Naming = naming.Text.Trim(); P.Destination = Dest.Keys.ElementAt(destination.SelectedIndex);
            P.Actions = selected.Where(x => x.Value.IsChecked == true).Select(x => x.Key).ToArray(); P.Keys = inputs.ToDictionary(k => k.Key, v => v.Value.Text);
            P.Cursor = cursor.IsChecked == true; P.Compact = compact.IsChecked == true; P.KeepTop = top.IsChecked == true; P.StartHidden = hidden.IsChecked == true;
            P.Copy = copy.IsChecked == true; P.AutoSave = save.IsChecked == true; P.Date = stamp.IsChecked == true; P.Watermark = text.Text.Trim();
            P.AutoFold = fold.IsChecked == true; P.AutoProject = project.IsChecked == true; P.CompanionType=companion.SelectedIndex switch{1=>"fsc",2=>"fscx",_=>"prism"}; P.BorderEffect = styles[edge.SelectedIndex];
            try{P.Save();ApplyProfile();if(!Testing)Bind();DockBar.Build();Desk?.ApplyProfile();}
            catch(Exception ex){Warn("保存偏好设置失败。\n"+ex.GetBaseException().Message);return;}
            feedback.Text="已应用    "+DateTime.Now.ToString("HH:mm:ss");
            if(close)win.Close(); if (Failed.Count > 0) Warn("以下组合键未注册成功，请更换。\n" + string.Join("    ", Failed));
        }
        var footer = new DockPanel();
        var actionsRow=Row(Btn("取消",win.Close),Btn("应用",()=>Apply(false)).Space(9),Btn("确定",()=>Apply(true),"primary").Space(9));
        DockPanel.SetDock(actionsRow,Dock.Right);footer.Children.Add(actionsRow);
        var resetPage=Btn("重置本页",()=>ResetActive(true));DockPanel.SetDock(resetPage,Dock.Left);
        footer.Children.Add(resetPage);footer.Children.Add(feedback.Space(13));main.Children.Add(footer.Space(0,17));
        if(Testing)win.Tag=(Func<bool>)(()=>ResetActive(false));
        win.ShowDialog();
    }
}
