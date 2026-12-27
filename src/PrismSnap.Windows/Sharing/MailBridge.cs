using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PrismSnap;

// Simple MAPI, Windows 8+. Keep the modal dialog, a blank recipient list and the owner handle together.
// https://learn.microsoft.com/windows/win32/api/mapi/nc-mapi-mapisendmailw
internal static class MailBridge
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Message
    {
        public uint Reserved;
        public nint Subject,Body,Kind,Date,Conversation;
        public uint Flags;
        public nint Originator;
        public uint Recipients;
        public nint Addresses;
        public uint Count;
        public nint Files;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Attachment
    {
        public uint Reserved,Flags,Position;
        public nint Path,Name,Type;
    }
    internal delegate uint Invoke(nuint session,nint window,nint message,uint flags,uint reserved);
    [DllImport("MAPI32.dll",EntryPoint="MAPISendMailW",ExactSpelling=true,CharSet=CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern uint ShowModal(nuint session,nint window,nint message,uint flags,uint reserved);
    const uint LogonUi=1,Dialog=8,UserAbort=1;
    const string Unavailable="未能打开支持 Simple MAPI 的默认邮件程序。请先保存 EML 草稿。";
    internal static Invoke? TestClient {get;set;}

    internal static bool Show(Window owner,string subject,string body,IReadOnlyList<MessageDraft.Part> parts)
    {
        Invoke client=App.Testing?TestClient??throw new InvalidOperationException("No test mail client."):ShowModal;
        if(parts.Count<1)throw new ArgumentException("请至少选择一份附件。");
        if(subject.Contains('\0')||body.Contains('\0'))throw new InvalidDataException("主题或正文含有无效字符。");
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var p in parts){
            if(!MessageDraft.SafeFileName(p.FileName))throw new InvalidDataException("请检查附件名称。");
            if(!names.Add(p.FileName))throw new IOException("附件重名，请缩短文件名或修改模板。");
        }
        nint handle=new WindowInteropHelper(owner).EnsureHandle();
        var memory=new Stack<nint>();
        nint Track(nint pointer){memory.Push(pointer);return pointer;}
        nint Text(string value)=>Track(Marshal.StringToHGlobalUni(value));
        var files=new List<string>();
        string dir=Directory.CreateTempSubdirectory("prism-draft-").FullName;
        try{
            int size=Marshal.SizeOf<Attachment>();
            var descriptors=Track(Marshal.AllocHGlobal(checked(size*parts.Count)));
            for(int i=0;i<parts.Count;i++){
                var entry=parts[i];
                string path=Path.Combine(dir,entry.FileName);
                using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    files.Add(path);
                    var source=entry.Open();
                    using var release=entry.Own?source:null;
                    source.CopyTo(output);
                }
                Marshal.StructureToPtr(new Attachment{Position=uint.MaxValue,Path=Text(path),Name=Text(entry.FileName)},descriptors+i*size,false);
            }
            var msg=Track(Marshal.AllocHGlobal(Marshal.SizeOf<Message>()));
            Marshal.StructureToPtr(new Message{Subject=Text(subject),Body=Text(body),Count=(uint)parts.Count,Files=descriptors},msg,false);
            uint rc;
            try{rc=client(0,handle,msg,LogonUi|Dialog,0);}
            catch(Exception e) when(e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException){throw new InvalidOperationException(Unavailable);}
            if(rc==UserAbort)return false;
            if(rc!=0)throw new InvalidOperationException(Unavailable+" ("+rc+")");
            return true;
        }finally{
            while(memory.TryPop(out nint p))Marshal.FreeHGlobal(p);
            foreach(var f in files)try{File.Delete(f);}catch(IOException){}catch(UnauthorizedAccessException){}
            try{Directory.Delete(dir,false);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
