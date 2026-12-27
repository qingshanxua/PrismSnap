using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static PrismSnap.Kit;
namespace PrismSnap;

internal static class CaptureLocale
{
    static readonly Dictionary<string,Dictionary<string,string>> tables=new();
    static readonly Dictionary<string,string> reference=new();
    static CaptureLocale()
    {
        using var file=new StreamReader(typeof(App).Assembly.GetManifestResourceStream("PrismSnap.Capture.tsv")!);
        var ids=file.ReadLine()!.Split('\t');
        while(file.ReadLine() is string line){
            if(line.Length==0)continue;
            string[] words=line.Split('\t');
            if(words.Length!=ids.Length||words.Any(string.IsNullOrWhiteSpace))throw new InvalidDataException("悬浮栏语言资源不完整。");
            var row=ids.Zip(words).ToDictionary(p=>p.First,p=>p.Second);
            tables.Add(words[0],row);
        }
        foreach(var (cmd,text) in App.Names)reference[text]=cmd;
        foreach(var (cmd,text) in App.Dest)reference[text]=cmd;
        foreach(var (cmd,text) in tables["zh-CN"])reference.TryAdd(text,cmd);
        foreach(var (cmd,labels) in new Dictionary<string,string>{
            ["open"]="打开文件…",["paste"]="从剪贴板导入",["new"]="新建图片…",["lastfolder"]="打开上次使用的目录",["folder"]="打开保存目录",
            ["editor"]="打开图片编辑器",["rec"]="录屏与剪辑",["scan"]="扫描仪获取…",["pdf"]="生成多页 PDF…",["stitch"]="拼接图片…",
            ["settings"]="设置与快捷键…|设置与快捷键|设置|输出设置…",["about"]="关于棱镜截图",["quit"]="退出棱镜截图",
            ["interval"]="连续定时截图…",["video"]="视频剪辑与转换…",["tools"]="屏幕工具|更多工具",["bar"]="显示悬浮栏"
        })foreach(var label in labels.Split('|'))reference[label]=cmd;
    }
    internal static IEnumerable<string> Codes=>tables.Keys;
    internal static string Lookup(string code,string key,string original)
    {
        if(code=="zh-CN"&&key!="native")return original;
        if(key=="ocr")return code=="zh-TW"?"辨識":"OCR";if(key=="pdf")return "PDF";
        return tables.TryGetValue(code,out var dict)&&dict.TryGetValue(key,out var label)?label:original;
    }
    internal static string Translate(string code,string text)
    {
        if(code=="zh-CN")return text;
        if(text.StartsWith("固定区域   "))return Lookup(code,"fixed","固定区域")+text[4..];
        if(reference.TryGetValue(text,out var key)){
            if(key=="about")return Lookup(code,key,text)+" PrismSnap";
            return Lookup(code,key,text);
        }
        return text switch{
            "生成多页 PDF…"=>"PDF…","无延迟"=>Lookup(code,"delay",text),
            "管理固定尺寸…"=>Lookup(code,"fixed","Fixed")+"…","固定尺寸和延迟…"=>Lookup(code,"settings",text)+"…",
            "捕捉与输出选项"=>Lookup(code,"output",text)+" · "+Lookup(code,"settings",text),
            "悬浮栏位置"=>Lookup(code,"bar",text)+" · ↔",
            "悬浮栏配色"=>Lookup(code,"bar",text)+" · "+Lookup(code,"picker",text),
            "还原" or "显示悬浮栏"=>Lookup(code,"bar",text),_=>text
        };
    }
}
internal sealed partial class Preferences
{
    public string Language{get;set;}="zh-CN";
    internal string L(string command,string original)=>CaptureLocale.Lookup(Language,command,original);
    internal string Caption(string original)
    {
        var result=CaptureLocale.Translate(Language,original);
        return result==original&&Language==UiLanguage.Current?UiLanguage.Text(original):result;
    }
    internal object[] Localize(object[] elements)
    {
        if(Language=="zh-CN")return elements;
        foreach(var item in elements.OfType<MenuItem>())if(item.Header is string text)
            item.Header=Caption(text);
        return elements;
    }
}
internal sealed partial class Palette
{
    MenuItem LanguageList()
    {
        var list=new MenuItem{Header=P.L("language","语言")+"  /  Language"};
        foreach(string code in CaptureLocale.Codes)list.Items.Add(Item(CaptureLocale.Lookup(code,"native",code),()=>app.SelectLocale(code),"",P.Language==code));
        return list;
    }
}
internal sealed partial class App
{
    internal void SelectLocale(string code)
    {
        if(!CaptureLocale.Codes.Contains(code))return;
        P.Language=code;P.Save();UiLanguage.Change(code);DockBar.Build();
        if(icon?.ContextMenuStrip is {} menu)
            Refresh(menu.Items);
        void Refresh(System.Windows.Forms.ToolStripItemCollection items)
        {
            foreach(System.Windows.Forms.ToolStripItem child in items){
                if(child.Tag is string key)child.Text=P.Caption(key);
                if(child is System.Windows.Forms.ToolStripMenuItem group)Refresh(group.DropDownItems);
            }
        }
    }
    internal void CheckLocales(string dir,Action<Window,string,int,int> view)
    {
        var old=P.Language;
        int i=0;
        foreach(string code in CaptureLocale.Codes){
            SelectLocale(code);
            DockBar.UpdateLayout();
            var region=CaptureItems().OfType<MenuItem>().First().Header.ToString();
            var editor=OutputItems().OfType<MenuItem>().First().Header.ToString();
            var labels=DockBar.Menu().OfType<MenuItem>().Select(it=>it.Header.ToString()).ToList();
            bool ok=region==P.L("rect",Names["rect"])&&editor==P.L("editor",Dest["editor"])&&labels.Any(t=>t!=null&&t.EndsWith("/  Language"))&&
                P.L("native","").Length>0&&P.L("ocr","识文字")== (code=="zh-CN"?"识文字":code=="zh-TW"?"辨識":"OCR")&&DockBar.ActualWidth<=SystemParameters.WorkArea.Width+2;
            File.AppendAllText(Path.Combine(dir,"languages.tsv"),$"locale.{code}\t{(ok?"PASS":"FAIL")}\t{P.L("native","")}  {region}  {editor}  {DockBar.ActualWidth:0} × {DockBar.ActualHeight:0}\n");
            if(!ok)throw new Exception("悬浮栏语言验证失败 "+code);
            if(code is "en" or "ja" or "de")view(DockBar,"toolbar-"+code,0,0);
            i++;
        }
        if(i!=22)throw new Exception("语言表数量异常。");
        SelectLocale(old);
    }
}
