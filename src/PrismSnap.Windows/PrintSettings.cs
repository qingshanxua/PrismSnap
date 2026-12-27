using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Documents;
using System.Diagnostics;
using System.Threading.Tasks;
using static PrismSnap.Kit;

namespace PrismSnap;
internal sealed partial class Preferences
{
    public SheetPrint.Profile PrintStyle{get;set;}=new();
    public SheetPrint.Profile PdfStyle{get;set;}=SheetPrint.Profile.Native;
    public bool QuietPrint{get;set;}
    public bool PagePdf{get;set;}
}
internal sealed partial class App
{
    internal void PrintDelivery(Window? parent,BitmapSource image)
    {
        var pages=new[]{image};
        if(!P.QuietPrint){SheetPrint.Show(parent,pages);return;}
        if(SheetPrint.Dispatch(P.PrintStyle.Create(pages),P.PrintStyle.Media,P.PrintStyle.Landscape(image),0,1,true))Notify("已提交到默认打印机。");
    }
    internal void PrintOptions(Window owner,bool pdf)
    {
        var sample=new[]{DecorSample(),Images.Draw(480,1190,d=>{
            var picture=DecorSample();
            for(int i=0;i<4;i++)d.DrawImage(picture,new Rect(20,i*291+26,440,259));
        },Brushes.White)};
        SheetPrint.Show(owner,sample,new[]{"说明图","多页样例"},pdf:pdf,defaultsOnly:true);
    }
    internal async Task SheetProof(string root)
    {
        var folder=Path.Combine(root,"paper");Directory.CreateDirectory(folder);
        using var f=new StreamWriter(Path.Combine(folder,"paper.tsv")){AutoFlush=true};
        void Check(string id,bool good,string description=""){f.WriteLine($"{id}\t{(good?"PASS":"FAIL")}\t{description}");if(!good)throw new InvalidDataException(id+" "+description);}
        var front=Images.Draw(316,149,_=>{},Brushes.Blue);
        var back=Images.Draw(184,412,_=>{},Brushes.Crimson);
        var photo=new[]{front,back};
        var native=SheetPrint.Profile.Native;var book=native.Create(photo);
        Check("source.count",book.Count==2);
        Check("source.pixel",book[0]==front&&book[1]==back&&book.SizeOf(0)==new Size(316,149)&&book.SizeOf(1)==new Size(184,412));
        var doc=book.Document(new Size(700,1100),new Rect(30,20,635,980),0,1);
        Check("source.document",doc.Pages.Count==2);
        var p=new SheetPrint.Profile{Direction=2,Compression=1,Unit=1,Preset=5,Numbers=true,Format=new(){Layout=1,Date=true,Time=true,Bold=true,Header="样例",FileName=true,Gray=true,CustomMargin=new Thickness(11,22,33,44)}};
        var restored=JsonSerializer.Deserialize<SheetPrint.Profile>(JsonSerializer.Serialize(p))!;
        Check("preset.roundtrip",restored.Format.CustomMargin==new Thickness(11,22,33,44)&&restored.Format.Gray&&restored.Unit==1&&restored.Quality==95&&restored.Format.Header=="样例");
        Check("orientation.auto",restored.Create(photo).Width==1123&&restored.Create(photo.Reverse().ToArray()).Width==794);
        var extra=restored with{Media=3};var opt=extra.Create(photo);
        Check("source.padding",opt.SizeOf(0)==new Size(360,269)&&opt.SizeOf(1)==new Size(228,532),opt.SizeOf(0).ToString());
        var stack=new[]{(native,"native"),(p,"paper"),(extra,"caption")};
        foreach(var (style,name) in stack){
            string path=Path.Combine(folder,name+".pdf");
            SheetPrint.WritePdf(path,photo,style,new[]{"A","B"});
            var store=await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            var pdf=await global::Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(store);
            Check("pdf."+name+".count",pdf.PageCount==2);
            var plan=style.Create(photo);
            for(uint k=0;k<2;k++){
                using var pg=pdf.GetPage(k);
                var target=plan.SizeOf((int)k);var got=pg.Size;
                Check("pdf."+name+".size"+k,Math.Abs(target.Width-got.Width)<1&&Math.Abs(target.Height-got.Height)<1,$"{got.Width} × {got.Height}");
            }
        }
        var prefs=new Preferences{PagePdf=true,PdfStyle=p};
        var outFile=Path.Combine(folder,"autosave.pdf");ImageCodec.Save(outFile,front,prefs);
        var pages=await PageIO.Read(outFile);
        Check("pdf.autosave",pages.Count==1&&pages[0].PixelWidth>pages[0].PixelHeight,pages[0].PixelWidth+"×"+pages[0].PixelHeight);
        Check("range.all",SheetPrint.Range(PageRangeSelection.AllPages,7,3,2,5)==(0,6));
        Check("range.user",SheetPrint.Range(PageRangeSelection.UserPages,7,3,2,5)==(1,4));
        Check("range.current",SheetPrint.Range(PageRangeSelection.CurrentPage,7,3,2,5)==(3,3));
        Check("range.limit",SheetPrint.Range(PageRangeSelection.UserPages,7,3,0,120)==(0,6));
        bool noPrint=false;
        try{SheetPrint.Dispatch(book,0,false,0,1,true);}catch(InvalidOperationException ex)when(ex.Message.Contains("自检")){noPrint=true;}
        Check("device.guard",noPrint);
        bool badCopies=false;try{SheetPrint.Dispatch(book,0,false,0,0,false);}catch(ArgumentException){badCopies=true;}
        Check("copies.minimum",badCopies);
    }
}
