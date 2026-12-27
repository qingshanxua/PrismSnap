using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PrismSnap;
internal sealed partial class PageStudio
{
    internal static async Task Proof(App app,string root,Action<Window,string,int,int> view)
    {
        string path=Path.Combine(root,"scan");Directory.CreateDirectory(path);
        using var log=new StreamWriter(Path.Combine(path,"scan.tsv")){AutoFlush=true};
        void Test(string id,bool value,string note)
        {
            log.WriteLine($"scan.{id}\t{(value?"PASS":"FAIL")}\t{note}");if(!value)throw new InvalidDataException(id+" "+note);
        }
        var old=app.P;app.P=new();
        var desk=new Desk(app);
        var w=new PageStudio(desk,app,Array.Empty<PageSource>(),6);
        try{
            var first=Images.Load(Path.Combine(root,"pages","fixed.png"));
            var second=Images.Draw(400,245,dc=>{
                dc.DrawRoundedRectangle(Brushes.SteelBlue,null,new Rect(12,12,376,220),11,11);
                for(int i=0;i<5;i++)dc.DrawRectangle(Brushes.White,null,new Rect(42,50+i*31,310-i*21,11));
            },Brushes.White);
            var samples=new Queue<BitmapSource>(new[]{first,second,second,first});
            w.duplex.IsChecked=true;int prompts=0;
            w.ScanPair(()=>null,()=>throw new InvalidOperationException("cancel"));
            Test("empty",w.pages.Count==0&&!w.execute.IsEnabled,"取消扫描前不创建空白页");
            w.ScanPair(()=>samples.Dequeue(),()=>{prompts++;return true;});
            Test("sides",prompts==1&&w.pages.Count==2&&w.pages[0].Render().PixelWidth==first.PixelWidth&&w.Active!.Render().PixelWidth==400,"翻面确认后获取第二面，按顺序加入");
            w.ScanPair(()=>samples.Dequeue(),()=>false);
            Test("cancel",w.pages.Count==3&&samples.Count==1&&w.Active!.Title=="扫描 003","中止翻面时保留正面，未消耗下一张");
            w.angle.IsChecked=true;w.contrast.IsChecked=true;w.gamma.IsChecked=true;w.gammaLevel.Text="6";
            try{w.ScanPair(()=>samples.Dequeue(),()=>false);throw new InvalidOperationException("invalid gamma accepted");}
            catch(ArgumentException){Test("before",samples.Count==1&&w.pages.Count==3,"超出范围的校正参数在取纸之前报错");}
            w.gammaLevel.Text="1.3";w.duplex.IsChecked=false;
            w.ScanPair(()=>samples.Dequeue(),()=>throw new InvalidOperationException());
            Test("single",w.pages.Count==4&&samples.Count==0&&w.Active!.Board.Dirty,"单面模式自动应用校正，无翻面请求");
            w.Move(-1);Test("sort",w.pages[2].Title=="扫描 004"&&w.list.SelectedIndex==2,"上移保留当前选择");
            w.Move(1);w.currentOnly.IsChecked=true;w.InvertSelection();
            Test("inverse",w.Target().Count==3&&w.Target().All(p=>p.Title!="扫描 004"),"反选后只处理选中页面");
            w.Remove(true);Test("retain",w.pages.Count==3&&w.pages[^1].Title=="扫描 003","仅保留选中的三页");
            w.Refresh(2);w.Remove(false);Test("remove",w.pages.Count==2&&w.Active!.Title=="扫描 002","删除当前项后自动定位");
            w.Edit("rotate");Test("rotate",w.Active!.Render().PixelWidth==245,"顺时针旋转");
            w.Edit("undo");Test("undo",w.Active!.Render().PixelWidth==400,"撤销扫描编辑");
            w.Edit("redo");Test("redo",w.Active!.Render().PixelWidth==245,"重做扫描编辑");
            w.Edit("rotateleft");w.Edit("select");w.Extract();
            Test("extract",w.pages.Count==3&&w.Active!.Title.EndsWith("选区")&&w.Active.Render().PixelWidth==400&&w.Active.Board!=w.pages[1].Board,"复制选区为独立页面，保留原稿");
            w.Edit("copy");w.Paste();Test("paste",w.pages.Count==4&&w.Active!.Title=="剪贴板"&&w.Active.Render().PixelHeight==245,"从隔离剪贴板接收扫描副本");
            w.Remove(false);w.list.SelectAll();Test("select",w.Target().Count==3,"全选可见页面");
            w.currentOnly.IsChecked=false;w.output.SelectedIndex=4;w.Refresh(0);
            w.prefix.Text="扫描";w.serial.Text="7";w.step.Text="3";w.digits.Text="4";w.remember.IsChecked=true;
            w.format.SelectedIndex=0;
            var reserved=Path.Combine(path,"扫描_0007.png");File.WriteAllText(reserved,"reserved");
            var files=w.NumberExport(path,w.Target());Test("number",files.Select(f=>Path.GetFileName(f)).SequenceEqual(new[]{"扫描_0010.png","扫描_0013.png","扫描_0016.png"})&&File.ReadAllText(reserved)=="reserved","跳号和增量同时生效，原目标内容保持");
            Test("next",app.P.PageCounter==19&&app.P.KeepCounter&&w.serial.Text=="19","跳过已占编号后，下次从 19 开始");
            w.serial.Text="7";w.skip.IsChecked=false;
            try{w.NumberExport(path,w.Target());throw new InvalidOperationException("collision accepted");}
            catch(IOException){Test("stop",File.ReadAllText(reserved)=="reserved"&&!Directory.GetFiles(path,".prism*").Any(),"冲突立即停止，保留原文件并清理中间文件");}
            w.ResetCount();Test("reset",w.digits.Text=="3"&&w.step.Text=="1"&&w.serial.Text=="1"&&w.skip.IsChecked==true&&w.remember.IsChecked==false,"重置编号参数");
            w.prefix.Text=" ";
            try{w.NumberExport(path,w.Target());throw new InvalidOperationException("blank accepted");}
            catch(ArgumentException){Test("blank",true,"拒绝空白文件名");}
            w.prefix.Text="卷宗-###";w.format.SelectedIndex=2;w.lossless.IsChecked=false;w.EncodingFields();
            Test("webp",w.sharpYuv.IsEnabled&&w.quality.IsEnabled&&w.ScanEncoding().SharpYuv&&!w.ScanEncoding().Lossless,"有损 WebP 开启增强 YUV 与质量设置");
            w.lossless.IsChecked=true;w.EncodingFields();w.RememberScanSettings();
            var encoded=w.NumberExport(path,w.Target());
            Test("lossless",!w.quality.IsEnabled&&!w.sharpYuv.IsEnabled&&encoded.Count==3&&encoded[^1].EndsWith("卷宗-003.webp")&&Images.Load(encoded[1]).PixelWidth==400,"无损 WebP 关闭无关选项，文件名使用模板");
            Test("remember",app.P.ScanFormat=="webp"&&app.P.ScanStraighten&&app.P.ScanGammaEnabled&&app.P.ScanGamma==1.3&&app.P.PageCounter==1,"扫描设置保留，未启用记忆则计数回到 1");
            view(w,"scanner-pages",1160,719);
            w.output.SelectedIndex=5;w.compression.SelectedIndex=5;
            var tiff=Path.Combine(path,"compressed.tif");
            PageIO.JpegTiff(tiff,w.Target().Select(x=>x.Render()).ToArray(),92);
            var read=await PageIO.Read(tiff);
            Test("tiffJpeg",read.Count==3&&read.Select(p=>p.PixelWidth).SequenceEqual(w.Target().Select(p=>p.Render().PixelWidth))&&w.tiffQuality.IsEnabled,"三页 JPEG 压缩 TIFF 逐帧重开");
            w.output.SelectedIndex=2;
            Test("native",w.DocumentPage(w.pages[0],0).PixelHeight==first.PixelHeight,"未启用标题时保留页面高度");
            w.number.IsChecked=true;w.title.IsChecked=true;w.shadow.IsChecked=true;w.heading.Text="附件索引";
            var a=w.DocumentPage(w.pages[1],1);var b=w.DocumentPage(w.pages[1],2);
            Test("header",a.PixelHeight>245&&a.PixelWidth==420&&!Images.Bytes(a).SequenceEqual(Images.Bytes(b)),"逐页添加标题、序号、文件名和投影，序号递增");
            Images.Save(Path.Combine(path,"document-caption.png"),a);
            w.output.SelectedIndex=7;w.Preview();
            Test("preview",w.preview&&w.editor.Content!=w.Active!.Board&&w.quickSave.Visibility==Visibility.Visible,"网格预览与直接另存入口");
            view(w,"contact-studio",1160,719);
            w.output.SelectedIndex=8;w.format.SelectedIndex=0;w.ResetCount();w.prefix.Text="图纸";w.mailSubject.Text="扫描文档 · 三个附件";w.note.Text="本地多页检查";
            var draft=Path.Combine(path,"pages.eml");w.WriteDraft(draft,w.Target());
            var lines=File.ReadAllLines(draft);
            Test("mail",lines[0]=="X-Unsent: 1"&&lines.Count(x=>x.StartsWith("Content-Disposition: attachment"))==3&&lines.Count(x=>x=="Content-Type: image/png")==3&&lines.Count(x=>x.StartsWith(" filename*="))==3,"三份带中文名称的附件，EML 保留未发送状态");
            Test("mailOrder",lines.Where(x=>x.StartsWith(" filename*=")).Select(Uri.UnescapeDataString).Select((x,i)=>x.EndsWith($"图纸_{i+1:000}.png")).All(x=>x),"附件名称和页序对应");
            view(w,"scanner-mail",1160,719);
            var receiver=new MailContract{Owner=new System.Windows.Interop.WindowInteropHelper(w).EnsureHandle()};
            try{
                MailBridge.TestClient=receiver.Inspect;w.defaultMail.IsChecked=true;
                w.MailPages(w.Target());
                Test("mailMulti",receiver.Calls==1&&receiver.Closed&&receiver.Subject==w.mailSubject.Text&&receiver.Body==w.note.Text&&receiver.Files.Count==3,
                    "多页扫描模拟交接，三份附件、Unicode 标题、正文、关闭及清理");
                var headers=lines.Select((line,i)=>(line,i)).Where(v=>v.line=="Content-Transfer-Encoding: base64").Select(v=>v.i+2).Skip(1).ToArray();
                var originals=w.Target();
                for(int i=0;i<3;i++){
                    var packet=receiver.Files[i];
                    File.WriteAllBytes(Path.Combine(path,$"client-{i+1}.png"),packet.Blob);
                    byte[] eml=Convert.FromBase64String(string.Concat(lines.Skip(headers[i]).TakeWhile(s=>!s.StartsWith("--"))));
                    Test($"mailPath{i+1}",packet.Name==$"图纸_{i+1:000}.png",$"附件 {i+1} 的名称及页序");
                    Test($"mailBytes{i+1}",packet.Blob.SequenceEqual(eml),$"模拟客户端收到的 {packet.Blob.Length} 字节与 EML 内同页的 {eml.Length} 字节一致");
                    var pic=ImageCodec.Decode(packet.Blob,"png");
                    Test($"mailPixels{i+1}",DialogProof.Same(pic,w.Render(originals[i])),$"还原附件 {i+1} 的 {pic.PixelWidth} × {pic.PixelHeight} 个像素，逐一匹配选定页");
                }
            }finally{MailBridge.TestClient=null;w.defaultMail.IsChecked=false;}
        }finally{w.Close();desk.Close();app.P=old;}
    }
}