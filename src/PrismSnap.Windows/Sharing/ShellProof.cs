using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace PrismSnap;
internal sealed partial class App
{
    void LocationProof(string root)
    {
        string? located=SelectedFileInTest,opened=OpenedFolderInTest;
        var dir=Directory.CreateDirectory(Path.Combine(root,"路 径, #[保存] & 100%")).FullName;
        using var log=new StreamWriter(Path.Combine(dir,"location.tsv")){AutoFlush=true};
        void Check(string name,bool pass,string note){
            log.WriteLine($"location.{name}\t{(pass?"PASS":"FAIL")}\t{note}");if(!pass)throw new InvalidDataException(note);
        }
        if(!Testing)throw new InvalidOperationException();
        try{
            var bytes=Images.Bytes(Images.Draw(47,31,d=>d.DrawRectangle(Brushes.Teal,null,new Rect(0,0,47,31))));
            var file=Path.Combine(dir,"第一张, #2（试用）- ž [選択] .png");
            var other=Path.Combine(dir,"第一张.png");
            File.WriteAllBytes(file,bytes);File.WriteAllBytes(other,bytes);
            RevealFile(file);
            Check("file",SelectedFileInTest==file,"文件名含半角逗号、空格、方括号、井号和多语文字，按 Shell ID 取回相同完整文件名");
            RevealFile(other);
            Check("second",SelectedFileInTest==other,"同目录的短文件名与相似前缀长文件名分别定位");
            Explore(Path.Combine(dir,".","..",Path.GetFileName(dir)));
            Check("dir",OpenedFolderInTest==dir,"Shell ID 取回的文件夹名称保留空格、逗号、百分号、井号及 &");
            Explore(dir+Path.DirectorySeparatorChar);
            Check("slash",OpenedFolderInTest==dir+Path.DirectorySeparatorChar,"保留目录末尾的分隔符");
            bool missing=false;
            try{RevealFile(Path.Combine(dir,"missing.png"));}catch(FileNotFoundException){missing=true;}
            Check("missing",missing&&SelectedFileInTest==other,"源文件失效时保留此前定位，不触发空目录请求");
            bool wrong=false;
            try{Explore(file);}catch(DirectoryNotFoundException){wrong=true;}
            Check("wrong",wrong&&OpenedFolderInTest==dir+Path.DirectorySeparatorChar,"普通文件不会作为目录执行");
        }finally{SelectedFileInTest=located;OpenedFolderInTest=opened;}
    }
    async Task ShellProof(string root)
    {
        using var log=new StreamWriter(Path.Combine(root,"shell.tsv")){AutoFlush=true};
        void Assert(string id,bool passed,string note)
        {
            log.WriteLine($"win.{id}\t{(passed?"PASS":"FAIL")}\t{note}");
            if(!passed)throw new InvalidDataException(id+" "+note);
        }
        var desk=new Desk(this);
        try{
            PageStudio.CheckScannerList(this,desk,Assert);
            await desk.RecycleProof(root,Assert);
        }finally{desk.Docs.ForEach(t=>t.Editor.Dirty=false);desk.Close();}
    }
}
internal sealed partial class PageStudio
{
    internal static void CheckScannerList(App app,Desk desk,Action<string,bool,string> check)
    {
        var panel=new PageStudio(desk,app,Array.Empty<PageSource>(),6);
        try{
            panel.SetDevices(new[]{("a","A"),("b","B")});panel.device.SelectedIndex=2;
            panel.SetDevices(new[]{("b","B"),("c","C")});
            check("scanOrder",panel.device.SelectedIndex==1&&panel.device.SelectedItem?.ToString()=="B","模拟设备列表顺序交换，仍选中同一个设备");
            panel.SetDevices(new[]{("a","A")});
            check("scanLost",panel.device.SelectedIndex==0&&panel.device.SelectedItem?.ToString()==chooser,"所选设备断开，恢复系统向导，防止误选其他设备");
            var infos=Send.Scanners(); // no connection, image transfer or scanner UI
            panel.RefreshDevices();
            check("scanList",panel.scannerIds.Count==infos.Count&&panel.device.Items.Count==infos.Count+1
                &&panel.scannerIds.Order().SequenceEqual(infos.Select(x=>x.Id).Order())&&panel.device.SelectedIndex==(infos.Count>0?1:0),
                $"Windows WIA 设备列表读回 {infos.Count} 台，刷新按钮的设备列表与系统一致。未连接或操作传感器");
        }finally{panel.Close();}
    }
}
internal sealed partial class Desk
{
    internal async Task RecycleProof(string root,Action<string,bool,string> check)
    {
        const string prefix="PrismSnap-Probe-";
        var filename=prefix+Guid.NewGuid().ToString("N")+".png";
        var path=Path.Combine(root,filename);
        if(!App.Testing||!Path.IsPathFullyQualified(root)||root.StartsWith(@"\\")||
            new DriveInfo(Path.GetPathRoot(root)!).DriveType!=DriveType.Fixed||File.Exists(path)||Directory.Exists(path))
            throw new InvalidOperationException("Shell fixture requires new local storage");
        var bytes=Images.Bytes(Images.Draw(224,128,d=>{
            d.DrawRectangle(Brushes.Teal,null,new Rect(0,0,224,128));
            d.DrawEllipse(Brushes.Gold,null,new Point(100,67),36,36);
        }));
        using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))output.Write(bytes);
        OpenPaths(new[]{path});var first=Current!;
        OpenPaths(new[]{path});var second=Current!;
        check("source",first!=second&&first.Path==path&&second.Path==path&&P.Recent.Contains(path)
            &&(File.GetAttributes(path)&FileAttributes.ReparsePoint)==0&&File.ReadAllBytes(path).SequenceEqual(bytes),
            "新建 224 × 128 自测图，两个标签均关联同一测试文件，回收前核对原始字节");
        using var receipt=MoveToBin(path);
        bool gone=!File.Exists(path);
        try{
            check("recycle",gone&&Docs.All(x=>x.Path==null&&x.Editor.Dirty)&&!P.Recent.Contains(path),"Windows 已返回该文件的回收站项，两个标签解除关联并标记未保存，历史移除");
            var copy=Path.Combine(root,"additional.png");Images.Save(copy,second.Editor.Render());
            check("copy",Images.Load(copy).PixelWidth==224&&Images.Bytes(first.Editor.Render()).SequenceEqual(Images.Bytes(Images.Load(copy))),"两个标签均保留图像，另存副本并回读");
        }finally{
            if(gone)receipt.RestoreSample();
        }
        for(int i=0;i<15&&!File.Exists(path);i++)await Task.Delay(40);
        check("restored",File.Exists(path)&&File.ReadAllBytes(path).SequenceEqual(bytes)&&Docs.All(x=>x.Path==null),
            "只还原该测试文件，内容逐字节一致，恢复后标签仍为独立副本");
    }
}
