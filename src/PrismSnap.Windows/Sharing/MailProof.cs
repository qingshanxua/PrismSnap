using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using static PrismSnap.DialogProof;

namespace PrismSnap;

internal sealed partial class App
{
    async Task MailProof(string root,Action<Window,string,int,int> view)
    {
        var dir=Directory.CreateDirectory(Path.Combine(root,"drafts")).FullName;
        using var log=new StreamWriter(Path.Combine(dir,"drafts.tsv")){AutoFlush=true};
        void Check(string id,bool success,string note){
            log.WriteLine($"draftui.{id}\t{(success?"PASS":"FAIL")}\t{note}");
            if(!success)throw new InvalidDataException(id+" "+note);
        }
        var old=P;var choose=MessageDraft.DraftPath;
        P=new(){Folder=dir};ApplyProfile();
        byte[] Read(string path,string name,string mime)
        {
            var lines=File.ReadAllLines(path);
            int at=Array.FindLastIndex(lines,x=>x=="Content-Transfer-Encoding: base64");
            if(at<1||!lines.Contains("X-Unsent: 1")||!lines.Contains("Content-Type: "+mime)
                ||!lines.Any(x=>x.Contains("filename*=")&&Uri.UnescapeDataString(x).EndsWith("''"+name))
                ||lines.Any(x=>x.StartsWith("To:")))throw new InvalidDataException(name);
            return Convert.FromBase64String(string.Concat(lines.Skip(at+2).TakeWhile(x=>!x.StartsWith("--"))));
        }
        async Task Save(Window win,string path)
        {
            MessageDraft.DraftPath=d=>{d.FileName=path;return true;};
            win.Press("保存 EML 草稿…");
            await Until(()=>!win.IsVisible,"草稿没有完成写入");
        }
        try{
            var image=Images.Draw(400,246,dc=>dc.DrawRoundedRectangle(Brushes.PaleTurquoise,null,new Rect(22,12,356,222),12,12),Brushes.White);
            var before=Bytes(image);
            var sample=Path.Combine(dir,"attachment.eml");
            await ModalAsync(()=>MessageDraft.DialogFor(null,P,image).ShowDialog(),async w=>{
                BitmapSource Preview()=>(BitmapSource)w.Field<Image>("AttachmentPreview").Source;
                w.Field<TextBox>("AttachmentName").Text="附件图";
                w.Field<TextBox>("Subject").Text="附件检查 · 预览";
                w.Field<TextBox>("MailText").Text="两行说明\n保留文件名和页面设置";
                Modal(()=>w.Press("绘图…"),drawing=>{
                    UiTree(drawing).OfType<Artboard>().Single().ProofAnnotation();drawing.Press("取消");
                });
                Check("cancelEdit",Same(image,Preview()),"取消标注后附件保持原图");
                Modal(()=>w.Press("PDF 页面设置…"),paper=>{
                    paper.Field<ComboBox>("Paper").SelectedIndex=1;
                    paper.Field<ComboBox>("OrientationChoice").SelectedIndex=1;
                    paper.Field<TextBox>("Heading").Text="棱镜 · 图例";paper.Press("用作 PDF 附件");
                });
                var plain=Preview();
                Check("paper",plain.PixelWidth==794&&plain.PixelHeight==559,"横向 A5 附件使用已选页面设置");
                Modal(()=>w.Press("绘图…"),drawing=>{
                    var board=UiTree(drawing).OfType<Artboard>().Single();
                    Check("source",Same(image,board.Render()),"在原始截图副本上标注，避免反复缩放");
                    board.ProofAnnotation();drawing.Press("应用标注");
                });
                Check("redraw",Preview().PixelWidth==794&&Preview().PixelHeight==559&&!Same(Preview(),plain),"PDF 设置后再次绘图，保持版面并显示新箭头");
                Modal(()=>w.Press("绘图…"),drawing=>{
                    Check("editable",UiTree(drawing).OfType<Artboard>().Single().HasMarks,"再次绘图时仍能选中独立标注");
                    drawing.Press("取消");
                });
                Modal(()=>w.Press("PDF 页面设置…"),paper=>{
                    Check("retain",paper.Field<ComboBox>("Paper").SelectedIndex==1&&paper.Field<TextBox>("Heading").Text=="棱镜 · 图例","重开版式时保留本次附件的纸张和标题");
                    paper.Press("关闭");
                });
                w.Record("draft-pdf",view);
                MessageDraft.DraftPath=d=>false;w.Press("保存 EML 草稿…");
                Check("cancelSave",w.IsVisible&&!File.Exists(sample),"取消另存，草稿窗口保留");
                await Save(w,sample);
            });
            var pdf=Path.Combine(dir,"payload.pdf");File.WriteAllBytes(pdf,Read(sample,"附件图.pdf","application/pdf"));
            var pages=await PageIO.Read(pdf);
            Check("pdf",pages.Count==1&&pages[0].PixelWidth>pages[0].PixelHeight&&before.SequenceEqual(Bytes(image)),"从 EML 中反解并打开一页横向 PDF，原图未变");
            var alternate=Path.Combine(dir,"still.eml");
            Modal(()=>MessageDraft.DialogFor(null,P,image).ShowDialog(),picture=>{
                var reader=new MailContract{Result=0,Owner=new System.Windows.Interop.WindowInteropHelper(picture).EnsureHandle()};
                try{
                    MailBridge.TestClient=reader.Inspect;
                    picture.Field<TextBox>("AttachmentName").Text="图例";
                    picture.Press("默认邮件程序…");
                    Check("picture",reader.Calls==1&&!picture.IsVisible&&reader.Closed&&reader.Files.Single().Name=="图例.png"&&Images.Bytes(image).SequenceEqual(reader.Files[0].Blob),"仅模拟接收成功，截图按原始 PNG 交接，已关闭草稿");
                }finally{MailBridge.TestClient=null;}
            });
            await ModalAsync(()=>MessageDraft.DialogFor(null,P,image).ShowDialog(),async w=>{
                w.Field<TextBox>("AttachmentName").Text="自动编码";
                await ModalAsync(()=>w.Press("格式与质量…"),async output=>{
                    var result=await ((ExportStudio)output).Inspect("webp");
                    Check("format",result.Type=="webp"&&result.Bytes.Length>128,"从草稿进入编码预览并选中 WebP");
                    output.Press("使用此格式");
                });
                await Save(w,alternate);
            });
            var webp=Path.Combine(dir,"attachment.webp");File.WriteAllBytes(webp,Read(alternate,"自动编码.webp","image/webp"));
            var loaded=Images.Load(webp);
            Check("webp",loaded.PixelWidth==400&&loaded.PixelHeight==246,"独立解开 WebP 草稿并重读原始尺寸");
            var clip=Path.Combine(dir,"chapter.mp4");var movie=Path.Combine(dir,"movie.eml");
            await MovieTools.Run("ffmpeg",new[]{"-loglevel","error","-f","lavfi","-i","testsrc2=size=288x162:duration=0.75:rate=24","-c:v","libx264","-pix_fmt","yuv420p","-n",clip});
            var initial=File.ReadAllBytes(clip);
            await ModalAsync(()=>Studio.Draft!.Invoke(DockBar,clip),async w=>{
                Check("filename",w.Field<TextBox>("AttachmentName").Text=="chapter","录屏草稿从视频名生成附件名");
                MailContract.Test(w,initial,Check);
                MessageDraft.DraftPath=d=>{d.FileName=clip;return true;};w.Press("保存 EML 草稿…");
                Check("protect",w.IsVisible&&initial.SequenceEqual(File.ReadAllBytes(clip))&&UiTree(w).OfType<TextBlock>().Any(t=>t.Text.Contains("保留原文件")),"拦截误选视频原路径，保留原始文件");
                await Save(w,movie);
            });
            Check("movie",Read(movie,"第 1 段.mp4","video/mp4").SequenceEqual(initial)&&File.ReadAllBytes(clip).SequenceEqual(initial),"合成视频从录屏草稿入口写入 EML，解码附件与原始 MP4 逐字节相同");
        }finally{
            MessageDraft.DraftPath=choose;P=old;ApplyProfile();
        }
    }
}
