using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using PrismSnap;

// Optional interactive test of the exact production Shell API. No desktop
// automation, window discovery or automatic "passed" result. Inspect the
// selected item in Explorer after each request. Use this only on a working
// copy of the synthetic outputs from Tests/Run.ps1.
static class ExplorerProof
{
    [STAThread]
    static int Main(string[] args)
    {
        if(args.Length!=3||!Guid.TryParseExact(args[2],"N",out var token))return 2;
        var root=Path.GetFullPath(args[1]);
        if(root.StartsWith(@"\\")||new DriveInfo(Path.GetPathRoot(root)!).DriveType!=DriveType.Fixed)return 3;
        var dir=Path.Combine(root,"PrismSnap QA "+token.ToString("N")[..8]+", #1");
        var img=Path.Combine(dir,"02 棱镜, 选择 # ž.png");
        var near=Path.Combine(dir,"02 棱镜.png");
        var mov=Path.Combine(dir,"03 Clip & 录像, 100%.mp4");
        var pngSource=Path.Combine(root,"GUI","codec","basic.png");
        var nearSource=Path.Combine(root,"GUI","toolbar.png");
        var mp4Source=Path.Combine(root,"rec-test","src.mp4");
        if(args[0]=="prepare"){
            if(!File.Exists(pngSource)||!File.Exists(mp4Source)||!File.Exists(nearSource)||Directory.Exists(dir))return 4;
            Directory.CreateDirectory(dir);
            File.Copy(pngSource,img);File.Copy(nearSource,near);File.Copy(mp4Source,mov);
            Console.WriteLine(Path.GetFileName(dir));return 0;
        }
        if(!Directory.Exists(dir)||(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return 5;
        foreach(var f in new[]{img,near,mov}){
            if(!File.Exists(f)||(File.GetAttributes(f)&FileAttributes.ReparsePoint)!=0||
                !File.ReadAllBytes(f).SequenceEqual(File.ReadAllBytes(f==mov?mp4Source:f==near?nearSource:pngSource)))return 6;
        }
        switch(args[0]){
            case "folder":
                using(var handle=Process.Start(ShellTarget.Folder(dir+Path.DirectorySeparatorChar))){}
                Console.WriteLine("Inspect folder "+Path.GetFileName(dir));break;
            case "short":ShellTarget.Reveal(near);Console.WriteLine("Check selection "+Path.GetFileName(near));break;
            case "photo":ShellTarget.Reveal(img);Console.WriteLine("Check selection "+Path.GetFileName(img));break;
            case "movie":ShellTarget.Reveal(mov);Console.WriteLine("Check selection "+Path.GetFileName(mov));break;
            default:return 7;
        }
        return 0;
    }
}
