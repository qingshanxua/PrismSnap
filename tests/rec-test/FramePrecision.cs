using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Globalization;

namespace PrismSnap;
public partial class TimelineWindow
{
    internal static void RunTimeProof(bool keys=false)
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources=new ResourceDictionary{Source=new Uri("Theme.xaml",UriKind.Relative)};
        app.Startup+=async(_,_)=>{
            try{if(keys)await VerifyMovieKeys(Environment.CurrentDirectory);else await VerifyFrameMotion(Environment.CurrentDirectory);}
            catch(Exception ex){Console.WriteLine(ex);Environment.ExitCode=1;}
            finally{app.Shutdown(Environment.ExitCode);}
        };
        app.Run();
    }
    internal static async Task VerifyFrameMotion(string dir)
    {
        using var log=new StreamWriter(Path.Combine(dir,"frame-time.tsv")){AutoFlush=true};
        var folder=Directory.CreateDirectory(Path.Combine(dir,"sample-time")).FullName;
        int failures=0;
        void Check(string key,bool ok,string text){
            log.WriteLine($"timecode.{key}\t{(ok?"PASS":"FAIL")}\t{text}");if(!ok)failures++;
        }
        const int w=176,h=96;
        string source=Path.Combine(folder,"codes.rgb");
        using(var raw=File.Create(source)){
            for(int i=0;i<8;i++){
                byte level=(byte)(20+i*26);
                byte[] row=new byte[w*3];
                for(int y=0;y<h;y++){
                    for(int x=0;x<w;x++){
                        byte gray=y<72?level:(byte)((i>>(x/48)&1)==1?240:8);
                        row[x*3]=row[x*3+1]=row[x*3+2]=gray;
                    }
                    raw.Write(row);
                }
            }
        }
        byte Code(BitmapSource img){
            var convert=new FormatConvertedBitmap(img,PixelFormats.Bgra32,null,0);
            var b=new byte[4];convert.CopyPixels(new Int32Rect(64,24,1,1),b,4,0);
            return (byte)Math.Clamp((int)Math.Round((b[1]-20)/26d),0,255);
        }
        foreach(var (name,rate,clipTime) in new (string,string,Func<int,double>)[]{
            ("variable","25",i=>.03*i*i+.04*i),("high","120",i=>i/120d),("fraction","30000/1001",i=>i*1001d/30000)}){
            var file=Path.Combine(folder,name+".mp4");
            var args=new System.Collections.Generic.List<string>{"-v","error","-y","-f","rawvideo","-pixel_format","rgb24","-video_size","176x96","-framerate",rate,"-i",source};
            if(name=="variable")args.AddRange(new[]{"-vf","settb=1/1000,setpts=N*N*30+N*40","-fps_mode","vfr","-enc_time_base","1:1000","-video_track_timescale","1000"});
            args.AddRange(new[]{"-pix_fmt","yuv420p","-c:v","libx264","-threads","2","-bf","3","-crf","10",file});
            await MovieTools.Run("ffmpeg",args);
            var editor=new TimelineWindow(folder){Opacity=0,ShowInTaskbar=false,ShowActivated=false};
            try{
                editor.Show();editor.UpdateLayout();
                await editor.LoadFile(file);
                if(editor.file!=file)throw new InvalidOperationException("Frame test load failed "+editor.Info.Text);
                var times=new double[8];var ids=new int[8];
                for(int i=0;i<8;i++){
                    if(i>0)editor.StepFrame(1);
                    times[i]=editor.Position.Value;
                    var image=await editor.CurrentFrame(false);ids[i]=Code(image);
                    var destination=Path.Combine(folder,name+"-"+i+".png");
                    var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using var output=File.Create(destination);encoder.Save(output);
                }
                Check(name+".pts",times.Select((t,i)=>Math.Abs(t-clipTime(i))).Max()<.000002,
                    name+" 逐帧位置 "+string.Join(" / ",times.Select(MovieTools.N)));
                Check(name+".color",ids.SequenceEqual(Enumerable.Range(0,8)),name+" 读取每帧的灰度编号 "+string.Join(" ",ids));
                for(int i=0;i<2;i++)editor.StepFrame(1);
                Check(name+".end",Math.Abs(editor.Position.Value-clipTime(7))<.000002,"连续前进停在实际最后一帧");
                bool reverse=true;
                for(int i=6;i>=0;i--){
                    editor.StepFrame(-1);
                    reverse&=Math.Abs(editor.Position.Value-clipTime(i))<.000002;
                }
                editor.StepFrame(-1);
                Check(name+".reverse",reverse&&editor.Position.Value==0,"反向步进至第一帧，继续回退不越界");
                editor.Position.Value=clipTime(3)+.8*(clipTime(4)-clipTime(3));
                var mid=await editor.CurrentFrame(false);
                Check(name+".hold",Code(mid)==3,"停在第 4 帧与第 5 帧之间时保留前一画面");
                editor.Position.Value=editor.media.Duration;
                var tail=await editor.CurrentFrame(false);
                Check(name+".tail",Code(tail)==7,"时间轴最右端保存的确实是最后一帧");
                var edit=new MovieEdit(file, Path.Combine(folder,name+"-out.mp4"),0,editor.media.Duration,0,0,1,.5,.5,0,15,true,new());
                await MovieTools.Render(edit,editor.media,null,default);
                var rendered=await MovieTools.Inspect(edit.Output);
                Check("export."+name,Math.Abs(rendered.Duration-editor.media.Duration)<1.01/rendered.Fps+.0005&&rendered.Width==w&&rendered.Height==h,
                    $"成片长 {rendered.Duration:F6} 秒，原片长 {editor.media.Duration:F6} 秒，导出 {rendered.Fps:F3} 帧/秒");
                if(name=="variable"){
                    foreach(var (id,plan) in new (string,MovieEdit)[]{
                        ("slice",edit with{Start=.25}),
                        ("cut",edit with{CutFrom=.39,CutTo=.95}),
                        ("tail",edit with{Start=1.76})}){
                        try{
                            var updated=plan with{Output=Path.Combine(folder,id+"-out.mp4")};
                            await MovieTools.Render(updated,editor.media,null,default);
                            var actual=await MovieTools.Inspect(updated.Output);
                            Check("export."+id,actual.Width==w&&actual.Height==h&&
                                Math.Abs(actual.Duration-MovieTools.Parts(updated,editor.media,true).Sum(piece=>piece.Length))<.0015,
                                $"变帧率剪辑 {id}，导出 {actual.Duration:F6} 秒");
                        }catch(Exception e){Check("export."+id,false,e.GetBaseException().Message.Replace("\n"," "));}
                    }
                }
            }finally{editor.RememberState();editor.Close();}
        }
        string longFile=Path.Combine(folder,"long.mp4");
        // Loop a short coded source at 120 fps. One timestamp page is 16,384 packets.
        await MovieTools.Run("ffmpeg",new[]{"-v","error","-y","-stream_loop","-1","-i",Path.Combine(folder,"high.mp4"),
            "-map","0:v:0","-an","-frames:v","18120","-c:v","copy","-video_track_timescale","15360",longFile});
        var large=new TimelineWindow(folder){Opacity=0,ShowActivated=false,ShowInTaskbar=false};
        try{
            large.Show();large.UpdateLayout();
            await large.LoadFile(longFile);
            Check("paged",large.media.Duration>150&&large.imagesAt is {Complete:false}&&large.imagesAt.Stamp.Length<=16384,
                $"打开 {large.media.Duration:F3} 秒的高帧率影片只读取第一段时间戳");
            var marks=new[]{201,14280,16378,16384,17657,511,18001};
            foreach(int target in marks){
                large.Position.Value=(target-1)/120d;
                large.StepFrame(1);
                if(large.locating!=null)await large.locating;
                var picture=await large.CurrentFrame(false);
                int code=Code(picture);
                Check("jump"+target,code==target%8&&Math.Abs(large.Position.Value-target/120d)<.000002,
                    $"跨段拖动并步进至第 {target} 帧，目标 {target/120d:F6} 秒，结果 {large.Position.Value:F6} 秒，编号 {code} / {target%8}");
                var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(picture));
                using var output=File.Create(Path.Combine(folder,"long-"+target+".png"));enc.Save(output);
            }
            large.Position.Value=2;
            large.StepFrame(1);large.StepFrame(1);large.StepFrame(1);
            if(large.locating!=null)await large.locating;
            Check("repeat",Math.Abs(large.Position.Value-2.025)<.000002,"跨段定位期间连续前进三帧");
            large.Position.Value=145;large.StepFrame(1);large.Position.Value=8;
            if(large.locating!=null)await large.locating;
            Check("stale",large.Position.Value==8,"拖动播放头时，较早的定位请求不会覆盖新位置");
            large.Position.Value=2;large.StepFrame(1);
            large.Position.Value=149;large.StepFrame(-1);
            if(large.locating!=null)await large.locating;
            Check("redirect",Math.Abs(large.Position.Value-(149-1d/120))<.000002,"跨段定位未完成时拖到新位置，下一次按键只作用于新位置");
            large.Position.Value=17d/120;
            var first=large.ReadFrame(false);
            large.Position.Value=139;
            var (picture2,id2)=await first;
            Check("filename",id2=="17"&&Code(picture2)==1,"导出画面过程中重新拖动，文件名和实际数据仍使用同一帧");
        }finally{large.RememberState();large.Close();}
        var shuffled=FrameTimes.Parse("pts_time=5.040000|duration_time=0.050000\npts_time=5|duration_time=0.04\npts_time=5.04\npts_time=N/A\npts_time=5.09|duration_time=0.08\nstart_time=5",0,25,true);
        Check("order",shuffled!=null&&shuffled.Stamp.Length==3&&Math.Abs(shuffled.Step(.04,1)-.09)<.000001&&
            Math.Abs(shuffled.Step(.09,-1)-.04)<.000001&&Math.Abs(shuffled.End-.17)<.000001,"非零容器起点、解码乱序、重复时间戳、无效时间与尾帧时长");
        if(failures!=0)throw new InvalidOperationException($"Frame precision failures: {failures}");
    }
}
