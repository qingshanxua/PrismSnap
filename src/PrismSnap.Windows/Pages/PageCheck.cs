using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Globalization;
using System.Text;
namespace PrismSnap;
internal static class PageCheck
{
    internal static async Task Run(string path)
    {
        Directory.CreateDirectory(path);
        using var log=new StreamWriter(Path.Combine(path,"pages.tsv")){AutoFlush=true};
        void Check(string key,bool ok,string detail)
        {
            log.WriteLine($"pages.{key}\t{(ok?"PASS":"FAIL")}\t{detail}");if(!ok)throw new InvalidDataException(key+" "+detail);
        }
        var paper=Images.Draw(810,520,dc=>{
            for(int y=0;y<12;y++){
                var text=new FormattedText($"扫描文档样本   第 {y+1:00} 行     Document sample / 0123456789     {100+y*58} px",
                    CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface("Microsoft YaHei UI"),21,Brushes.Black,1);
                dc.DrawText(text,new Point(58,35+y*37));
            }
        },Brushes.White);
        foreach(double deg in new[]{-6.5,-2.25,0,3.4,8.0})
        {
            var tilted=Artboard.Deskew(paper,deg);
            double measured=Artboard.Skew(tilted);var corrected=Artboard.Deskew(tilted);
            double residual=Artboard.Skew(corrected);
            Check("angle"+deg.ToString(CultureInfo.InvariantCulture),Math.Abs(measured-deg)<.35&&Math.Abs(residual)<.4,$"输入 {deg}°，检测 {measured}°，校正后 {residual}°");
            if(deg==3.4){Images.Save(Path.Combine(path,"tilted.png"),tilted);Images.Save(Path.Combine(path,"fixed.png"),corrected);}
        }
        var trimmed=Artboard.TrimWhite(paper,10);Check("autoTrim",trimmed.PixelHeight<paper.PixelHeight&&trimmed.PixelWidth<paper.PixelWidth,"去除四周空白");
        var tiny=Images.Draw(30,32,dc=>{},Brushes.White);Check("tiny",Artboard.Skew(tiny)==0,"空页和微型图不旋转");
        Check("duplex",PageIO.Interleave(new[]{1,3,5},new[]{2,4},false).SequenceEqual(Enumerable.Range(1,5)),"顺序背面，奇数页保留");
        Check("duplex.rev",PageIO.Interleave(new[]{1,3,5},new[]{6,4,2},true).SequenceEqual(Enumerable.Range(1,6)),"倒序背面正确插页");
        var input=new[]{paper,trimmed,tiny};
        foreach(var method in new[]{TiffCompressOption.Lzw,TiffCompressOption.Zip,TiffCompressOption.None,TiffCompressOption.Ccitt3,TiffCompressOption.Ccitt4})
        {
            var file=Path.Combine(path,"scan-"+method+".tif");
            PageIO.MultiTiff(file,input,method);var read=await PageIO.Read(file);
            Check("tiff."+method,read.Count==3&&read.Select(x=>x.PixelWidth).SequenceEqual(input.Select(x=>x.PixelWidth))&&read[2].PixelHeight==32,"三页 TIFF 重开，页序及尺寸保持");
        }
        Images.Save(Path.Combine(path,"batch_005.png"),tiny);
        var exported=PageIO.Numbered(path,"batch","png",5,3,3,true,input,91);
        Check("number",exported.Count==3&&Path.GetFileName(exported[0])=="batch_008.png"&&Path.GetFileName(exported[^1])=="batch_014.png"&&Images.Load(Path.Combine(path,"batch_005.png")).PixelWidth==30,"指定增量、位数和跳过已有文件");
        var sources=input.Select((b,n)=>new PageSource("第 "+(n+1)+" 页",new Artboard(b))).ToArray();
        foreach(int layout in new[]{0,1,7}){
            var options=new ContactOptions(layout,14,2,100,"White","Segoe UI",15,true,false,false,false,"",1,false);
            var composed=ContactSheet.Compose(sources,options);
            int w=layout switch{0=>input.Max(s=>s.PixelWidth),1=>input.Sum(s=>s.PixelWidth)+28,_=>paper.PixelWidth+trimmed.PixelWidth+14};
            int h=layout switch{1=>input.Max(s=>s.PixelHeight),0=>input.Sum(s=>s.PixelHeight)+28,_=>paper.PixelHeight+tiny.PixelHeight+14};
            Check("layout."+layout,composed.PixelWidth==w&&composed.PixelHeight==h,$"合并后的精确像素尺寸 {w} × {h}");
            var featured=ContactSheet.Compose(sources,options with{Heading="文档预览",Number=true,Names=true,Shadow=true},700);
            Check("caption."+layout,Math.Max(featured.PixelWidth,featured.PixelHeight)<=701,"标题、编号、阴影与预览上限");
            Images.Save(Path.Combine(path,$"contact-{layout}.png"),featured);
        }
        var wide=Images.Draw(3127,480,dc=>{dc.DrawRectangle(Brushes.Indigo,null,new Rect(0,0,1500,440));},Brushes.White);
        var widePlan=new SheetPrint.Plan(new[]{wide},false,2,true,10,true,new SheetPrint.Style{Layout=2,CustomMargin=new Thickness(7,21,38,13),Date=true,Header="记录",Gray=true});
        var slices=Enumerable.Range(0,widePlan.Count).Select(widePlan.Slice).ToArray();
        Check("horizontal",slices.Length>=2&&slices.Sum(s=>s.SliceWidth)==3127&&slices.Skip(1).Select((s,n)=>s.Left==slices[n].Left+slices[n].SliceWidth).All(v=>v),"横向分页覆盖每一列且无重叠");
        var plain=new SheetPrint.Plan(input,false,0,false,10,true,new SheetPrint.Style{Header="PrismSnap",Time=true,Date=true,FileName=true,Labels=new[]{"A","B","C"},Bold=true,Gamma=1.24,Layout=4,ImageWidth=522,ImageHeight=320,Align=8});
        Check("fixed",plain.Count==3&&plain[1].PixelWidth==794&&plain[1].PixelHeight==1123,"固定尺寸与日期标题，共三页 A4");
        foreach(int q in new[]{100,83})foreach(bool mono in new[]{false,true})
        {
            string file=Path.Combine(path,$"demo-{q}-{(mono?"gray":"color")}.pdf");
            using(var stream=File.Create(file))Images.WritePdf(stream,plain,q,mono);
            var bytes=File.ReadAllBytes(file);string encoded=Encoding.Latin1.GetString(bytes);
            var rendered=await PageIO.Read(file);
            Check($"pdf.{q}.{mono}",encoded.Contains(mono?"/DeviceGray":"/DeviceRGB")&&encoded.Contains(q==100?"/FlateDecode":"/DCTDecode")&&
                rendered.Count==3&&rendered.All(p=>p.PixelWidth<p.PixelHeight),$"Windows PDF 解码 {rendered.Count} 页，方向、颜色与图像滤镜一致");
        }
    }
}
