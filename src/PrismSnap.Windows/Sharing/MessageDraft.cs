using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using Microsoft.Win32;
using static PrismSnap.Kit;

namespace PrismSnap;
internal static class MessageDraft
{
    internal static string TypeOf(string extension)=>ImageCodec.Extension(extension) switch{
        "jpg"=>"image/jpeg","tif"=>"image/tiff","png"=>"image/png","webp"=>"image/webp","bmp"=>"image/bmp","gif"=>"image/gif","avif"=>"image/avif",
        "mp4"=>"video/mp4","wmv"=>"video/x-ms-wmv","mp3"=>"audio/mpeg","m4a"=>"audio/mp4","pdf"=>"application/pdf","ico"=>"image/vnd.microsoft.icon",
        _=>"application/octet-stream"
    };
    internal static bool SafeFileName(string name)
    {
        if(string.IsNullOrWhiteSpace(name)||name.Length>200||name.Trim(' ','.')!=name||
           name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||Path.GetFileName(name)!=name)return false;
        var device=name.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        return device is not ("CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$")&&
            !(device.Length==4&&(device.StartsWith("COM")||device.StartsWith("LPT"))&&"123456789¹²³".Contains(device[3]));
    }
    internal static string ValidName(string name,string suffix)
    {
        var ext="."+ImageCodec.Extension(suffix);name=name.Trim(' ','.');
        if(name.Length==0||name.Length>156||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
            Path.GetFileName(name)!=name||name.Contains('\r')||name.Contains('\n'))throw new ArgumentException("附件名为空、太长或含有路径字符。");
        if(name.EndsWith(ext,StringComparison.OrdinalIgnoreCase))name=name[..^ext.Length];
        if(!SafeFileName(name+ext))throw new ArgumentException("请选择有效的文件名。");
        return name+ext;
    }

    static string B64(string text)=>Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
    static string Header(string text)
    {
        var bytes=new StringBuilder();var part=new StringBuilder();
        foreach(var r in text.EnumerateRunes()){
            if(Encoding.UTF8.GetByteCount(part.ToString())+r.Utf8SequenceLength>42){
                bytes.Append("=?utf-8?B?"+B64(part.ToString())+"?=\r\n ");part.Clear();
            }
            part.Append(r.ToString());
        }
        return bytes.Append("=?utf-8?B?"+B64(part.ToString())+"?=").ToString();
    }
    internal static void Write(Stream output,string subject,string note,string filename,Stream payload)
    {
        WriteMany(output,subject,note,new[]{new Part(filename,()=>payload,false)});
    }
    internal sealed record Part(string FileName,Func<Stream> Open,bool Own=true);
    internal static void WriteMany(Stream output,string subject,string note,System.Collections.Generic.IReadOnlyList<Part> parts)
    {
        if(parts.Count==0)throw new ArgumentException("请至少选择一份附件。");
        foreach(var p in parts)
            if(!SafeFileName(p.FileName))throw new ArgumentException("请检查附件名称。");
        var boundary="prism-"+Guid.NewGuid().ToString("N");
        using var writer=new StreamWriter(output,Encoding.ASCII,16384,true){NewLine="\r\n"};
        writer.WriteLine("X-Unsent: 1");writer.WriteLine("Subject: "+Header(subject));writer.WriteLine("MIME-Version: 1.0");
        writer.WriteLine("Content-Type: multipart/mixed; boundary=\""+boundary+"\"");writer.WriteLine();
        writer.WriteLine("--"+boundary);writer.WriteLine("Content-Type: text/plain; charset=UTF-8");
        writer.WriteLine("Content-Transfer-Encoding: base64");writer.WriteLine();
        writer.WriteLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(note),Base64FormattingOptions.InsertLineBreaks));
        var buffer=new byte[57*1024];
        foreach(var part in parts){
        var filename=part.FileName;
        var payload=part.Open();
        using var owned=part.Own?payload:null;
        writer.WriteLine("--"+boundary);writer.WriteLine("Content-Type: "+TypeOf(Path.GetExtension(filename)));
        writer.WriteLine("Content-Disposition: attachment;");writer.WriteLine(" filename*=UTF-8''"+Uri.EscapeDataString(filename));
        writer.WriteLine("Content-Transfer-Encoding: base64");writer.WriteLine();
        while(true){
            int count=payload.ReadAtLeast(buffer,buffer.Length,false);
            if(count==0)break;
            writer.WriteLine(Convert.ToBase64String(buffer,0,count,Base64FormattingOptions.InsertLineBreaks));
        }
        }
        writer.WriteLine("--"+boundary+"--");writer.Flush();
    }
    internal static Func<SaveFileDialog,bool>? DraftPath {get;set;}
    internal static Window DialogFor(Window? owner,Preferences p,BitmapSource? image,string? file=null)
    {
        bool media=file!=null;
        var suffix=media?Path.GetExtension(file!).TrimStart('.').ToLowerInvariant():"png";
        var caption=media?"录制文件":"截图";
        var name=new TextBox{Text=media?Path.GetFileNameWithoutExtension(file!):caption+"_"+DateTime.Now.ToString("yyyyMMdd_HHmmss"),Width=322};
        var suffixLabel=T("."+suffix,14,Teal,true);
        var subject=new TextBox{Text=caption,Width=383,MaxLength=256};
        var body=new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Width=383,Height=75,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var summary=T("",13,Muted);var state=T("仅创建草稿，收件人和发送由你在邮件客户端确认。",12,Muted);state.TextWrapping=TextWrapping.Wrap;
        var panel=Col(T("邮件草稿",20,Ink,true),state.Space(0,6,0,12)).Space(22,18,22,19);
        var preview=new Image{Source=image,Stretch=Stretch.Uniform,Height=153};
        name.Name="AttachmentName";subject.Name="Subject";body.Name="MailText";preview.Name="AttachmentPreview";
        byte[]? bytes=null;
        Artboard? editSource=null;
        CodecOptions? encoding=null;
        SheetPrint.Profile? pdfLayout=null;
        var dialog=Dialog(owner,"创建邮件草稿",548,panel);
        void Replace(byte[] data,string type,BitmapSource? picture=null)
        {
            bytes=data;suffix=type;suffixLabel.Text="."+type;summary.Text=type.ToUpperInvariant()+"    "+ExportStudio.Amount(data.Length);
            if(picture!=null)preview.Source=picture;
        }
        void Edit()
        {
            if(image==null)return;
            var board=editSource?.Duplicate()??new Artboard(image);board.Configure(p,true);
            var content=new DockPanel();var win=new Window{Title="标注附件副本",Owner=dialog,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Content=content,Width=Math.Min(1080,SystemParameters.WorkArea.Width),Height=Math.Min(730,SystemParameters.WorkArea.Height),Background=Brushes.White};
            if(App.Testing){win.ShowActivated=false;win.Opacity=0;win.ShowInTaskbar=false;}
            var actions=Row(Btn("取消",win.Close),Btn("应用标注",()=>win.DialogResult=true,"primary").Space(10));
            actions.HorizontalAlignment=HorizontalAlignment.Right;actions.Margin=new Thickness(12);DockPanel.SetDock(actions,Dock.Bottom);content.Children.Add(actions);content.Children.Add(board);
            if(win.ShowDialog()!=true)return;
            try{
                var next=board.Render();
                if(suffix=="pdf"&&pdfLayout!=null){
                    ApplyPdf(pdfLayout.Create(new[]{next}),pdfLayout.Quality,pdfLayout.Format.Gray);
                }else{
                    var payload=ImageCodec.Encode(next,suffix,encoding??p.SettingsFor(suffix));
                    Replace(payload,suffix,next);
                }
                image=next;editSource=board;
            }catch(Exception ex){state.Text=ex.GetBaseException().Message;state.Foreground=Brushes.Firebrick;}
        }
        void Options()
        {
            if(image==null)return;
            var studio=new ExportStudio(dialog,p,image,suffix,name.Text,true);
            if(studio.ShowDialog()==true&&studio.Result is {} result){
                encoding=result.Options;pdfLayout=null;
                Replace(result.Bytes,result.Type,result.Preview);
            }
        }
        void ApplyPdf(SheetPrint.Plan pages,int q,bool gray)
        {
            using var stream=new MemoryStream();
            Images.WritePdf(stream,pages,q,gray);
            Replace(stream.ToArray(),"pdf",pages[0]);
        }
        void Pdf()
        {
            if(image==null)return;
            SheetPrint.Show(dialog,new[]{image},null,ApplyPdf,initial:pdfLayout,rememberJob:job=>{pdfLayout=job;encoding=null;});
        }
        if(media){summary.Text=suffix.ToUpperInvariant()+"    "+ExportStudio.Amount(new FileInfo(file!).Length);panel.Children.Add(T(Path.GetFileName(file!),14,Ink,true));}
        else{
            Replace(Images.Bytes(image!),"png",image);
            panel.Children.Add(Box(preview,"#E9EEF2",9,9));
            panel.Children.Add(Row(Btn("格式与质量…",Options),Btn("绘图…",Edit),Btn("PDF 页面设置…",Pdf)).Space(0,6));
        }
        panel.Children.Add(summary.Space(0,10,0,6));
        panel.Children.Add(Row(T("附件名").Space(0,0,16),name,suffixLabel.Space(8)));
        panel.Children.Add(Row(T("主题").Space(0,0,29),subject).Space(0,8));
        panel.Children.Add(Row(T("正文").Space(0,0,29),body).Space(0,8));
        var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,MaxWidth=498};
        async void Save(string target)
        {
            try{
                string filename=ValidName(name.Text,suffix);
                var topic=subject.Text;var text=body.Text;
                if(target=="default"){
                    var attachment=new Part(filename,()=>file==null?new MemoryStream(bytes!,false):File.OpenRead(file));
                    if(!MailBridge.Show(dialog,topic,text,new[]{attachment}))return;
                }else if(target=="outlook"){
                    Send.OutlookDraft(topic,text,filename,file,bytes);
                }else{
                    var picker=new SaveFileDialog{Filter="邮件草稿|*.eml",FileName=Path.GetFileNameWithoutExtension(filename)+".eml",DefaultExt=".eml"};
                    if(!(DraftPath?.Invoke(picker)??picker.ShowDialog(dialog)==true))return;
                    if(string.Equals(picker.FileName,file,StringComparison.OrdinalIgnoreCase))throw new IOException("请保留原文件。");
                    panel.IsEnabled=false;state.Text="正在写入附件…";
                    await Task.Run(()=>Images.Write(picker.FileName,tmp=>{
                        using var outStream=File.Create(tmp);
                        using Stream data=file==null?new MemoryStream(bytes!):File.OpenRead(file);
                        Write(outStream,topic,text,filename,data);
                    }));
                }
                if(dialog.IsVisible)dialog.DialogResult=true;
            }catch(Exception ex){state.Text=ex.GetBaseException().Message;state.Foreground=Brushes.Firebrick;}
            finally{panel.IsEnabled=true;}
        }
        buttons.Children.Add(Btn("取消",dialog.Close));
        buttons.Children.Add(Btn("默认邮件程序…",()=>Save("default")).Space(6,0,0,4));
        if(Type.GetTypeFromProgID("Outlook.Application")!=null)buttons.Children.Add(Btn("在 Outlook 中打开",()=>Save("outlook")).Space(6,0,0,4));
        buttons.Children.Add(Btn("保存 EML 草稿…",()=>Save("eml"),"primary").Space(8,0,0,4));
        panel.Children.Add(buttons.Space(0,14));return dialog;
    }
}