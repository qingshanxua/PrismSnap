using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using System.Linq;
namespace PrismSnap;
class App
{
    public static bool Testing = true; public static ImageSource Mark = null!;
    [STAThread] static void Main(string[] args)
    {
        if(args.SequenceEqual(new[]{"--virtual-pdf"})){
            try{VirtualProof.Run();}
            catch(Exception e){Console.Error.WriteLine(e.Message);Environment.ExitCode=2;}
            return;
        }
        var img = Images.Draw(718,2600,dc=>{ for(int j=0;j<26;j++)dc.DrawRectangle(j%2==0?Brushes.Crimson:Brushes.Teal,null,new Rect(0,j*100,718,100)); });
        var single = new SheetPrint.Plan(new[]{img},false,0,false,10,true);
        if(single.Count!=1) throw new Exception("whole");
        Console.WriteLine("PASS whole");
        var plan = new SheetPrint.Plan(new[]{img,img},true,0,false,10,true);
        if(plan.Count!=6 || plan.Slice(0).Height!=1021 || plan.Slice(1).Top!=1021 || plan.Slice(2).Height!=558 || plan.Slice(3).Top!=0) throw new Exception("splits");
        Console.WriteLine("PASS split and batch");
        if(plan[2].PixelWidth!=794 || plan[2].PixelHeight!=1123)throw new Exception("paper");
        Console.WriteLine("PASS paper size");
        var doc=plan.Document(new Size(800,1130),new Rect(12,11,776,1100),1,4);
        if(doc.DocumentPaginator.PageCount!=4) throw new Exception("print range");
        Console.WriteLine("PASS four page print range, no printer contacted");
        var worker = new System.Threading.Thread(()=>{
            using var file=File.Create("test.pdf");
            Images.WritePdf(file,plan);
        });
        worker.SetApartmentState(System.Threading.ApartmentState.STA); worker.Start(); worker.Join();
        Console.WriteLine("PASS PDF");
    }
}


