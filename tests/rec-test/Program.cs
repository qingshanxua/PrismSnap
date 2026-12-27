using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using System.Linq;
using PrismSnap;
class RecTest {
 [STAThread] static void Main(string[] args) { if(args is ["--play-recording"] or ["--play-conversion"]){RecorderWindow.OpenTestClip(args[0]=="--play-conversion");return;} if(args.Contains("--pauses")){PauseProof.Run().GetAwaiter().GetResult();return;} if(args.Contains("--salvage")){RecoveryProof.Run().GetAwaiter().GetResult();return;} if(args.Contains("--sync")){LiveTest.Run(true);return;} if(args.Contains("--moviekeys")){TimelineWindow.RunTimeProof(true);return;} if(args.Contains("--frametime")){TimelineWindow.RunTimeProof();return;} if(args.Contains("--signals")){SignalProof.Run().GetAwaiter().GetResult();return;} if(args.Contains("--convert")){ConverterProof.RunAll().GetAwaiter().GetResult();return;} if(args.Contains("--intro")){CaptureEngine.IntroPrepare();CaptureEngine.IntroCheck().GetAwaiter().GetResult();return;} if(args.Contains("--zoomtest")){ZoomProof.Run().GetAwaiter().GetResult();return;} if(args.Contains("--motion")){MovingTest.Run().GetAwaiter().GetResult();return;} if(args.Contains("--office")) {OfficeCheck.Run();return;} if(args.Contains("--project")) {ProjectTest.Run();return;} if(args.Contains("--fixture")){LiveTest.Run();return;} 
 var app=new Application();
 app.Resources=new ResourceDictionary{Source=new Uri("Theme.xaml",UriKind.Relative)};
 var ed=new TimelineWindow(".");
 var rec=new RecorderWindow(".",()=>Task.FromResult<Rect?>(null),null);
 Take(ed,"timeline",1050,720);
 Take(rec,"record",554,584);
 var card=TimelineWindow.CardBitmap(384,216,"棱镜截图","测试  /  2026");
 var en=new PngBitmapEncoder(); en.Frames.Add(BitmapFrame.Create(card));using(var s=File.Create("cover.png"))en.Save(s);
 var marks=new List<MovieMark>{new("text",.25,2,10,14,0,0,0xFFFFB800,36,"示例",new[]{5d}),
    new("rect",1,3,20,20,160,80,0xFFEA5555,4,"",Array.Empty<double>()),
    new("high",.6,1.8,40,60,200,36,0xFFF0AF1A,1,"",Array.Empty<double>()),
    new("line",0,4,0,0,0,0,0xFFE93424,5,"",new double[]{5,10,50,150,160,30})};
 var project=new MovieProject(1,"src.mp4",384,216,4,0,4,0,0,1,false,1,.5,.5,marks,
    new(){new(.25,.5),new(2.0,2.5)},new(){new(0,1,1.3,.45,.5),new(1.75,3.25,1.75,.6,.5)},true,"棱镜截图","测试  /  2026",1.25,1);
 var path=Path.GetFullPath("测试工程.psvideo");
 project.Write(path);ed.Restore(MovieProject.Read(path));
 var saved=ed.Collect();
 if(System.Text.Json.JsonSerializer.Serialize(project)!=System.Text.Json.JsonSerializer.Serialize(saved with {Source="src.mp4",Width=384,Height=216,Duration=4})) {
 Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(project));Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(saved));
 throw new Exception("Project save roundtrip mismatch"); }
 RecorderCoverage.Settings();CaptureEngine.IntroPrepare();
 MediaCoverage.Prepare(ed,project);
 Console.WriteLine("Movie project restored successfully");
 var png=new BitmapImage(new Uri(Path.GetFullPath("ink.png")));
 var pages=Send.Layout(new[]{png,png},760,1030);
 Console.WriteLine("Print mock "+pages.Pages.Count+" pages; "+pages.DocumentPaginator.GetPage(1).Size);
 Test().GetAwaiter().GetResult(); }
 static void Take(Window window,string title,int w,int h) {
 var elm=(FrameworkElement)window.Content;
 elm.Measure(new Size(w,h));elm.Arrange(new Rect(0,0,w,h));elm.UpdateLayout();
 var bmp=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
 var dr=new DrawingVisual(); using(var dc=dr.RenderOpen()){ dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(245,247,251)),null,new Rect(0,0,w,h));dc.DrawRectangle(new VisualBrush(elm){Stretch=Stretch.None,AlignmentY=AlignmentY.Top},null,new Rect(0,0,w,h));}
 bmp.Render(dr);
 var en=new PngBitmapEncoder();en.Frames.Add(BitmapFrame.Create(bmp));using var s=File.Create(title+".png");en.Save(s);
 }
 static async Task Test() {
 var now=new DateTime(2026,12,26,23,49,20);
 var schedule=RecorderWindow.ParseWhen("00:05",now);
 if(schedule.Seconds!=940 || RecorderWindow.ParseWhen("00:09:20",schedule.ClockTime!.Value).Seconds!=260 || RecorderWindow.ParseWhen("37",now).Seconds!=37) throw new Exception("Schedule");
 Console.WriteLine("Midnight scheduling ✓");
 var info=await MovieTools.Inspect("src.mp4"); Console.WriteLine(info);
 await MediaCoverage.Run();
 await RecorderCoverage.Run();
 await SignalProof.Run();
 await PauseProof.Run();
 await RecoveryProof.Run();
 await ConverterProof.RunAll();
 await MovingTest.Run();await ZoomProof.Run();await CaptureEngine.IntroCheck();
 var none=new List<TimedLayer>();
 var cuts=new List<CutSpan>{new(.25,.5),new(2.0,2.5)};
 var zooms=new List<ZoomSpan>{new(0,1,1.3,.45,.5),new(1.75,3.25,1.75,.6,.5)};
 foreach(var (ext,at) in new[]{("mp4",1.25),("wmv",0.0),("gif",4.0)}) {
 string dest=Path.GetFullPath("advanced."+ext);
 await MovieTools.Render(new MovieEdit("src.mp4",dest,0,4,0,0,1,.5,.5,0,21,false,new List<TimedLayer>{new("ink.png",.1,1.8)},cuts,zooms,new TitlePage("cover.png",at,1)),info,null,default);
 var meta=await MovieTools.Inspect(dest);Console.WriteLine("Advanced "+ext+" "+meta);
 if(Math.Abs(meta.Duration-4.25)>.16)throw new Exception("Timeline duration");
 }
 await MovieTools.Render(new MovieEdit("00001.mkv",Path.GetFullPath("firstcut.mp4"),0,4,0,1,1,.5,.5,0,20,false,none),await MovieTools.Inspect("00001.mkv"),null,default);
 var cut=await MovieTools.Inspect("firstcut.mp4");
 Console.WriteLine("Leading cut "+cut);
 if(Math.Abs(cut.Duration-3)>.10 || cut.Sound)throw new Exception("Leading cut failed");
 if(File.Exists("sound-only.mkv"))File.Delete("sound-only.mkv");
 await CaptureEngine.Mix(null,new[]{"00001-mic.wav"},"sound-only.mkv");
 if(File.Exists("sound-only.mp3"))File.Delete("sound-only.mp3");
 await CaptureEngine.Join(Environment.CurrentDirectory,new[]{"sound-only.mkv"},Path.GetFullPath("sound-only.mp3"),22);
 Console.WriteLine("Sound-only capture "+await MovieTools.Inspect("sound-only.mp3"));
 foreach(var ext in new[]{"mp4","wmv","mp3","m4a","gif"}) {
 string path=Path.GetFullPath("test."+ext); 
 await MovieTools.Render(new MovieEdit("src.mp4",path,0.25,3.75,1,2,1.32,.6,.45,284,20,false,new List<TimedLayer>{new("ink.png",0.55,2.9)}),info,null,default);
 Console.WriteLine(ext+" "+await MovieTools.Inspect(path)); }
 if(File.Exists("00001-mix.mkv")) File.Delete("00001-mix.mkv");
 await CaptureEngine.Mix("00001.mkv",new[]{"00001-mic.wav","00001-mic.wav"},"00001-mix.mkv");
 await CaptureEngine.FinishCheck();
 foreach(var ext in new[]{"mp4","wmv","mp3"}) {
 string path=Path.GetFullPath("joined."+ext);
 if(File.Exists(path)) File.Delete(path);
 await CaptureEngine.Join(Environment.CurrentDirectory,new[]{"00001-mix.mkv","00001-mix.mkv"},path,22);
 Console.WriteLine(ext+" "+await MovieTools.Inspect(path)); }
 var rescue=Path.GetFullPath(".prismsnap-20261226-101010-a12345");
 Directory.CreateDirectory(rescue);
 File.Copy("00001.mkv",Path.Combine(rescue,"00001.mkv"),true);
 File.Copy("00001-mic.wav",Path.Combine(rescue,"00001-mic.wav"),true);
 File.Copy("00001-mix.mkv",Path.Combine(rescue,"00002-mix.mkv"),true);
 File.Copy("00001-mic.wav",Path.Combine(rescue,"00003-mic.wav"),true);
 File.WriteAllText(Path.Combine(rescue,"00004.mkv"),"invalid");
 var salvage=await Recovery.Save(Recovery.Sessions(Environment.CurrentDirectory).First(s=>s==rescue));
 if(salvage.Files.Count!=3 || salvage.Skipped!=1)throw new Exception("Rescue mismatch");
 Console.WriteLine("Recovery success "+salvage.Files.Count+" skipped "+salvage.Skipped);
 foreach(var camera in new[]{"","synthetic"}) {
 var plan=new CapturePlan(0,0,384,216,30,22,true,camera,false,false,".mp4",Environment.CurrentDirectory);
 string tmp="fake"+camera+".mkv";
 if(File.Exists(tmp)) File.Delete(tmp);
 var list=CaptureEngine.GrabArgs(plan,tmp);
 list.RemoveRange(list.IndexOf("-f"),list.IndexOf("desktop")-list.IndexOf("-f")+1);
 list.InsertRange(3,new[]{"-f","lavfi","-i","testsrc2=size=384x216:rate=30:duration=2"});
 if(camera!=""){
 list.RemoveRange(list.IndexOf("-thread_queue_size"),list.IndexOf("video="+camera)-list.IndexOf("-thread_queue_size")+1);
 list.InsertRange(list.IndexOf("-filter_complex"),new[]{"-f","lavfi","-i","testsrc=size=96x54:rate=30:duration=2"});
 }
 await MovieTools.Run("ffmpeg",list);
 Console.WriteLine("Synthetic recorder "+camera+" "+await MovieTools.Inspect(tmp));
 }
 }
}

