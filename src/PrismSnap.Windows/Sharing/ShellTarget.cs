using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace PrismSnap;

// Select a single shell item by its absolute ID, without parsing command-line punctuation.
// https://learn.microsoft.com/windows/win32/api/shlobj_core/nf-shlobj_core-shopenfolderandselectitems
// https://learn.microsoft.com/windows/win32/api/shlobj_core/nf-shlobj_core-shparsedisplayname
// https://learn.microsoft.com/windows/win32/api/shobjidl_core/nf-shobjidl_core-shgetnamefromidlist
internal static class ShellTarget
{
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SHParseDisplayName(string path,IntPtr bind,out IntPtr pidl,uint wanted,out uint attributes);
    [DllImport("shell32.dll",ExactSpelling=true)]
    static extern int SHGetNameFromIDList(IntPtr pidl,uint how,out IntPtr name);
    [DllImport("shell32.dll",ExactSpelling=true)]
    static extern int SHOpenFolderAndSelectItems(IntPtr pidl,uint count,IntPtr children,uint flags);
    static string Resolve(string path,bool file,bool select)
    {
        string full=Path.GetFullPath(path);
        if(file){
            if(!File.Exists(full))throw new FileNotFoundException("文件不存在。",full);
        }else if(!Directory.Exists(full))throw new DirectoryNotFoundException("目标目录不存在。");
        IntPtr pidl=IntPtr.Zero,name=IntPtr.Zero;
        try{
            Marshal.ThrowExceptionForHR(SHParseDisplayName(full,IntPtr.Zero,out pidl,0,out _));
            if(pidl==IntPtr.Zero)throw new IOException("找不到指定的位置。");
            Marshal.ThrowExceptionForHR(SHGetNameFromIDList(pidl,0x80058000,out name)); // SIGDN_FILESYSPATH
            string actual=Marshal.PtrToStringUni(name)??throw new IOException("找不到指定的位置。");
            if(!(file?File.Exists(actual):Directory.Exists(actual)))throw new IOException("找不到指定的位置。");
            if(file&&select)Marshal.ThrowExceptionForHR(SHOpenFolderAndSelectItems(pidl,0,IntPtr.Zero,0));
            if(!file&&Path.EndsInDirectorySeparator(full)&&!Path.EndsInDirectorySeparator(actual))actual+=Path.DirectorySeparatorChar;
            return actual;
        }finally{
            if(name!=IntPtr.Zero)Marshal.FreeCoTaskMem(name);
            if(pidl!=IntPtr.Zero)Marshal.FreeCoTaskMem(pidl);
        }
    }
    internal static void Reveal(string file,Action<string>? observe=null)
    {
        var resolved=Resolve(file,true,observe==null);
        observe?.Invoke(resolved);
    }
    internal static ProcessStartInfo Folder(string path)=>new(Resolve(path,false,false)){UseShellExecute=true};
}