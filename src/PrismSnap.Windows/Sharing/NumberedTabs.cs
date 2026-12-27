using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Win32;
using static PrismSnap.Kit;
namespace PrismSnap;

internal sealed partial class Desk
{
    static readonly string[] SeriesTypes={"png","jpg","webp","bmp","gif","tif","tga","pcx","pdf","prism","jp2","avif","jxl","psd","ico","fsc","fscx"};
    sealed record SeriesItem(Document Doc,int Page,string File);
    static List<SeriesItem> Series(Document[] docs,string directory,string stem,int first,int digits,string ext,bool split)
    {
        if(!SeriesTypes.Contains(ext)||digits is <1 or >9||first is <0 or >999999999)throw new ArgumentException("请检查格式、起点或位数。");
        if(string.IsNullOrWhiteSpace(stem)||stem.IndexOfAny(Path.GetInvalidFileNameChars())>=0||stem.Length>128||stem.EndsWith('.')||stem!=stem.Trim())
            throw new ArgumentException("请填写不含路径符号的名称，前后不要留空。");
        if(string.IsNullOrWhiteSpace(directory)||!Path.IsPathFullyQualified(directory))throw new ArgumentException("请选择完整的输出目录。");
        var result=new List<SeriesItem>();int n=first;
        foreach(var tab in docs){
            int pages=split?tab.Frames?.Count??1:1;
            for(int j=0;j<pages;j++){
                string full;
                do{
                    if(n-first>result.Count+50000)throw new IOException("同名文件过多，请更改起始值。");
                    full=Path.Combine(directory,stem+"_"+(n++).ToString("D"+digits,System.Globalization.CultureInfo.InvariantCulture)+"."+ext);
                }while(File.Exists(full)||Directory.Exists(full));
                result.Add(new SeriesItem(tab,split?j:tab.Frames?.Index??0,full));
            }
        }
        return result;
    }
    void SeriesWrite(IReadOnlyList<SeriesItem> items,bool attach=false)
    {
        foreach(var job in items){
            var d=job.Doc;var frames=d.Frames;
            Directory.CreateDirectory(Path.GetDirectoryName(job.File)!);
            string ext=Path.GetExtension(job.File);
            string stage=Path.Combine(Path.GetDirectoryName(job.File)!,".prism-"+Guid.NewGuid().ToString("N")+ext);
            try{
                if(ext is ".prism" or ".fsc" or ".fscx"){
                    var board=frames==null?d.Editor:frames.Edited[job.Page]??new Artboard(frames.Pictures[job.Page]);
                    if(ext==".prism")board.WriteProjectCopy(stage);else board.Exchange().Save(stage);
                }else ImageCodec.Save(stage,frames?.At(job.Page)??d.Editor.Render(),P);
                File.Move(stage,job.File,false);
                if(attach&&frames==null&&ext!=".pdf"){
                    d.Path=job.File;d.Title=Path.GetFileName(job.File);d.Editor.Dirty=false;
                    app.Remember(job.File);
                }
            }finally{if(File.Exists(stage))File.Delete(stage);}
        }
    }
    internal void NumberedTabs()
    {
        var docs=Group.ToArray();if(docs.Length==0)return;
        var dest=new TextBox{Width=365,Text=App.Testing?@"C:\Pictures\PrismSnap":Folder};
        var stem=new TextBox{Width=168,Text="截图"};
        var first=new TextBox{Width=70,Text="1"};var digits=new TextBox{Width=58,Text="3"};
        var type=new ComboBox{Width=106,ItemsSource=SeriesTypes.Select(x=>x.ToUpperInvariant()),SelectedIndex=0};
        var pages=new CheckBox{Content="多页图片按页连续编号",IsChecked=true};
        var reuse=new CheckBox{Content="让单页标签使用新文件名",IsChecked=false};
        var firstLine=T("",14,Ink,true);var lastLine=T("",13,Muted);var status=T("",13,Teal);
        firstLine.TextTrimming=lastLine.TextTrimming=TextTrimming.CharacterEllipsis;
        status.TextWrapping=TextWrapping.Wrap;
        var root=Col(T("连续编号保存",20,Ink,true),T($"{docs.Length} 个标签，按当前工作区顺序输出，自动跳过已存在的文件。",13,Muted).Space(0,5,0,12)).Space(22,18,22,20);
        var window=Dialog(this,"全部保存 · 同一名称",526,root);
        var browse=Btn("选择…",()=>{
            var dir=new OpenFolderDialog{Title="选择输出目录",InitialDirectory=Directory.Exists(dest.Text)?dest.Text:Folder};
            if(dir.ShowDialog(window)==true)dest.Text=dir.FolderName;
        });
        List<SeriesItem> Build()=>int.TryParse(first.Text,out int n)&&int.TryParse(digits.Text,out int d)&&type.SelectedIndex>=0?
            Series(docs,dest.Text,stem.Text,n,d,SeriesTypes[type.SelectedIndex],pages.IsChecked==true):throw new ArgumentException("请输入有效的起点和位数。");
        var write=Btn("全部保存",()=>{
            try{
                var plan=Build();
                SeriesWrite(plan,reuse.IsChecked==true);
                Folder=dest.Text;Redraw();window.Close();
                app.Notify($"已保存 {plan.Count} 个文件至 {dest.Text}");
            }catch(Exception e){Redraw();Warn(e.GetBaseException().Message+"\n请检查目录，已经写入的文件会保留。");}
        },"primary");
        void Preview()
        {
            try{
                var list=Build();
                firstLine.Text=Path.GetFileName(list.First().File);lastLine.Text=list.Count>1?"至  "+Path.GetFileName(list.Last().File):"";
                status.Text=$"将写入 {list.Count} 个文件";status.Foreground=B(Teal);write.IsEnabled=true;
                reuse.IsEnabled=type.SelectedIndex>=0&&SeriesTypes[type.SelectedIndex]!="pdf";
            }catch(Exception e){status.Foreground=B("#AA3E2B");status.Text=e.Message;firstLine.Text=lastLine.Text="";write.IsEnabled=false;}
        }
        foreach(var text in new[]{dest,first,digits,stem})text.TextChanged+=(_,_)=>Preview();
        type.SelectionChanged+=(_,_)=>Preview();pages.Click+=(_,_)=>Preview();
        var row=Row(Btn("取消",window.Close),write.Space(8));row.HorizontalAlignment=HorizontalAlignment.Right;
        root.Children.Add(Col(T("保存目录",12,Muted),Row(dest,browse.Space(8)).Space(0,5,0,12),
            Row(Col(T("统一名称",12,Muted),stem.Space(0,4)),Col(T("起点",12,Muted),first.Space(0,4)).Space(12),Col(T("位数",12,Muted),digits.Space(0,4)).Space(12),Col(T("格式",12,Muted),type.Space(0,4)).Space(12)),
            Row(pages,reuse.Space(16)).Space(0,18,0,16),Box(Col(firstLine,lastLine.Space(0,4),status.Space(0,6)),"#F1F7F8",8,12,false),row.Space(0,15)));
        Preview();window.ShowDialog();
    }
}
