using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using static PrismSnap.DialogProof;

namespace PrismSnap;

// Read independent Win64 MAPI offsets instead of marshalling back through MailBridge.
internal sealed class MailContract
{
    internal string Subject="",Body="";
    internal List<(string Name,string File,byte[] Blob)> Files=new();
    internal int Calls;
    internal bool Closed=>Files.Count!=0&&Files.All(x=>!File.Exists(x.File)&&!Directory.Exists(Path.GetDirectoryName(x.File)));
    internal uint Result=1;
    internal nint Owner;
    internal uint Inspect(nuint session,nint parent,nint msg,uint flags,uint reserved)
    {
        Calls++;
        if(IntPtr.Size!=8||Marshal.SizeOf<MailBridge.Message>()!=96||Marshal.SizeOf<MailBridge.Attachment>()!=40||
           parent!=Owner||parent==0||session!=0||reserved!=0||flags!=9)throw new InvalidDataException("Win64 MAPI flags");
        string Unicode(nint address,int n)=>Marshal.PtrToStringUni(Marshal.ReadIntPtr(address,n))!;
        foreach(int i in new[]{0,48,64})if(Marshal.ReadInt32(msg,i)!=0)throw new InvalidDataException("MAPI recipients or flags");
        foreach(int i in new[]{24,32,40,56,72})if(Marshal.ReadIntPtr(msg,i)!=0)throw new InvalidDataException("MAPI addresses");
        Subject=Unicode(msg,8);Body=Unicode(msg,16);
        int count=Marshal.ReadInt32(msg,80);
        var first=Marshal.ReadIntPtr(msg,88);
        Files.Clear();
        if(count<1||count>30||first==0)throw new InvalidDataException("MAPI count");
        for(int i=0;i<count;i++){
            var p=first+40*i;
            if(Marshal.ReadInt64(p,0)!=0||Marshal.ReadInt32(p,8)!=-1||Marshal.ReadIntPtr(p,32)!=0)
                throw new InvalidDataException("MAPI attachment fields");
            var path=Unicode(p,16);var name=Unicode(p,24);
            if(!Path.IsPathFullyQualified(path)||Path.GetFileName(path)!=name||!Path.GetFileName(Path.GetDirectoryName(path))!.StartsWith("prism-draft-"))
                throw new InvalidDataException("MAPI temporary file");
            Files.Add((name,path,File.ReadAllBytes(path)));
        }
        return Result;
    }
    internal static void Test(Window owner,byte[] expected,Action<string,bool,string> check)
    {
        var client=new MailContract{Owner=new WindowInteropHelper(owner).EnsureHandle()};
        try{
            MailBridge.TestClient=client.Inspect;
            owner.Field<TextBox>("AttachmentName").Text="第 1 段,彩色";
            owner.Field<TextBox>("Subject").Text="錄製 / 𠮷 🙂";
            owner.Field<TextBox>("MailText").Text="注意\r\n共 18 帧。";
            owner.Press("默认邮件程序…");
            check("win64",client.Calls==1&&client.Files.Count==1&&client.Subject=="錄製 / 𠮷 🙂"&&client.Body=="注意\r\n共 18 帧。","独立读取 Win64 96 字节消息和 40 字节附件，Unicode 标题、正文、窗口、对话选项和零收件人");
            var a=client.Files[0];
            check("handoff",a.Name=="第 1 段,彩色.mp4"&&expected.SequenceEqual(a.Blob)&&client.Closed&&owner.IsVisible,"模拟返回用户取消，中文视频名和内容一致，临时目录已清理，草稿保留");
            client.Result=2;
            owner.Press("默认邮件程序…");
            check("fallback",client.Calls==2&&owner.IsVisible&&client.Closed&&App.UiTree(owner).OfType<TextBlock>().Any(t=>t.Text.Contains("Simple MAPI")),"模拟接口失败，保留附件并提示另存 EML");
            int invalid=0;
            foreach(string bad in new[]{"../a.png","LPT2.png","A:B","A\r\nB.png","sample.png.","CON .png","..","NUL"," "})
                try{MailBridge.Show(owner,"","",new[]{new MessageDraft.Part(bad,()=>Stream.Null)});}catch(InvalidDataException){invalid++;}
            check("unsafeName",invalid==9&&client.Calls==2,"拦截路径、保留设备名、换行和无效名称，未唤起接口");
            var f=new MessageDraft.Part("a.png",()=>new MemoryStream(new byte[]{1,2}));
            try{MailBridge.Show(owner,"","",new[]{f,f with{FileName="A.png"}});}catch(IOException){invalid++;}
            check("duplicate",invalid==10&&client.Calls==2,"同名附件忽略大小写，写入之前拒绝");
            owner.Field<TextBox>("AttachmentName").Text="第 1 段";
        }finally{MailBridge.TestClient=null;}
    }
}
