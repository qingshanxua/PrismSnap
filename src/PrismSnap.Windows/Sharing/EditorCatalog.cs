using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;

namespace PrismSnap;
internal static partial class ExternalApps
{
    sealed class Catalog
    {
        internal readonly List<AppLink> Items;
        internal int Primary;
        internal Catalog(Preferences p)
        {
            Items=p.Editors.ToList();Primary=Math.Clamp(p.DefaultEditor,0,Math.Max(0,Items.Count-1));
        }
        internal int Change(string name,string path,int at)
        {
            string file=path.Trim().Trim('"');
            if(string.IsNullOrWhiteSpace(name)||!File.Exists(file)||!file.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请填写名称并选择存在的 .exe 文件。");
            var link=new AppLink(name.Trim(),Path.GetFullPath(file));
            if(at<0){Items.Add(link);return Items.Count-1;}
            Items[at]=link;return at;
        }
        internal int Move(int i,int shift)
        {
            var j=i+shift;if(i<0||j<0||j>=Items.Count)return i;
            (Items[i],Items[j])=(Items[j],Items[i]);
            Primary=Primary==i?j:Primary==j?i:Primary;
            return j;
        }
        internal void Remove(int at)
        {
            Items.RemoveAt(at);if(Primary>at)Primary--;
            if(Primary>=Items.Count)Primary=0;
        }
        internal void Apply(Preferences p){p.Editors=Items.ToList();p.DefaultEditor=Primary;p.Save();}
    }
    static ProcessStartInfo Request(AppLink link,string file)
    {
        var request=new ProcessStartInfo(link.Path){UseShellExecute=false};
        request.ArgumentList.Add(file);
        return request;
    }
    internal static void Proof(string folder)
    {
        using var log=new StreamWriter(Path.Combine(folder,"apps.tsv")){AutoFlush=true};
        void Check(string key,bool ok,string note)
        {
            log.WriteLine($"apps.{key}\t{(ok?"PASS":"FAIL")}\t{note}");if(!ok)throw new InvalidDataException(key);
        }
        var p=new Preferences();var c=new Catalog(p);
        string path=Environment.ProcessPath??throw new FileNotFoundException();
        c.Change(" 画板 ",path,-1);c.Change(" 图像 ",path,-1);c.Change(" 标注 ",path,-1);
        Check("add",c.Items.Count==3&&c.Items[0].Name=="画板"&&c.Primary==0,"添加三个独立入口并去除空格");
        c.Change("样本",path,1);
        Check("edit",c.Items[1].Name=="样本"&&c.Items.Count==3&&p.Editors.Count==0,"修改草稿不影响原设置");
        c.Primary=1;c.Move(1,-1);
        Check("up",c.Primary==0&&c.Items[0].Name=="样本","上移保留默认程序");
        c.Move(0,1);c.Move(2,1);
        Check("down",c.Primary==1&&c.Items[1].Name=="样本"&&c.Items.Last().Name=="标注","下移及末尾边界");
        c.Remove(0);c.Apply(p);
        Check("commit",p.Editors.Count==2&&p.DefaultEditor==0&&p.Editors[0].Name=="样本","删除首项后保存，默认项随列表更新");
        c.Remove(0);c.Remove(0);
        Check("cancel",p.Editors.Count==2&&c.Primary==0&&c.Items.Count==0,"放弃第二次编辑时保留已提交的两个入口");
        try{c.Change("",path,-1);throw new InvalidDataException();}catch(ArgumentException){Check("invalid",true,"拒绝空名称");}
        string sample=Path.Combine(folder,"本地样例 01.png");Images.Save(sample,CodecChecks.Fixture());
        try{c.Change("无效",sample,-1);throw new InvalidDataException();}catch(ArgumentException){Check("ext",true,"拒绝将图像作为编辑程序");}
        var request=Request(p.Editors[0],sample);
        Check("api",!request.UseShellExecute&&request.FileName==path&&request.ArgumentList.Single()==sample&&Images.Load(request.ArgumentList[0]).PixelWidth==232,
            "传递独立 PNG 路径参数，包含空格和中文；不启动用户应用");
    }
}