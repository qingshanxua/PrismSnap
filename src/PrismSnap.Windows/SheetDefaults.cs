using System;
using System.Collections.Generic;
using System.Linq;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media.Imaging;

namespace PrismSnap;

internal static partial class SheetPrint
{
    internal sealed record Profile
    {
        public int Media {get;init;}
        public int Direction {get;init;}
        public int Preset {get;init;}=2;
        public int Unit {get;init;}
        public int Compression {get;init;}
        public bool Numbers {get;init;}=true;
        public Style Format {get;init;}=new(){Layout=0};
        internal int MarginMm=>new[]{0,5,10,15,20,0}[Math.Clamp(Preset,0,5)];
        internal int Quality=>new[]{100,95,90,80,70,50}[Math.Clamp(Compression,0,5)];
        internal bool Landscape(BitmapSource b)=>Direction==1||Direction==2&&b.PixelWidth>b.PixelHeight;
        internal static Profile Native=>new(){Media=3,Preset=0,Numbers=false,Format=new Style{Layout=1}};
        internal Plan Create(IReadOnlyList<BitmapSource> sources,string[]? labels=null)
        {
            var unit=Format with{When=DateTime.Now,Labels=labels??Array.Empty<string>()};
            return new Plan(sources,unit.Layout==0,Media,sources.Count>0&&Landscape(sources[0]),MarginMm,Numbers,unit);
        }
        internal Profile WithoutLabels()=>this with{Format=Format with{Labels=Array.Empty<string>(),When=DateTime.UnixEpoch}};
    }
    internal static Profile PrintPreset {get;set;}=new();
    internal static Profile PdfPreset {get;set;}=Profile.Native;
    internal static Action<bool,Profile>? Remember {get;set;}
    internal static void WritePdf(string path,IReadOnlyList<BitmapSource> pages,Profile opts,string[]? labels=null)
    {
        var plan=opts.Create(pages,labels);Images.Write(path,temp=>{
            using var output=System.IO.File.Create(temp);Images.WritePdf(output,plan,opts.Quality,opts.Format.Gray);
        });
    }
    internal static (int First,int Last) Range(PageRangeSelection selection,int count,int current,int first,int last)
    {
        if(count<1)throw new ArgumentException("未选择页面。");
        if(selection==PageRangeSelection.CurrentPage){int active=Math.Clamp(current,0,count-1);return(active,active);}
        if(selection==PageRangeSelection.UserPages){
            int a=Math.Clamp(first-1,0,count-1);return(a,Math.Clamp(last-1,a,count-1));
        }
        return(0,count-1);
    }
    internal static Action<Plan,int,bool,int,int,bool>? PrintCheck {get;set;}
    internal static bool Dispatch(Plan pages,int paper,bool landscape,int current,int copies,bool direct)
    {
        if(copies is <1 or >999)throw new ArgumentException("份数为 1 至 999。");
        if(App.Testing){
            if(PrintCheck==null)throw new InvalidOperationException("自检模式下已禁用打印机提交。");
            PrintCheck(pages,paper,landscape,current,copies,direct);
            return false;
        }
        var dlg=new PrintDialog{MinPage=1,MaxPage=(uint)pages.Count,UserPageRangeEnabled=true,CurrentPageEnabled=true,PageRange=new PageRange(1,pages.Count)};
        dlg.PrintTicket=Configure(dlg.PrintTicket,paper,landscape,copies);
        if(!direct&&dlg.ShowDialog()!=true)return false;
        if(dlg.PrintQueue==null)throw new InvalidOperationException("未找到默认打印机。请在系统设置中选择。");
        var (first,last)=Range(dlg.PageRangeSelection,pages.Count,current,dlg.PageRange.PageFrom,dlg.PageRange.PageTo);
        var doc=ForQueue(pages,dlg.PrintQueue,dlg.PrintTicket,first,last,()=>new Size(dlg.PrintableAreaWidth,dlg.PrintableAreaHeight));
        dlg.PrintDocument(doc.DocumentPaginator,$"棱镜截图 · {last-first+1} 页");return true;
    }
    internal static PrintTicket Configure(PrintTicket? original,int paper,bool landscape,int copies)
    {
        if(copies is <1 or >999)throw new ArgumentException("份数为 1 至 999。");
        var ticket=original?.Clone()??new PrintTicket();
        ticket.CopyCount=copies;
        if(paper>=0&&paper<Papers.Length)ticket.PageMediaSize=new PageMediaSize(Papers[paper].Media);
        ticket.PageOrientation=landscape?PageOrientation.Landscape:PageOrientation.Portrait;
        return ticket;
    }
    internal static FixedDocument ForQueue(Plan pages,PrintQueue queue,PrintTicket ticket,int first,int last,Func<Size> fallback)
    {
        var caps=queue.GetPrintCapabilities(ticket);
        var size=caps.OrientedPageMediaWidth is >0 && caps.OrientedPageMediaHeight is >0
            ?new Size(caps.OrientedPageMediaWidth.Value,caps.OrientedPageMediaHeight.Value):fallback();
        if(size.Width<=0||size.Height<=0||!double.IsFinite(size.Width+size.Height))throw new InvalidOperationException("打印机未返回可用纸张尺寸。");
        var a=caps.PageImageableArea;
        var area=a is {ExtentWidth:>0,ExtentHeight:>0}?new Rect(a.OriginWidth,a.OriginHeight,a.ExtentWidth,a.ExtentHeight):new Rect(size);
        if(area.Width<=0||area.Height<=0)throw new InvalidOperationException("打印机未返回可用纸张尺寸。");
        area.Intersect(new Rect(size));
        if(area.IsEmpty||area.Width<=0||area.Height<=0)throw new InvalidOperationException("打印机未返回可用纸张尺寸。");
        return pages.Document(size,area,first,last);
    }
}
