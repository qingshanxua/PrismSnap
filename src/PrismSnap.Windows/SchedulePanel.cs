using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using static PrismSnap.Kit;

namespace PrismSnap;
internal sealed partial class App
{
    static TextBox Field(string text)=>new(){Text=text,MinWidth=90,Padding=new Thickness(7,5,7,5),VerticalAlignment=VerticalAlignment.Center};
    static ComboBox Choice(string[] items,int index)
        =>new(){ItemsSource=items,SelectedIndex=Math.Clamp(index,0,items.Length-1),MinWidth=128,VerticalAlignment=VerticalAlignment.Center};
    internal static FrameworkElement SettingRow(string label,FrameworkElement input,string? suffix=null)
    {
        var root=new DockPanel {Margin=new Thickness(0,4,0,4)};
        var title=T(label,13,Muted);title.Width=140;root.Children.Add(title);
        if(suffix!=null){var after=T(suffix,12,Muted).Space(8);DockPanel.SetDock(after,Dock.Right);root.Children.Add(after);}
        root.Children.Add(input);return root;
    }
    static CheckBox Toggle(string caption,bool on)=>new(){Content=caption,IsChecked=on,Margin=new Thickness(0,6,18,6),VerticalAlignment=VerticalAlignment.Center};
    static bool IsOn(CheckBox value)=>value.IsChecked==true;
    static void TabSection(TabControl tabs,string title,UIElement body)
    {
        var view=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Padding=new Thickness(8,10,12,8)};
        tabs.Items.Add(new TabItem{Header=title,Content=view,Padding=new Thickness(16,8,16,8)});
    }
    internal Window TemplateLibrary(Window? owner,List<string> initial,string selected,Action<List<string>,string> accept)
    {
        var entries=new System.Collections.ObjectModel.ObservableCollection<string>(initial);
        var editor=Field(selected);
        var list=new ListBox{ItemsSource=entries,MinHeight=135,MaxHeight=235,Padding=new Thickness(6),BorderBrush=B(Line)};
        var note=T("",13,Teal,true);note.TextWrapping=TextWrapping.Wrap;
        var panel=Col(T("常用文件名模板",18,Ink,true),T("选择模板后可修改或移动它，确定后应用列表与当前模板。",12,Muted).Space(0,6,0,14),list);
        var win=Dialog(owner,"文件名模板",488,panel.Space(20,18,20,20));
        void ShowName(){
            try{note.Text="示例    "+FilePattern.RenderFor(editor.Text,DateTime.Now,1,1920,1080,P.Space);note.Foreground=B(Teal);}
            catch(Exception ex){note.Text=ex.Message;note.Foreground=B("#B73D36");}
        }
        editor.TextChanged+=(_,_)=>ShowName();ShowName();
        list.SelectionChanged+=(_,_)=>{if(list.SelectedItem is string text)editor.Text=text;};
        list.SelectedItem=selected;
        void Move(int n){
            int i=list.SelectedIndex,j=i+n;if(i<0||j<0||j>=entries.Count)return;
            entries.Move(i,j);list.SelectedIndex=j;list.ScrollIntoView(entries[j]);
        }
        bool Valid(){
            try{_=FilePattern.Render(editor.Text,DateTime.Now,1);return !string.IsNullOrWhiteSpace(editor.Text);}
            catch(Exception ex){note.Text=ex.Message;return false;}
        }
        void Insert(bool replace){
            if(!Valid())return;
            var text=editor.Text;int i=list.SelectedIndex,duplicate=entries.IndexOf(text);
            if(duplicate>=0){list.SelectedIndex=duplicate;return;}
            if(replace&&i>=0)entries[i]=text;else entries.Add(text);
            list.SelectedItem=text;list.ScrollIntoView(text);
        }
        panel.Children.Add(Row(Btn("上移",()=>Move(-1)),Btn("下移",()=>Move(1)),Btn("移除",()=>{
            int i=list.SelectedIndex;if(i<0)return;entries.RemoveAt(i);list.SelectedIndex=Math.Min(i,entries.Count-1);
        })).Space(0,8,0,14));
        panel.Children.Add(editor);panel.Children.Add(note.Space(0,7));
        panel.Children.Add(T("$Y $M $D 日期    $H $N $S 时间    # 序号    @ 随机字符",12,Muted).Space(0,8));
        panel.Children.Add(Row(Btn("添加",()=>Insert(false)),Btn("替换",()=>Insert(true)),Btn("取消",win.Close).Space(22),
            Btn("确定",()=>{if(Valid()){accept(entries.ToList(),editor.Text);win.Close();}},"primary").Space(6)).Space(0,17));
        return win;
    }
    internal Window CreateSchedulePanel()
    {
        var p=P.Plan.Clone();if(string.IsNullOrWhiteSpace(p.Folder))p.Folder=P.Folder;
        var heading=Col(T("自动截图",21,Ink,true),T("设定截取范围、时间和输出方式。开始前可再次框选范围。",13,Muted).Space(0,6,0,14));
        var tabs=new TabControl{Height=Math.Clamp(SystemParameters.WorkArea.Height-292,275,420)};
        var root=Col(heading,tabs).Space(22,18,22,18);
        var win=Dialog(Desk?.IsVisible==true?Desk:null,"自动截图",636,root);
        var actions=new[]{"full","workarea","monitor","window","rect","fixed","last"};
        var mode=Choice(new[]{"全部屏幕","当前屏幕（排除任务栏）","当前屏幕","窗口或对象","矩形区域","固定尺寸区域","上次区域"},Array.IndexOf(actions,p.Capture));
        var width=Field(p.Width.ToString());var height=Field(p.Height.ToString());
        var interval=Field((p.IntervalMs/1000.0).ToString("0.###"));var limit=Field(p.Limit.ToString());
        var duration=Field(p.Duration.ToString());
        var cursor=Toggle("包含鼠标指针",p.Cursor);
        var own=Toggle("截取时隐藏悬浮栏和图片编辑器",p.SkipOwnWindows);
        var d=Field(p.Folder);
        var choose=Btn("浏览…",()=>{
            var fd=new OpenFolderDialog{InitialDirectory=d.Text,Title="自动截图输出文件夹"};
            if(fd.ShowDialog(win)==true)d.Text=fd.FolderName;
        });
        var path=new DockPanel();DockPanel.SetDock(choose,Dock.Right);path.Children.Add(choose);path.Children.Add(d);
        var sub=Toggle("每天建立子文件夹",p.DateFolder);
        var fixedRow=SettingRow("宽 × 高",Row(width,T(" × ").Space(4,0,4),height),"像素");
        void Fixed()=>fixedRow.Visibility=actions[mode.SelectedIndex]=="fixed"?Visibility.Visible:Visibility.Collapsed;
        mode.SelectionChanged+=(_,_)=>Fixed();Fixed();
        TabSection(tabs,"捕捉",Col(SettingRow("截取范围",mode),fixedRow,SettingRow("间隔",interval,"秒，最低 0.2 秒"),
            SettingRow("总张数",limit,"0 表示持续到停止"),SettingRow("持续时间",duration,"秒，0 表示不限"),SettingRow("保存位置",path),
            Row(sub,cursor),own,T("按下停止键或在托盘中选择「停止连续截图」可随时结束。",12,Muted).Space(0,6)));
        var enabled=Toggle("按计划运行",p.Scheduled);var recurring=Toggle("每周重复",p.Repeat);
        var first=p.Start>DateTime.Now?p.Start:DateTime.Now.AddMinutes(2);var last=p.End>first?p.End:first.AddHours(1);
        if(p.Repeat){first=DateTime.Today.Add(p.Start.TimeOfDay);last=DateTime.Today.Add(p.End.TimeOfDay);}
        var from=new DatePicker{SelectedDate=first.Date,Width=154};var until=new DatePicker{SelectedDate=last.Date,Width=154};
        var start=Field(first.ToString("HH:mm:ss"));var end=Field(last.ToString("HH:mm:ss"));
        var days=Enumerable.Range(0,7).Select(i=>Toggle("日一二三四五六"[i].ToString(),(p.Week&(1<<i))!=0)).ToArray();
        var weekdays=Row(days);
        var timePanel=Col(recurring,SettingRow("开始",Row(from,start.Space(8))),SettingRow("结束",Row(until,end.Space(8))),
            SettingRow("每周",weekdays),T("一次计划按日期执行。每周计划可跨过午夜，归属开始日。",12,Muted).Space(0,8),
            T("重复计划的总张数设为 0 后，可持续等待下一次计划。",12,Muted).Space(0,8));
        void Sync(){timePanel.IsEnabled=IsOn(enabled);from.IsEnabled=until.IsEnabled=!IsOn(recurring);weekdays.IsEnabled=IsOn(recurring);}
        enabled.Click+=(_,_)=>Sync();recurring.Click+=(_,_)=>Sync();Sync();
        TabSection(tabs,"计划",Col(enabled,timePanel));
        var fmt=ImageCodec.ExportTypes;var ext=Choice(fmt.Select(s=>s.ToUpperInvariant()).ToArray(),Array.IndexOf(fmt,p.Format));
        var quality=Field(p.Quality.ToString());var palette=new[]{0,2,4,8,16,32,64,128,256};
        var colors=Choice(palette.Select(n=>n==0?"原色":n+" 色").ToArray(),Array.IndexOf(palette,p.Colors));
        var gray=Toggle("输出灰度图",p.Gray);
        var sampling=Choice(new[]{"4:4:4  完整颜色","4:2:2  水平采样","4:2:0  体积更小"},p.Sampling);
        var sharp=Toggle("增强 YUV 转换",p.SharpYuv);
        var lossless=Toggle("无损",p.WebpLossless);
        var paper=Toggle("使用 PDF 页面设置",p.ProfilePdf);
        var jpegRow=SettingRow("JPEG 颜色采样",sampling);
        var webpRow=SettingRow("WebP 编码",Row(lossless,sharp));
        var pdfRow=SettingRow("PDF 页面",Row(paper,Btn("页面设置…",()=>PrintOptions(win,true))));
        void ShowFormat(){
            string type=fmt[ext.SelectedIndex];
            jpegRow.Visibility=type=="jpg"?Visibility.Visible:Visibility.Collapsed;
            webpRow.Visibility=type=="webp"?Visibility.Visible:Visibility.Collapsed;
            pdfRow.Visibility=type=="pdf"?Visibility.Visible:Visibility.Collapsed;
            quality.IsEnabled=type is "jpg" or "avif" or "jxl" or "jp2"||type=="webp"&&!IsOn(lossless)||type=="pdf"&&!IsOn(paper);
            sharp.IsEnabled=!IsOn(lossless);
        }
        ext.SelectionChanged+=(_,_)=>ShowFormat();lossless.Click+=(_,_)=>ShowFormat();paper.Click+=(_,_)=>ShowFormat();ShowFormat();
        var counter=Field(p.Counter.ToString());var daily=Toggle("新的一天从 1 开始",p.ResetDaily);
        var templates=new System.Collections.ObjectModel.ObservableCollection<string>(P.Templates);
        var pattern=new ComboBox{ItemsSource=templates,IsEditable=true,Text=p.Template,MinWidth=184};
        var manage=Row(Btn("加入常用模板",()=>{if(!string.IsNullOrWhiteSpace(pattern.Text)&&!templates.Contains(pattern.Text))templates.Add(pattern.Text);}),
            Btn("从列表移除",()=>{var value=pattern.Text;templates.Remove(value);pattern.Text=value;}).Space(8),
            Btn("管理…",()=>{
                var m=TemplateLibrary(win,templates.ToList(),pattern.Text,(items,current)=>{
                    templates.Clear();foreach(var item in items)templates.Add(item);pattern.Text=current;
                });m.ShowDialog();
            }).Space(8));
        var sample=T("",12,Teal,true);
        void TryName(){
            try{sample.Text=FilePattern.RenderFor(pattern.Text,DateTime.Now,int.TryParse(counter.Text,out int i)?i:1,p.Width,p.Height,P.Space)+"."+fmt[ext.SelectedIndex];}
            catch(Exception ex){sample.Text=ex.Message;}
        }
        pattern.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,new TextChangedEventHandler((_,_)=>TryName()));
        ext.SelectionChanged+=(_,_)=>TryName();counter.TextChanged+=(_,_)=>TryName();TryName();
        TabSection(tabs,"文件",Col(SettingRow("格式",ext),SettingRow("图片质量",quality,"1 至 100"),SettingRow("颜色数量",Row(colors,gray.Space(12))),
            jpegRow,webpRow,pdfRow,SettingRow("文件名模板",pattern),SettingRow("模板列表",manage),SettingRow("连续编号起点",Row(counter,Btn("重置",()=>counter.Text="1"),daily)),
            SettingRow("示例",sample),T("$Y $M $D 年月日，$H $N $S 时分秒，# 序号，@ 随机字符。",12,Muted).Space(0,10)));
        var stamp=Toggle("叠加日期与时间",p.DateStamp);var style=new ComboBox{IsEditable=true,ItemsSource=DateStyles,Text=p.StampFormat};
        var stampFont=Field(p.StampSize.ToString());var color=Field(p.StampColor);
        var location=Choice(Positions,p.StampPosition);var shadow=Toggle("文字阴影",p.StampShadow);
        TabSection(tabs,"时间戳",Col(stamp,SettingRow("时间格式",style),SettingRow("字号",stampFont,"像素"),SettingRow("颜色",color,"#RRGGBB"),SettingRow("位置",location),shadow));
        var controls=Toggle("显示控制栏",p.Controls);var taskbar=Toggle("在任务栏显示窗口",p.Taskbar);
        var open=Toggle("完成后打开文件夹",p.Open);var border=Toggle("截取前显示红色边框",p.Border);
        var stay=Toggle("运行期间保持屏幕唤醒",p.PreventSleep);var exit=Toggle("正常完成后退出棱镜截图",p.Exit);
        var stopKey=Field(P.Keys.GetValueOrDefault("series-stop","Ctrl+Alt+End"));
        var pauseKey=Field(P.Keys.GetValueOrDefault("series-pause","Ctrl+Alt+Home"));
        TabSection(tabs,"控制",Col(Row(controls,taskbar),Row(open,border),Row(stay,exit),SettingRow("暂停 / 继续",pauseKey),SettingRow("停止",stopKey),
            T("例如 Ctrl+Alt+End。隐藏控制栏后，仍可从托盘停止。",12,Muted).Space(0,12)));
        var error=T("",12,"#C33546");error.TextWrapping=TextWrapping.Wrap;
        var reset=Btn("重置此页",()=>{
            var defaults=new SeriesPlan();
            switch(tabs.SelectedIndex){
                case 0:mode.SelectedIndex=0;interval.Text="5";limit.Text="10";duration.Text="0";d.Text=P.Folder;sub.IsChecked=cursor.IsChecked=false;own.IsChecked=true;width.Text="800";height.Text="600";break;
                case 1:enabled.IsChecked=recurring.IsChecked=false;start.Text="09:00:00";end.Text="18:00:00";from.SelectedDate=until.SelectedDate=DateTime.Today;for(int i=0;i<7;i++)days[i].IsChecked=i>0&&i<6;Sync();break;
                case 2:ext.SelectedIndex=0;quality.Text="94";sampling.SelectedIndex=colors.SelectedIndex=0;gray.IsChecked=lossless.IsChecked=false;sharp.IsChecked=paper.IsChecked=daily.IsChecked=true;counter.Text="1";templates.Clear();foreach(var src in P.Templates)templates.Add(src);pattern.Text=defaults.Template;ShowFormat();break;
                case 3:stamp.IsChecked=false;style.Text=defaults.StampFormat;stampFont.Text="18";color.Text=defaults.StampColor;location.SelectedIndex=5;shadow.IsChecked=true;break;
                case 4:controls.IsChecked=taskbar.IsChecked=true;open.IsChecked=border.IsChecked=exit.IsChecked=stay.IsChecked=false;pauseKey.Text="Ctrl+Alt+Home";stopKey.Text="Ctrl+Alt+End";break;
            }
        });
        var act=Row(reset,Btn("取消",win.Close),Btn("开始捕捉",()=>Submit(),"primary"));act.HorizontalAlignment=HorizontalAlignment.Right;
        root.Children.Add(error.Space(0,8));root.Children.Add(act.Space(0,6));
        void Submit()
        {
            try
            {
                int Parse(TextBox box,int min,int max,string name)
                {
                    if(!int.TryParse(box.Text,out int result)||result<min||result>max)throw new ArgumentException($"{name}需在 {min} 和 {max} 之间。");
                    return result;
                }
                p.Capture=actions[mode.SelectedIndex];p.Width=Parse(width,1,50000,"宽度");p.Height=Parse(height,1,50000,"高度");
                if(!double.TryParse(interval.Text,out var seconds)||!double.IsFinite(seconds)||seconds<.2||seconds>86400)throw new ArgumentException("间隔需在 0.2 和 86400 秒之间。");
                p.IntervalMs=(int)Math.Round(seconds*1000);p.Limit=Parse(limit,0,10000000,"总张数");p.Duration=Parse(duration,0,31536000,"持续时间");
                p.Cursor=IsOn(cursor);p.DateFolder=IsOn(sub);p.SkipOwnWindows=IsOn(own);
                if(!Path.IsPathFullyQualified(FilePattern.DirectoryName(d.Text,DateTime.Now,P.Space)))throw new ArgumentException("请指定完整的输出路径。");
                p.Folder=d.Text.Trim();p.Workspace=P.Space;p.Scheduled=IsOn(enabled);p.Repeat=IsOn(recurring);
                if(p.Scheduled)
                {
                    if(!TimeSpan.TryParse(start.Text,out var a)||!TimeSpan.TryParse(end.Text,out var z)||a<TimeSpan.Zero||z<TimeSpan.Zero||a.TotalDays>=1||z.TotalDays>=1)throw new ArgumentException("时间格式为 HH:mm:ss。");
                    p.Start=(from.SelectedDate??DateTime.Today).Date.Add(a);p.End=(until.SelectedDate??DateTime.Today).Date.Add(z);
                    p.Week=days.Select((c,i)=>IsOn(c)?1<<i:0).Sum();
                    if(p.WindowAt(DateTime.Now)==null)throw new ArgumentException("请检查起止时间、日期和星期选择，计划需要包含未来时段。");
                }
                p.Format=fmt[ext.SelectedIndex];p.Quality=Parse(quality,1,100,"质量");p.Colors=palette[colors.SelectedIndex];p.Gray=IsOn(gray);
                p.Sampling=sampling.SelectedIndex;p.SharpYuv=IsOn(sharp);p.WebpLossless=IsOn(lossless);p.ProfilePdf=IsOn(paper);
                p.Template=pattern.Text;p.Counter=Parse(counter,1,999999999,"编号");p.ResetDaily=IsOn(daily);
                _=FilePattern.Render(p.Template,DateTime.Now,p.Counter);
                p.DateStamp=IsOn(stamp);p.StampFormat=style.Text;_=DateTime.Now.ToString(p.StampFormat);
                p.StampSize=Parse(stampFont,6,360,"字号");p.StampColor=color.Text;_=B(p.StampColor);
                p.StampPosition=location.SelectedIndex;p.StampShadow=IsOn(shadow);
                p.Controls=IsOn(controls);p.Taskbar=IsOn(taskbar);p.Open=IsOn(open);p.Border=IsOn(border);p.PreventSleep=IsOn(stay);p.Exit=IsOn(exit);
                var proposed=new Dictionary<string,string>(P.Keys){["series-stop"]=stopKey.Text.Trim(),["series-pause"]=pauseKey.Text.Trim()};
                foreach(var key in proposed.Where(k=>k.Key.StartsWith("series-")).Select(k=>k.Value).Where(k=>k!=""))
                {
                    if(proposed.Values.Count(k=>!string.IsNullOrWhiteSpace(k)&&BindingId(k)==BindingId(key))>1)throw new ArgumentException("快捷键重复，请换一组。");
                    _=new System.Windows.Input.KeyGestureConverter().ConvertFromInvariantString(key);
                }
                Directory.CreateDirectory(FilePattern.DirectoryName(p.Folder,DateTime.Now,P.Space));
                P.Keys=proposed;P.Templates=templates.ToList();P.Plan=p;P.Interval=(int)seconds;P.Count=p.Limit;
                if(!Testing){Bind();P.Save();if(Failed.Contains(stopKey.Text)||Failed.Contains(pauseKey.Text))Notify("部分快捷键被占用，请使用控制栏或托盘菜单。");}
                win.DialogResult=true;
            }catch(Exception ex){error.Text=ex.GetBaseException().Message;}
        }
        return win;
    }
    internal static readonly string[] Positions={"左上角","顶部居中","右上角","左下角","底部居中","右下角"};
    internal static readonly string[] DateStyles={"yyyy-MM-dd HH:mm:ss","yyyy年M月d日 HH:mm:ss","yyyy/MM/dd","D","HH:mm:ss","HH:mm:ss.fff"};
}
