using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using static PrismSnap.DialogProof;

namespace PrismSnap;
internal sealed partial class App
{
    async Task LaunchProof(string root,Action<Window,string,int,int> view)
    {
        var folder=Directory.CreateDirectory(Path.Combine(root,"辅助程序 接收")).FullName;
        using var log=new StreamWriter(Path.Combine(folder,"launch.tsv")){AutoFlush=true};
        void Check(string id,bool ok,string note){
            log.WriteLine($"receiver.{id}\t{(ok?"PASS":"FAIL")}\t{note}");
            if(!ok)throw new InvalidDataException(id+" "+note);
        }
        var before=P;
        var id=Guid.NewGuid();
        P=new Preferences{Folder=folder,ConfirmClose=false,RememberFiles=false,Chime=false,OpenExternal=false};
        ApplyProfile();
        var a=Images.Draw(256,166,dc=>dc.DrawRectangle(Brushes.CadetBlue,null,new Rect(14,5,75,89)),Brushes.Gold);
        var b=Images.Draw(267,125,dc=>dc.DrawEllipse(Brushes.Coral,null,new Point(80,62),40,40),Brushes.Navy);
        var received=new ConcurrentQueue<string>();
        var existing=ExternalApps.TestReceiver;
        try{
            ExternalApps.TestReceiver=id;
            using var relay=new FileRelay(paths=>{
                foreach(string path in paths)received.Enqueue(path);
                Dispatcher.BeginInvoke(()=>OpenRequested(paths));
            },"PrismSnap2.Test."+id.ToString("N"));
            string host=Environment.ProcessPath!;
            P.Editors.Add(new("本地测试接收端",host));
            Modal(()=>Send.To(null,"external",a),w=>{
                var list=UiTree(w).OfType<ListBox>().Single();
                Check("choose",list.SelectedIndex==0&&list.SelectedItem.ToString()!.Contains("本地测试接收端"),"从编辑器列表选择测试接收端");
                w.Press("用选中的程序打开");
            });
            await Until(()=>Desk is {Docs.Count:1},"外部编辑器未收到文件");
            Check("prompt",received.Count==1&&Desk!.Current!.Path==received.First()&&Same(Desk.Current.Editor.Render(),a),"独立进程接收实际中文路径和 PNG，通过本用户管道加载到窗口，首图像素一致");
            P.OpenExternal=true;P.Naming="保存_###";
            await OutputTo(b,"save");
            await Until(()=>Desk is {Docs.Count:2},"自动调用后未收到文件");
            Check("default",received.Distinct().Count()==2&&Desk!.Current!.Path==received.Last()&&Same(Desk.Current.Editor.Render(),b)&&Same(Desk.Docs[0].Editor.Render(),a),"自动保存后用默认编辑器打开新图，保留先前标签和原始像素");
            Check("keep",received.All(x=>File.Exists(x)&&Path.GetDirectoryName(x)==folder)&&Directory.GetFiles(folder,"保存_*.png").Length==1,"导出副本和自动保存原稿各自独立");
            P.OpenSavedFile=true;P.Format="bmp";P.GrayOutput=true;
            await OutputTo(b,"save");
            await Until(()=>Desk is {Docs.Count:3},"未收到保存原件");
            var actual=Directory.GetFiles(folder,"保存_*.bmp").Single();
            var raw=File.ReadAllBytes(actual);
            Check("actual",received.Last()==actual&&Desk!.Current?.Path==actual&&Directory.GetFiles(folder,"*.png").Length==3&&raw[0]=='B'&&raw[1]=='M',
                  "用外部接收进程打开刚保存的 BMP 路径，核对文件头，目录内未增加 PNG 副本");
            Check("prepared",Same(Desk!.Current!.Editor.Render(),PrepareFile(b))&&!Same(Desk.Current.Editor.Render(),b),"编辑器打开的像素匹配已保存的灰度转换结果");
            ExternalApps.TestReceiver=null;
            try{
                ExternalApps.Open(null,P,b,P.Editors.First(),false,actual);throw new InvalidDataException("测试接收端防护失效");
            }catch(InvalidOperationException){
                Check("guard",File.ReadAllBytes(actual).SequenceEqual(raw),"启动失败仍完整保留原文件");
            }finally{ExternalApps.TestReceiver=id;}
            P.Editors.Clear();
            Modal(()=>Send.To(null,"external",a),w=>w.Press("取消"));
            Check("cancel",Desk!.Docs.Count==3&&received.Count==3&&Directory.GetFiles(folder,"*.png").Length==3,"取消选取后无新增文件或接收事件");
            try{
                ExternalApps.Open(null,P,a,new AppLink("失效入口",Path.Combine(folder,"removed.exe")));
                throw new InvalidDataException("错误启动不存在的编辑器");
            }catch(IOException){Check("gone",Directory.GetFiles(folder,"*.png").Length==3,"程序已移动先提示，避免产生多余临时图片");}
        }finally{
            Desk?.Close();P=before;ApplyProfile();ExternalApps.TestReceiver=existing;
        }
    }
}
