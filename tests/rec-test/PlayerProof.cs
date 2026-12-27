using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PrismSnap;

// Optional. Only a local synthetic silent clip generated for this run can be opened.
// The player and title are assessed separately. This is never part of normal Run.ps1.
public partial class RecorderWindow
{
    internal static void OpenTestClip(bool convert)
    {
        var a=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        a.Resources=new ResourceDictionary{Source=new Uri("Theme.xaml",UriKind.Relative)};
        a.Startup+=async(_,_)=>{
            try{await Demonstrate(convert);a.Shutdown(0);}
            catch(Exception e){Console.Error.WriteLine(e);a.Shutdown(1);}
        };
        Environment.ExitCode=a.Run();
    }
    static IEnumerable<T> AllVisible<T>(DependencyObject u) where T:FrameworkElement
    {
        if(u is T element)yield return element;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(u);i++)
            foreach(var v in AllVisible<T>(VisualTreeHelper.GetChild(u,i)))yield return v;
    }
    static async Task Demonstrate(bool convert)
    {
        var id=Guid.NewGuid().ToString("N")[..8];
        string root=Path.GetFullPath("PrismSnap-silent-"+id);
        if(root.StartsWith(@"\\")||Directory.Exists(root)||new DriveInfo(Path.GetPathRoot(root)!).DriveType!=DriveType.Fixed)throw new InvalidOperationException();
        string clip=Path.Combine(Directory.CreateDirectory(Path.Combine(root,"source")).FullName,"PrismSnap 原片 "+id+".mp4");
        string output=Path.Combine(Directory.CreateDirectory(Path.Combine(root,"result")).FullName,"PrismSnap 成片 "+id+".mp4");
        await MovieTools.Run("ffmpeg",new[]{"-loglevel","error","-f","lavfi","-i","testsrc2=s=384x216:rate=12:d=55","-an","-c:v","libx264","-pix_fmt","yuv420p","-preset","veryfast","-n",clip});
        async Task Verify(string file){
            var info=await MovieTools.Inspect(file);
            if(info.Width!=384||info.Height!=216||Math.Abs(info.Duration-55)>.15||info.Sound)throw new InvalidDataException("Unexpected test track");
            Console.WriteLine("Silent synthetic clip "+Path.GetFileName(file)+" "+info);
        }
        await Verify(clip);
        var rec=new RecorderWindow(root,()=>Task.FromResult<Rect?>(null),null){Opacity=0,ShowInTaskbar=false,ShowActivated=false,last=clip};
        try{
            if(!convert){
                var menu=rec.RecentMenu(rec.Last);
                var play=menu.Items.OfType<MenuItem>().Single(b=>Equals(b.Header,"播放"));
                string start=rec.Info.Text;
                play.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,play));
                if(start!=rec.Info.Text)throw new IOException(rec.Info.Text);
            }else{
                var win=Converter(rec,clip,false);
                win.ShowInTaskbar=false;win.Show();win.UpdateLayout();
                try{
                    var items=AllVisible<FrameworkElement>(win).ToArray();
                    var path=items.OfType<TextBox>().Single(t=>t.Name=="OutputPath");
                    var play=items.OfType<Button>().Single(b=>b.Name=="PlayResult");
                    var command=items.OfType<Button>().Single(b=>Equals(b.Content,"转换"));
                    var status=items.OfType<TextBlock>().Single(b=>b.Name=="ConverterStatus");
                    path.Text=output;
                    command.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,command));
                    for(int i=0;i<1800&&!play.IsVisible&&status.Text.Length==0;i++)await Task.Delay(50);
                    if(!play.IsVisible||status.Text.Length!=0)throw new IOException("Conversion failed "+status.Text);
                    await Verify(output);
                    play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,play));
                    if(status.Text.Length!=0)throw new IOException(status.Text);
                }finally{win.Close();}
            }
            Console.WriteLine("Check associated player title "+Path.GetFileName(convert?output:clip));
        }finally{rec.Close();}
    }
}
