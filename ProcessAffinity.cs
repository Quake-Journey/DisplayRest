using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DisplayRest;

internal static unsafe class ProcessAffinity
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        internal uint Size, Usage, Pid;
        internal nuint Heap;
        internal uint Module, Threads, Parent;
        internal int Priority;
        internal uint Flags;
        internal fixed char Name[260];
    }

    internal delegate void VisitProcess(int pid, ReadOnlySpan<char> name);

    internal static void Enumerate(VisitProcess visit)
    {
        using var snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        var entry = new Entry { Size = (uint)sizeof(Entry) };
        bool more = Process32FirstW(snapshot, &entry);
        while (more)
        {
            var name = new ReadOnlySpan<char>(entry.Name, 260);
            int end = name.IndexOf('\0');
            visit((int)entry.Pid, end < 0 ? name : name[..end]);
            more = Process32NextW(snapshot, &entry);
        }
        int error = Marshal.GetLastWin32Error();
        if (error != 18) throw new Win32Exception(error); // ERROR_NO_MORE_FILES
    }

    internal static SafeProcessHandle Open(int pid, bool writable) =>
        OpenProcess(0x1000u | (writable ? 0x0200u : 0u), false, pid);

    internal static string ImagePath(SafeProcessHandle process)
    {
        var buffer = new char[512];
        while (true)
        {
            int chars = buffer.Length;
            fixed (char* p = buffer)
                if (QueryFullProcessImageNameW(process, 0, p, ref chars)) return new string(p, 0, chars);
            int error = Marshal.GetLastWin32Error();
            if (error != 122 || buffer.Length >= 32768) throw new Win32Exception(error);
            buffer = new char[buffer.Length * 2];
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool Process32FirstW(SafeFileHandle h, Entry* entry);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool Process32NextW(SafeFileHandle h, Entry* entry);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeProcessHandle OpenProcess(uint rights, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool QueryFullProcessImageNameW(SafeProcessHandle h, uint flags, char* s, ref int len);
    [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool ProcessIdToSessionId(int pid, out uint session);
    [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool GetProcessTimes(SafeProcessHandle h, out long start, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool IsProcessCritical(SafeProcessHandle h, out bool critical);
    [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool GetProcessAffinityMask(SafeProcessHandle h, out nuint mask, out nuint system);
    [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool SetProcessAffinityMask(SafeProcessHandle h, nuint mask);
}
