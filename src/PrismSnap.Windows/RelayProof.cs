using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace PrismSnap;
internal sealed partial class App
{
    async Task RelayProof(string root)
    {
        string log=Path.Combine(root,"relay.tsv");
        void Check(string key,bool ok,string note){
            File.AppendAllText(log,$"relay.{key}\t{(ok?"PASS":"FAIL")}\t{note}\n");
            if(!ok)throw new InvalidDataException(key+" "+note);
        }
        var folder=Directory.CreateDirectory(Path.Combine(root,"打开样例 72")).FullName;
        var inputs=new[]{"项目 一.PNG","第二张.fsc","third.prism"};
        var sources=new[]{"rendered.png","vectors.fsc","editable.prism"};
        string[] files=inputs.Select(i=>Path.Combine(folder,i)).ToArray();
        for(int i=0;i<files.Length;i++)File.Copy(Path.Combine(root,"interchange",sources[i]),files[i],true);
        string extra=Path.Combine(root,"checks.txt");
        Check("filter",FileRelay.Paths(new[]{extra,"--tray",Path.Combine(root,"missing.png"),folder,files[0]}).SequenceEqual(files.Take(1)),
            "过滤选项、目录、缺失文件及非图像文件，保留大写扩展名");
        Check("media",FileRelay.Media("视频.PSVIDEO")&&FileRelay.Media("test.MP4")&&FileRelay.Media("test.wav")&&!FileRelay.Media("test.gif"),"媒体文件进入剪辑器，GIF 按动图处理");
        var id=Guid.NewGuid().ToString("N");string name="PrismSnap2.Test."+id;
        var received=new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls=0;
        var original=P;P=new Preferences{Folder=root,RememberFiles=false};ApplyProfile();
        try{
            using var listener=new FileRelay(paths=>Dispatcher.BeginInvoke(()=>{
                calls++;OpenRequested(paths);received.TrySetResult(paths);
            }),name);
            Check("relative",!await FileRelay.Forward(inputs,name),"接收端拒绝未解析为绝对路径的请求");
            Check("unknown",!await FileRelay.Forward(new[]{extra},name)&&calls==0,"接收端拒绝不在打开列表内的文件，未创建标签");
            var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=folder};
            if(Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(Path.GetFullPath(Environment.GetCommandLineArgs()[0]));
            start.ArgumentList.Add("--proof-forward");start.ArgumentList.Add(id);
            foreach(var file in inputs)start.ArgumentList.Add(file);
            start.ArgumentList.Add("--tray");start.ArgumentList.Add(extra);
            using var child=Process.Start(start)!;
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(16));
            Check("process",child.ExitCode==0&&child.Id!=Environment.ProcessId,"第二个程序进程以独立工作目录传送相对路径，得到本用户管道确认");
            var actual=await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Check("order",actual.SequenceEqual(files)&&Desk is {Docs.Count:3}&&Desk.Docs.Select(x=>x.Path).SequenceEqual(files),
                "含空格、中文、PNG 和两种工程的交接顺序与编辑器标签一致");
            Check("layers",!Desk!.Docs[0].Editor.HasMarks&&Desk.Docs[1].Editor.HasMarks&&Desk.Docs[2].Editor.HasMarks,"导入时保留两份工程的对象，PNG 作为合并图");
            var first=Desk.Docs[0];first.Editor.Dirty=true;
            Desk.WindowState=System.Windows.WindowState.Minimized;
            Check("again",await FileRelay.Forward(new[]{files[0]},name),"同一会话可以连续接收");
            for(int i=0;i<100&&calls<2;i++)await Task.Delay(20);
            Check("restore",calls==2&&Desk.Docs.Count==4&&Desk.WindowState!=System.Windows.WindowState.Minimized&&Desk.Docs[0]==first&&first.Dirty,
                "再次打开自动恢复最小化窗口，保留未保存的标签及更改状态");
        }finally{
            if(Desk!=null){Desk.Docs.ForEach(d=>d.Editor.Dirty=false);Desk.Close();}
            P=original;ApplyProfile();
        }
    }
}
