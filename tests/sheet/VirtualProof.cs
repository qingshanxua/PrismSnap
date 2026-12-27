using System;
using System.IO;
using System.Linq;
using System.Printing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Xps.Packaging;

namespace PrismSnap;

// Optional Windows virtual-driver proof. No default queue, real printer, destination
// argument, PrintDialog or shell command is used by this test.
internal static class VirtualProof
{
    const string Device = "Microsoft Print to PDF";
    static readonly StringComparison CI=StringComparison.OrdinalIgnoreCase;
    // Interface ids and field widths in the Windows SDK xpsprint.h
    // https://github.com/microsoft/win32metadata/blob/main/generation/WinSDK/RecompiledIdlHeaders/um/xpsprint.h
    [StructLayout(LayoutKind.Sequential)]
    struct Status { internal uint Job; internal int Document, Page, Total, Completion, Error; }
    [ComImport,Guid("5ab89b06-8194-425f-ab3b-d7a96e350161"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Job
    {
        void Cancel();
        void GetJobStatus(out Status status);
    }
    [ComImport,Guid("7a77dc5f-45d6-4dff-9307-d8cb846347ca"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Input
    {
        void Read(IntPtr p,uint n,out uint read);
        void Write([In,MarshalAs(UnmanagedType.LPArray,SizeParamIndex=1)]byte[] data,uint n,out uint written);
        void Close();
    }
    [DllImport("XpsPrint.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int StartXpsPrintJob(string printerName,string jobName,string outputFileName,
        IntPtr progressEvent, IntPtr completionEvent, IntPtr printablePagesOn, uint printablePagesOnCount,
        out Job job, out Input data, IntPtr ticketStream);

    static void Assert(bool ok,string id,string description)
    {
        File.AppendAllText("driver.tsv",$"pdfdevice.{id}\t{(ok?"PASS":"FAIL")}\t{description}\n");
        if(!ok)throw new InvalidDataException(id+"  "+description);
        Console.WriteLine("PASS "+id);
    }
    static bool LocalPdf(PrintQueue queue)
    {
        queue.Refresh();
        return string.Equals(queue.Name,Device,CI)&&string.Equals(queue.FullName,Device,CI)
            &&string.Equals(queue.QueueDriver.Name,Device,CI)&&string.Equals(queue.QueuePort.Name,"PORTPROMPT:",CI)
            &&!queue.IsShared&&!queue.IsOffline&&!queue.IsPaused&&!queue.IsInError;
    }
    internal static void Run()
    {
        const string target="driver.pdf";
        var path=Path.GetFullPath(target);
        if(path.StartsWith(@"\\")||File.Exists(path)||File.Exists("driver.tsv")||File.Exists("driver.xps"))
            throw new InvalidOperationException("Virtual test needs a fresh local output folder.");
        using var local=new LocalPrintServer();
        using var queue=local.GetPrintQueue(Device);
        Assert(LocalPdf(queue),"identity","本机 Microsoft Print to PDF，专用驱动、PORTPROMPT、未共享、工作正常");
        var p=new SheetPrint.Profile{Media=0,Direction=0,Numbers=true,Format=new SheetPrint.Style{Layout=1,Header="PrismSnap",FileName=true,Bold=true}};
        var sources=new[]{Brushes.Gray,Brushes.DarkCyan,Brushes.Crimson,Brushes.Gold}.Select(color=>Images.Draw(480,240,dc=>{
            dc.DrawRectangle(color,null,new Rect(0,0,480,240));
            dc.DrawRectangle(Brushes.White,null,new Rect(16,16,24,24));
        })).ToArray();
        var plan=p.Create(sources,new[]{"First","Second","Third","Last"});
        var original=queue.DefaultPrintTicket;
        var request=SheetPrint.Configure(original,0,false,1);
        var jobTicket=queue.MergeAndValidatePrintTicket(original,request).ValidatedPrintTicket;
        Assert(jobTicket.PageMediaSize?.PageMediaSizeName==PageMediaSizeName.ISOA4&&jobTicket.CopyCount==1&&jobTicket.PageOrientation==PageOrientation.Portrait,
            "ticket","合并并核对驱动回传的 A4 纵向、单份打印票据");
        var range=SheetPrint.Range(System.Windows.Controls.PageRangeSelection.UserPages,plan.Count,0,2,3);
        var document=SheetPrint.ForQueue(plan,queue,jobTicket,range.First,range.Last,()=>throw new InvalidOperationException("Driver omitted media size"));
        var size=document.DocumentPaginator.PageSize;
        Assert(document.DocumentPaginator.PageCount==2&&Math.Abs(size.Width-794)<2&&Math.Abs(size.Height-1123)<2,
            "range",$"四页选择第 2–3 页，驱动返回 {size.Width:0.00} × {size.Height:0.00} DIP");
        using(var xps=new XpsDocument("driver.xps",FileAccess.ReadWrite)){
            var writer=XpsDocument.CreateXpsDocumentWriter(xps);
            writer.Write(document,jobTicket);
        }
        var packet=File.ReadAllBytes("driver.xps");
        Assert(packet.Length>1000&&LocalPdf(queue)&&!File.Exists(path),"ready","复核虚拟设备并生成 WPF XPS 文档");
        using var complete=new EventWaitHandle(false,EventResetMode.ManualReset);
        Marshal.ThrowExceptionForHR(StartXpsPrintJob(Device,"PrismSnap local PDF test",path,IntPtr.Zero,complete.SafeWaitHandle.DangerousGetHandle(),
            IntPtr.Zero,0,out var job,out var data,IntPtr.Zero));
        bool closed=false;
        try{
            data.Write(packet,(uint)packet.Length,out uint written);
            if(written!=packet.Length)throw new InvalidDataException("XPS stream length");
            data.Close();closed=true;
            if(!complete.WaitOne(TimeSpan.FromSeconds(45)))throw new TimeoutException("Virtual printer did not finish");
            job.GetJobStatus(out var status);
            Assert(status.Completion==1&&status.Error==0,"status",$"本机 PDF 虚拟队列完成状态 {status.Completion}，返回值 {status.Error}");
        }catch{
            try{job.Cancel();}catch{ }
            throw;
        }finally{
            if(!closed)try{data.Close();}catch{ }
            Marshal.ReleaseComObject(data);Marshal.ReleaseComObject(job);
        }
        var result=File.ReadAllBytes(path);
        Assert(result.Length>3000&&result.AsSpan().StartsWith("%PDF-"u8),"file",$"虚拟打印生成 PDF，{result.Length} 字节");
    }
}
