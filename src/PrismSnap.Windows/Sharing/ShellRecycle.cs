using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace PrismSnap;

// A successful deletion must hand back an item in the Recycle Bin. The test
// restores exactly this item and never enumerates any other deleted files.
// https://learn.microsoft.com/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperationprogresssink-postdeleteitem
internal sealed class ShellRecycle : IDisposable
{
    [ComImport,Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IItem
    {
        void BindToHandler(IntPtr context,ref Guid handler,ref Guid iid,out IntPtr current);
        void GetParent(out IItem parent);
        void GetDisplayName(uint kind,[MarshalAs(UnmanagedType.LPWStr)] out string name);
        void GetAttributes(uint mask,out uint attributes);
        void Compare(IItem other,uint flags,out int result);
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
    static extern void SHCreateItemFromParsingName(string name,IntPtr ctx,ref Guid iid,out IItem item);
    [ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IOperations
    {
        void Advise(ISink sink,out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr properties);
        void SetOwnerWindow(IntPtr hwnd);
        void ApplyPropertiesToItem(IItem item);
        void ApplyPropertiesToItems(IntPtr items);
        void RenameItem(IItem item,[MarshalAs(UnmanagedType.LPWStr)] string name,ISink? sink);
        void RenameItems(IntPtr items,[MarshalAs(UnmanagedType.LPWStr)] string name);
        void MoveItem(IItem item,IItem dir,[MarshalAs(UnmanagedType.LPWStr)] string? name,ISink? sink);
        void MoveItems(IntPtr items,IItem dir);
        void CopyItem(IItem item,IItem dir,[MarshalAs(UnmanagedType.LPWStr)] string? name,ISink? sink);
        void CopyItems(IntPtr items,IItem dir);
        void DeleteItem(IItem item,ISink sink);
        void DeleteItems(IntPtr items);
        void NewItem(IItem parent,uint attributes,[MarshalAs(UnmanagedType.LPWStr)] string name,[MarshalAs(UnmanagedType.LPWStr)] string template,ISink? sink);
        void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }
    [ComVisible(true),Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int hr);
        [PreserveSig] int PreRenameItem(uint flags,IntPtr item,IntPtr text);
        [PreserveSig] int PostRenameItem(uint flags,IntPtr item,IntPtr text,int result,IntPtr updated);
        [PreserveSig] int PreMoveItem(uint flags,IntPtr item,IntPtr target,IntPtr name);
        [PreserveSig] int PostMoveItem(uint flags,IntPtr item,IntPtr target,IntPtr name,int result,IntPtr updated);
        [PreserveSig] int PreCopyItem(uint flags,IntPtr item,IntPtr target,IntPtr name);
        [PreserveSig] int PostCopyItem(uint flags,IntPtr item,IntPtr target,IntPtr name,int result,IntPtr updated);
        [PreserveSig] int PreDeleteItem(uint flags,IItem item);
        [PreserveSig] int PostDeleteItem(uint flags,IntPtr source,int result,IItem? recycled);
        [PreserveSig] int PreNewItem(uint flags,IntPtr folder,IntPtr file);
        [PreserveSig] int PostNewItem(uint flags,IntPtr folder,IntPtr file,IntPtr template,uint attributes,int result,IntPtr created);
        [PreserveSig] int UpdateProgress(uint total,uint done);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }
    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    sealed class Receipt:ISink
    {
        public string Path="";
        public IItem? Item;
        public int Result;
        public bool Verified;
        const int Stop=unchecked((int)0x800704C7);
        public int PreDeleteItem(uint flags,IItem item)
        {
            try{
                if(Verified||(flags&0x80)==0)return Stop;
                item.GetDisplayName(0x80058000,out string file); // SIGDN_FILESYSPATH
                if(!string.Equals(file,Path,StringComparison.OrdinalIgnoreCase)||!File.Exists(file))return Stop;
                Verified=true;return 0;
            }catch{return Stop;}
        }
        public int PostDeleteItem(uint flags,IntPtr source,int result,IItem? recycled)
        {Result=result;Item=recycled;return 0;}
        public int StartOperations()=>0;
        public int FinishOperations(int hr)=>0;
        public int PreRenameItem(uint f,IntPtr a,IntPtr b)=>Stop;
        public int PostRenameItem(uint f,IntPtr a,IntPtr b,int h,IntPtr c)=>0;
        public int PreMoveItem(uint f,IntPtr a,IntPtr b,IntPtr c)=>Stop;
        public int PostMoveItem(uint f,IntPtr a,IntPtr b,IntPtr c,int h,IntPtr d)=>0;
        public int PreCopyItem(uint f,IntPtr a,IntPtr b,IntPtr c)=>Stop;
        public int PostCopyItem(uint f,IntPtr a,IntPtr b,IntPtr c,int h,IntPtr d)=>0;
        public int PreNewItem(uint f,IntPtr a,IntPtr b)=>Stop;
        public int PostNewItem(uint f,IntPtr a,IntPtr b,IntPtr c,uint q,int h,IntPtr d)=>0;
        public int UpdateProgress(uint total,uint done)=>0;
        public int ResetTimer()=>0;
        public int PauseTimer()=>0;
        public int ResumeTimer()=>0;
    }
    static IOperations Create()=> (IOperations)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09"),true)!)!;
    static IItem Resolve(string file){
        var iid=typeof(IItem).GUID;
        SHCreateItemFromParsingName(file,IntPtr.Zero,ref iid,out var item);return item;
    }
    const uint Quiet=0x614u|0x00100000u; // No progress/error UI and abort on any error.
    const uint RecycleOnly=0x80000u;
    readonly string file;
    IItem? stored;
    ShellRecycle(string path,IItem item){file=path;stored=item;}
    internal static ShellRecycle Move(string filename)
    {
        string path=Path.GetFullPath(filename);
        if(!File.Exists(path)||Directory.Exists(path))throw new FileNotFoundException("未找到文件。");
        var operation=Create();
        try{
            var item=Resolve(path);
            try{
                var receipt=new Receipt{Path=path};
                operation.SetOperationFlags(Quiet|RecycleOnly|0x40u);
                operation.DeleteItem(item,receipt);
                operation.PerformOperations();
                operation.GetAnyOperationsAborted(out var aborted);
                if(receipt.Result<0)Marshal.ThrowExceptionForHR(receipt.Result);
                if(aborted||!receipt.Verified||receipt.Item==null||File.Exists(path))
                    throw new IOException("此位置未能完成回收，请检查文件和回收站。");
                return new ShellRecycle(path,receipt.Item);
            }finally{Marshal.ReleaseComObject(item);}
        }finally{Marshal.ReleaseComObject(operation);}
    }
    internal void RestoreSample()
    {
        if(!App.Testing||stored==null||File.Exists(file)||Directory.Exists(file)||!Path.GetFileName(file).StartsWith("PrismSnap-Probe-",StringComparison.Ordinal))
            throw new InvalidOperationException("拒绝还原测试文件。");
        var operation=Create();
        try{
            var target=Resolve(Path.GetDirectoryName(file)!);
            try{
                operation.SetOperationFlags(Quiet|0x8); // never overwrite a collision
                operation.MoveItem(stored,target,Path.GetFileName(file),null);
                operation.PerformOperations();
                operation.GetAnyOperationsAborted(out var aborted);
                if(aborted||!File.Exists(file))throw new IOException("测试样本恢复失败。");
            }finally{Marshal.ReleaseComObject(target);}
        }finally{Marshal.ReleaseComObject(operation);}
    }
    public void Dispose(){if(stored!=null){Marshal.ReleaseComObject(stored);stored=null;}}
}

internal sealed partial class Desk
{
    ShellRecycle MoveToBin(string path)
    {
        try{return ShellRecycle.Move(path);}
        finally{if(!File.Exists(path))DetachFile(path);}
    }
}
