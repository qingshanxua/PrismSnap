using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using static PrismSnap.Kit;

namespace PrismSnap;
internal sealed partial class App
{
    static void LangCheck(string dir,string id,bool ok,string note)
    {
        File.AppendAllText(Path.Combine(dir,"languages.tsv"),$"translation.{id}\t{(ok?"PASS":"FAIL")}\t{note}\n");
        if(!ok)throw new InvalidOperationException(id+" "+note);
    }
    internal static IEnumerable<DependencyObject> UiTree(DependencyObject parent)
    {
        yield return parent;
        int count=VisualTreeHelper.GetChildrenCount(parent);
        for(int i=0;i<count;i++)
            foreach(var element in UiTree(VisualTreeHelper.GetChild(parent,i)))yield return element;
    }
    static HashSet<string> Rendered(DependencyObject top)=>UiTree(top).OfType<TextBlock>().Select(t=>t.Text.Trim()).ToHashSet();
    async Task LocaleProof(string dir,Action<Window,string,int,int> view)
    {
        void Check(string id,bool ok,string note)=>LangCheck(dir,id,ok,note);
        var saved=P.Language;
        var text=new TextBox{Text="保存"};
        var raw=UiLanguage.Preserve(T("截图"));
        var choice=new ComboBox{ItemsSource=new[]{"无","投影","撕边"},SelectedIndex=1};
        var save=Btn("保存",()=>{});
        var input=Dialog(null,"偏好设置",430,Col(T("更多工具"),choice,save,text,raw));
        var recent=P.Recent;P.Recent=new();
        var board=new Desk(this);
        var movie=new TimelineWindow(dir);
        var recorder=new RecorderWindow(@"C:\Pictures\PrismSnap",()=>Task.FromResult<Rect?>(null),null);
        var data=board.Content as FrameworkElement??throw new Exception();
        try{
            SelectLocale("en");input.Show();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            input.UpdateLayout();var seen=Rendered(input);
            Check("table",UiLanguage.Count>=2400&&input.Title=="Preferences   ·   PrismSnap",UiLanguage.Count+" 条标签和提示，窗口标题 "+input.Title);
            Check("loaded",seen.Contains("More tools")&&seen.Contains("Save")&&seen.Contains("Drop shadow"),"从 WPF Loaded 事件生成英文标签、按钮和下拉框  "+string.Join(", ",seen));
            Check("values",save.Content.ToString()=="保存"&&choice.SelectedItem?.ToString()=="投影"&&raw.Text=="截图"&&text.Text=="保存","按钮原值、下拉选择、用户文字、输入框保持不变");
            choice.SelectedIndex=2;input.UpdateLayout();Check("choice",Rendered(choice).Contains("Torn edge")&&choice.SelectedItem?.ToString()=="撕边","选中另一项时只更新界面，不改变数据项");
            using(var inputImage=new System.Drawing.Bitmap(700,400)){
                foreach(string cmd in new[]{"rect","pin","free","fixed","window","multi","scroll","picker","magnifier","crosshair","focus","ruler","angle"}){
                    using var overlay=new CaptureOverlay(cmd,inputImage,new System.Drawing.Rectangle(0,0,700,400),new System.Drawing.Size(420,280),(_,_)=>System.Drawing.Rectangle.Empty);
                    (string headline,string guidance)=overlay.BannerText();
                    Check("banner."+cmd,guidance.Contains("Esc")&&!(headline+guidance).Any(c=>c>='\u3400'&&c<='\u9fff'),headline+"    "+guidance);
                }
            }
            using(var ruler=new FloatingRule(new Instruments()))Check("ruler",ruler.Text.EndsWith("PrismSnap")&&ruler.Text.Contains("uler"),ruler.Text);
            var guide=HelpPanel(null,"scrolling delay");
            try{
                guide.Show();guide.UpdateLayout();
                var lang=guide.Field<ComboBox>("GuideLanguage");
                var heading=guide.Field<TextBlock>("GuideTitle");
                var copy=guide.Field<TextBlock>("GuideBody");
                var filter=guide.Field<TextBox>("Query");
                Check("guideSearch",lang.SelectedIndex==2&&heading.Text=="Scrolling capture"&&copy.Text.Contains("overlaps"),"英文界面自动载入英文帮助，双关键词查找滚动捕捉");
                view(guide,"handbook-en",(int)Math.Ceiling(guide.Width),(int)Math.Ceiling(guide.Height));
                lang.SelectedIndex=0;
                Check("guideChange",heading.Text=="长页面与滚动拼接"&&copy.Text.Contains("手动模式")&&filter.Text.Length==0,"切换手册语言，清空检索词、保留同一章节");
                lang.SelectedIndex=1;
                Check("guideTW",heading.Text.Contains("滾動")&&copy.Text.Contains("視窗"),"繁体手册主题和正文同步切换");
                lang.SelectedIndex=2;filter.Text="ctrl+alt active";
                Check("guideKeys",heading.Text=="Active hotkeys"&&copy.Text.Contains("Ctrl+Alt"),"快捷键按本次配置生成，英文搜索不区分大小写");
                filter.Text="__no_such_topic__";
                Check("guideEmpty",heading.Text=="No topics found","无匹配时显示当前手册语言提示");
                Check("guideCount",new[]{"en","zh-CN","zh-TW"}.All(lang=>Topics(lang).Count==27),"三种显示方式均有 26 章手册和本次快捷键表");
            }finally{guide.Close();}
            view(board,"welcome-en",1160,732);
            Check("home",Rendered(data).Contains("Capture and annotate")&&Rendered(data).Contains("Open image"),"英文欢迎页与文件操作");
            board.OpenPaths(new[]{Path.Combine(dir,"editor","artwork.prism")});
            var doc=board.Current!;var image=Images.Bytes(doc.Editor.Render());var path=doc.Path;var title=doc.Title;
            view(board,"editing-en",1280,832);
            Check("tools",Rendered(data).Contains("Arrow")&&Rendered(data).Contains("Copy"),"英文编辑工具与复制按钮");
            view(recorder,"recorder-en",570,608);view(movie,"timeline-en",990,696);
            var tags=Rendered((DependencyObject)recorder.Content);
            Check("recorder",tags.Contains("Capture area")&&tags.Any(x=>x.Contains("Record")),"录制主面板与开始按钮");
            var cuts=Rendered((DependencyObject)movie.Content);
            Check("timeline",cuts.Contains("Preview")&&cuts.Contains("Project"),"剪辑工具栏与成片预览");
            var labels=new StackPanel();
            var toggle=new CheckBox{Content="显示倒计时",IsChecked=true};
            var initial=Btn("开始编号",()=>{});
            var drop=new ComboBox{ItemsSource=new[]{"显示倒计时","箭头"},SelectedIndex=1};
            var keep=UiLanguage.Preserve(Col(T("开始编号"),T("显示倒计时")));
            labels.Children.Add(toggle);labels.Children.Add(initial);labels.Children.Add(drop);labels.Children.Add(keep);
            var regionDialog=Dialog(null,"捕捉细节",422,labels.Space(16,16,16,16));
            try{
                regionDialog.Show();regionDialog.UpdateLayout();
                int regions=0;
                foreach(var local in CaptureLocale.Codes.Where(c=>c is not ("zh-CN" or "zh-TW" or "en"))){
                    regions++;
                    SelectLocale(local);regionDialog.UpdateLayout();
                    var table=Regional.Instance;
                    var a=table.Text(local,"Arrow");var b=table.Text(local,"Show countdown");var c=table.Text(local,"Starting number");
                    Check("regional."+local,table.Available(local)>=120&&regionDialog.Title==table.Text(local,"Capture options")+"   ·   PrismSnap"&&
                        Rendered(toggle).Contains(b)&&Rendered(initial).Contains(c)&&Rendered(drop).Contains(a)&&Rendered(keep).Contains("开始编号")&&
                        drop.SelectedItem?.ToString()=="箭头"&&toggle.IsChecked==true&&initial.Content?.ToString()=="开始编号",
                        CaptureLocale.Lookup(local,"native",local)+"  "+a+"  ·  "+b+"  ·  "+c+"  "+table.Available(local)+" / "+table.Total);
                    if(local is "de" or "fr" or "ja" or "ru" or "pt-BR" or "ko"){
                        view(board,"editing-"+local,1280,832);
                        Check("tools."+local,Rendered(data).Contains(a)&&!Rendered(data).Contains("箭头"),"核对绘图工具名称，画布内容独立保留");
                        if(local is "ru" or "fr"){view(recorder,"recorder-"+local,570,608);view(movie,"timeline-"+local,990,696);}
                    }
                }
                Check("regions",regions==19,"切换 19 套地区语言后再切回繁体和简体");
            }finally{regionDialog.Close();}
            SelectLocale("zh-TW");input.UpdateLayout();
            view(board,"editing-tw",1280,832);
            Check("han",Rendered(input).Contains("儲存")&&UiLanguage.Text("复制")== "複製"&&UiLanguage.Text("窗口")=="視窗","繁体转换、文件操作和界面用语");
            SelectLocale("zh-CN");UiLanguage.Apply(data);input.UpdateLayout();
            Check("reset",Rendered(input).Contains("更多工具")&&Rendered(input).Contains("撕边")&&text.Text=="保存"&&choice.SelectedIndex==2,
                "切回简体后保留输入和选中序号");
            Check("bytes",path==doc.Path&&title==doc.Title&&image.SequenceEqual(Images.Bytes(doc.Editor.Render())),"切换语言前后，工程路径、标题和画布 PNG 全字节一致");
        }finally{
            input.Close();movie.Close();recorder.Close();board.Docs.ForEach(d=>d.Editor.Dirty=false);board.Close();
            P.Recent=recent;SelectLocale(saved);
        }
    }
    void LocalizedSettings(string root,Window dlg,TabControl tabs,Action<Window,string,int,int> view,int width,int height)
    {
        int old=tabs.SelectedIndex;string locale=P.Language;
        var items=tabs.Items.Cast<TabItem>().ToArray();
        var labels=items.Select(t=>t.Header).ToArray();
        try{
            tabs.SelectedIndex=0;dlg.UpdateLayout();
            var quick=UiTree(dlg).OfType<System.Windows.Controls.Primitives.UniformGrid>().Single(s=>s.Name=="QuickActions");
            var boxes=quick.Children.OfType<CheckBox>().ToArray();
            foreach(var code in CaptureLocale.Codes){
                SelectLocale(code);dlg.UpdateLayout();UiLanguage.FitQuickActions(quick);dlg.UpdateLayout();
                double required=boxes.Max(c=>UiLanguage.WidthOf(UiLanguage.Text(c.Content.ToString()!),c.FontSize)+27);
                double cell=quick.ActualWidth/quick.Columns;
                LangCheck(root,"quick."+code,quick.Columns>=1&&boxes.Length==28&&cell+1>=required,
                    $"快捷按钮 {code}，{quick.Columns} 列，单列 {cell:F0}，最长标签及控件需要 {required:F0}");
            }
            SelectLocale("en");view(dlg,"preferences-en",width,height);
            LangCheck(root,"tabs",Rendered(dlg).Contains("General")&&items.Select(t=>t.Header).SequenceEqual(labels),"偏好设置显示英文，原页签名继续用于重置");
            tabs.SelectedItem=items.First(t=>Equals(t.Header,"保存与输出"));dlg.UpdateLayout();
            view(dlg,"output-en",width,height);
            ComboBox list=UiTree(dlg).OfType<ComboBox>().Single(c=>c.Items.Contains("边缘渐隐"));
            int first=list.SelectedIndex;
            try{
                list.SelectedIndex=4;list.UpdateLayout();
                LangCheck(root,"settings",Rendered(list).Contains("Faded edges")&&Equals(list.SelectedItem,"边缘渐隐"),"边缘效果下拉框更改后仍为第 5 项");
                foreach(string language in new[]{"de","ja","ru"}){
                    SelectLocale(language);dlg.UpdateLayout();
                    int here=tabs.SelectedIndex;
                    tabs.SelectedIndex=0;dlg.UpdateLayout();
                    view(dlg,"preferences-"+language,width,height);
                    tabs.SelectedIndex=here;dlg.UpdateLayout();
                    LangCheck(root,"options."+language,list.SelectedIndex==4&&Equals(list.SelectedItem,"边缘渐隐")&&items.Select(t=>t.Header).SequenceEqual(labels),
                        "从输出设置切换页面与地区语言，设置原值及页签标识保持不变");
                }
                SelectLocale("zh-TW");dlg.UpdateLayout();
                LangCheck(root,"preferences",Equals(list.SelectedItem,"边缘渐隐")&&list.SelectedIndex==4,"在偏好设置中即时切换繁体，保留当前效果");
            }finally{list.SelectedIndex=first;}
        }finally{
            SelectLocale(locale);tabs.SelectedIndex=old;dlg.UpdateLayout();
        }
    }
}
