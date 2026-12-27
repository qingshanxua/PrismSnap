using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using static PrismSnap.Kit;

namespace PrismSnap;
internal sealed partial class App
{
    internal Func<SaveFileDialog,bool>? GuideDestination;
    internal void ExportGuide(Window owner,string? language=null)
    {
        string code=language??HelpLanguage;
        var choose=new SaveFileDialog{
            FileName="PrismSnap-2.0-"+code,
            Title=UiLanguage.Text("保存离线教程…"),
            Filter=UiLanguage.Text("离线网页")+" (*.html)|*.html|Markdown (*.md)|*.md",
            AddExtension=true,OverwritePrompt=true,ValidateNames=true
        };
        try{
            if(!(GuideDestination?.Invoke(choose)??choose.ShowDialog(owner)==true))return;
            var path=choose.FileName;
            string data=Path.GetExtension(path).ToLowerInvariant() switch{
                ".html" or ".htm" => GuideHtml(code),
                ".md" => GuideMarkdown(code),
                _=>throw new ArgumentException(UiLanguage.Text("仅支持 HTML 和 Markdown 教程。"))
            };
            Images.Write(path,tmp=>File.WriteAllText(tmp,data,new UTF8Encoding(false)));
            Notify("离线教程已保存");
        }catch(Exception e){Warn(UiLanguage.Text("保存离线教程失败。")+"\n"+e.GetBaseException().Message);}
    }
    string GuideMarkdown(string code)
    {
        var result=new StringBuilder("# PrismSnap 2.0\n");
        foreach(var topic in Topics(code))
            result.Append("\n## ").Append(topic.Head).Append("\n\n").Append(topic.Body.Replace("\n","  \n")).Append('\n');
        return result.ToString();
    }
    string GuideHtml(string code)
    {
        using var file=typeof(App).Assembly.GetManifestResourceStream("PrismSnap.GuideTemplate.html")??throw new InvalidDataException("未找到帮助文件");
        using var reader=new StreamReader(file);
        var chapters=Topics(code);
        var nav=new StringBuilder();var body=new StringBuilder();
        string T(string cn,string en)=>WebUtility.HtmlEncode(code=="en"?en:UiLanguage.Readable(code,cn));
        static string Escape(string text)=>WebUtility.HtmlEncode(text);
        for(int j=0;j<chapters.Count;j++){
            string index=(j+1).ToString("00",System.Globalization.CultureInfo.InvariantCulture);
            string head=Escape(chapters[j].Head);
            nav.Append($"<a href=\"#topic{index}\"><i>{index}</i>{head}</a>\n");
            body.Append($"<section id=\"topic{index}\"><div class=\"head\">{index} / {chapters.Count}</div><h2>{head}</h2>\n");
            foreach(string line in chapters[j].Body.Split('\n',StringSplitOptions.RemoveEmptyEntries)){
                int sep=j==1?line.IndexOf("      ",StringComparison.Ordinal):-1;
                if(sep>0)body.Append($"<div class=\"hot\"><span>{Escape(line[..sep])}</span><kbd>{Escape(line[(sep+6)..])}</kbd></div>\n");
                else body.Append($"<p>{Escape(line)}</p>\n");
            }
            body.Append("</section>\n");
        }
        return reader.ReadToEnd().Replace("@@LANG@@",code).Replace("@@NAME@@",T("使用手册","User guide"))
            .Replace("@@SEARCH@@",T("搜索使用手册","Search the guide")).Replace("@@PRINT@@",T("打印","Print"))
            .Replace("@@EMPTY@@",T("未找到主题，请缩短检索文字。","No topics found. Try a shorter search."))
            .Replace("@@NAV@@",nav.ToString()).Replace("@@BODY@@",body.ToString());
    }

    internal void GuideExportProof(string root)
    {
        if(!Testing)throw new InvalidOperationException();
        string dir=Directory.CreateDirectory(Path.Combine(root,"guide-export")).FullName;
        using var log=new StreamWriter(Path.Combine(dir,"guide.tsv")){AutoFlush=true};
        void Check(string key,bool yes,string title){
            log.WriteLine($"guidebook.{key}\t{(yes?"PASS":"FAIL")}\t{title}");
            if(!yes)throw new InvalidDataException(title);
        }
        var keep=P;var original=GuideDestination;
        try{
            P=new(){Folder=dir,Language="zh-CN"};
            foreach(string code in new[]{"zh-CN","zh-TW","en"}){
                var guide=HelpPanel(null);
                try{
                    guide.Show();guide.UpdateLayout();
                    var language=DialogProof.Field<System.Windows.Controls.ComboBox>(guide,"GuideLanguage");
                    language.SelectedIndex=code=="en"?2:code=="zh-TW"?1:0;
                    string html=Path.Combine(dir,code+".html"),md=Path.Combine(dir,code+".md");
                    var save=DialogProof.Field<System.Windows.Controls.Button>(guide,"GuideSave");
                    GuideDestination=d=>{
                        Check("dialog."+code,d.Filter.Contains("*.html")&&d.Filter.Contains("*.md")&&d.FileName.EndsWith(code)&&d.OverwritePrompt,"文件名、类型与所选手册语言一致，覆盖前确认");
                        d.FileName=html;return true;
                    };
                    DialogProof.Press(save);
                    var read=File.ReadAllText(html);
                    Check("html."+code,read.Contains("lang=\""+code+"\"")&&read.Split("<section id=").Length==28&&read.Split("<kbd>").Length==P.Keys.Count+1&&!read.Contains("@@")&&
                        Topics(code).All(t=>read.Contains("<h2>"+WebUtility.HtmlEncode(t.Head)+"</h2>")),"点击保存，读回 27 个主题、目录和当前组合键");
                    GuideDestination=d=>{d.FileName=md;d.FilterIndex=2;return true;};
                    DialogProof.Press(save);
                    var text=File.ReadAllText(md);
                    Check("text."+code,Topics(code).All(t=>text.Contains("## "+t.Head)&&text.Replace("  \n","\n").Contains(t.Body)),"Markdown 的标题及正文与内置手册逐章一致");
                }finally{guide.Close();}
            }
            string canceled=Path.Combine(dir,"cancel.html");
            GuideDestination=d=>{d.FileName=canceled;return false;};
            DialogProof.RunItem(ToolItems(),"保存离线教程…");
            Check("cancel",!File.Exists(canceled),"通过工具菜单取消导出，不创建文件");
            string test=Path.Combine(dir,"temporary.html");
            GuideDestination=d=>{d.FileName=test;return true;};
            P.Keys["rect"]="Ctrl+Alt+U";alternate["rect"]="Ctrl+Shift+Alt+U";Failed.Add(P.Keys["pin"]);
            DialogProof.RunItem(DockBar.Menu(),"保存离线教程…");
            string rendered=File.ReadAllText(test);
            Check("override",rendered.Contains("<kbd>Ctrl+Shift+Alt+U</kbd>")&&rendered.Contains("未注册")&&!rendered.Contains("<kbd>Ctrl+Alt+U</kbd>"),"从悬浮栏导出时显示临时键位和未注册状态");
            P.Keys["rect"]="<span>sample</span> & text";alternate.Clear();
            string escaped=GuideHtml("en");
            Check("escape",escaped.Contains("&lt;span&gt;sample&lt;/span&gt; &amp; text")&&!escaped.Contains("<span>sample</span>"),"自定义值按文字转义");
        }finally{P=keep;alternate.Clear();Failed.Clear();GuideDestination=original;}
    }
}
