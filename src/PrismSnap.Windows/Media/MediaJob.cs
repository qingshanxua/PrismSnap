using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PrismSnap;

// Keep recorder processes tied to the host, including unexpected application exits.
internal static class MediaJob
{
    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW")]
    private static extern SafeFileHandle CreateJobObject(IntPtr attributes, IntPtr name);
    [DllImport("kernel32.dll")]
    private static extern bool SetInformationJobObject(SafeFileHandle handle, int kind, IntPtr limits, uint size);
    [DllImport("kernel32.dll")]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);
    private static readonly SafeFileHandle? Job = Create();
    static SafeFileHandle? Create()
    {
        var handle = CreateJobObject(IntPtr.Zero, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, BasicLimitInformation.LimitFlags = KILL_ON_JOB_CLOSE.
        var data = new byte[IntPtr.Size == 8 ? 144 : 112];
        var memory = Marshal.AllocHGlobal(data.Length);
        try
        {
            Marshal.Copy(data, 0, memory, data.Length);
            Marshal.WriteInt32(memory, 16, 0x2000);
            if (SetInformationJobObject(handle, 9, memory, (uint)data.Length)) return handle;
            handle.Dispose(); return null;
        }
        finally { Marshal.FreeHGlobal(memory); }
    }
    internal static void Attach(Process p)
    {
        if (Job != null) try { AssignProcessToJobObject(Job, p.Handle); } catch (InvalidOperationException) { }
    }
}
