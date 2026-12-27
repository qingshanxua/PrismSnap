using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using PrismSnap;

class ProjectTest
{
    public static void Run()
    {
        var app=new Application();
        app.Resources=new ResourceDictionary{Source=new Uri("Theme.xaml",UriKind.Relative)};
        string dir=Environment.CurrentDirectory;
        string path=Path.Combine(dir,"测试工程.psvideo");
        var win=new TimelineWindow(dir,path){Opacity=0,ShowInTaskbar=false,ShowActivated=false};
        win.Loaded+=async(_,_)=>{
            try{
                for(int i=0;i<400 && win.Collect().Marks.Count==0;i++) await Task.Delay(250);
                var p=win.Collect();
                if(p.Marks.Count!=4 || p.Cuts.Count!=2 || p.Zooms.Count!=2 || p.Title!="棱镜截图") throw new Exception("Open failed "+win.Info.Text);
                win.Objects.SelectedIndex=0;win.EditLabel.Text="编辑测试";win.MarkStart.Text="0.75";
                typeof(TimelineWindow).GetMethod("ApplyMark",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(win,new object[]{win,new RoutedEventArgs()});
                var changed=win.Collect();
                if(changed.Marks[0].Start!=.75 || changed.Marks[0].Text!="编辑测试"||!win.HasChanges)throw new Exception("Edit failed");
                string marksDir=Directory.CreateDirectory(Path.Combine(dir,"ui-layers")).FullName;
                win.UpdateLayout();
                var list=(List<TimedLayer>)typeof(TimelineWindow).GetMethod("Rasterize",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(win,new object[]{marksDir})!;
                if(list.Count!=4)throw new Exception("Layer export");
                await win.VerifyTrackEditor(dir);
                await MediaCoverage.CheckWindow(win);
                await RecorderCoverage.Process();
                await TimelineWindow.VerifyLeaving(dir);
                await RecorderWindow.VerifyCameraControls(dir);
                await TimelineWindow.VerifyFrameMotion(dir);
                await TimelineWindow.VerifyMovieKeys(dir);
                Console.WriteLine("Opened video project "+p.Source+" / "+p.Width+" × "+p.Height+" via window: "+win.Info.Text);
                Console.WriteLine("Edited text and timing; PNG bytes: "+string.Join(",",list.Select(l=>new FileInfo(l.File).Length)));
            } catch(Exception ex){Console.WriteLine(ex);Environment.ExitCode=1;}
            finally {win.RememberState();win.Close();}
        };
        app.Run(win);
    }
}

