using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace DisplayRest;

// Attach the executable before its first instruction so that a short-lived launcher cannot escape observation.
internal sealed unsafe class ProfileProcess : IDisposable
{
    private nint _job, _process;
    internal ProfileProcess(string file)
    {
        _job = CreateJobObjectW(0, null);
        if (_job == 0) throw new Win32Exception();
        try
        {
            var start = new Startup { Size = (uint)sizeof(Startup) };
            fixed (char* command = ("\"" + file + "\"\0").ToCharArray())
            {
                if (!CreateProcessW(file, command, 0, 0, false, 4, 0, Path.GetDirectoryName(file), ref start, out var process))
                    throw new Win32Exception();
                _process = process.Handle;
                try
                {
                    if (!AssignProcessToJobObject(_job, _process) || ResumeThread(process.Thread) == uint.MaxValue)
                    {
                        var error = new Win32Exception();
                        TerminateProcess(_process, 1);
                        throw error;
                    }
                }
                finally { CloseHandle(process.Thread); }
            }
        }
        catch { Dispose(); throw; }
    }

    internal void Wait()
    {
        if (WaitForSingleObject(_process, uint.MaxValue) != 0) throw new Win32Exception();
        while (true)
        {
            if (!QueryInformationJobObject(_job, 1, out var info, (uint)sizeof(Accounting), 0)) throw new Win32Exception();
            if (info.Active == 0) return;
            Thread.Sleep(400);
        }
    }
    public void Dispose()
    {
        if (_process != 0) { CloseHandle(_process); _process = 0; }
        if (_job != 0) { CloseHandle(_job); _job = 0; }
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Startup
    {
        internal uint Size;
        internal nint Reserved, Desktop, Title;
        internal uint X, Y, W, H, XChars, YChars, Fill, Flags;
        internal ushort Show, ReservedSize;
        internal nint ReservedBytes, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Child { internal nint Handle, Thread; internal uint Id, ThreadId; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Accounting
    {
        internal long User, Kernel, PeriodUser, PeriodKernel;
        internal uint Faults, Total, Active, Terminated;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] private static extern nint CreateJobObjectW(nint attrs, string? name);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] private static extern bool CreateProcessW(string file, char* command, nint pa, nint ta, bool inherit, uint flags, nint env, string? dir, ref Startup start, out Child child);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint ResumeThread(nint thread);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint WaitForSingleObject(nint handle, uint timeout);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool QueryInformationJobObject(nint job, int type, out Accounting info, uint size, nint written);
    [DllImport("kernel32.dll")] private static extern bool TerminateProcess(nint process, uint code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
