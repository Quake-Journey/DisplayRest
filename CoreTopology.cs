using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;

namespace DisplayRest;

internal sealed record CoreThread(int Index, int Core, byte Efficiency, uint? Apic);
internal sealed record ProcessorCore(int Index, int[] Threads, ulong Mask);

internal sealed class CoreTopology
{
    internal readonly string Signature;
    internal readonly ProcessorCore[] Cores;
    internal readonly ulong All;
    internal readonly Dictionary<uint, int> ApicToCore = new();

    internal CoreTopology(IEnumerable<CoreThread> source)
    {
        var threads = source.OrderBy(t => t.Index).ToArray();
        if (threads.Length == 0 || threads.Any(t => t.Index is < 0 or >= 64) ||
            threads.Select(t => t.Index).Distinct().Count() != threads.Length)
            throw new RestUnavailableException("CoreUnsupported");
        Cores = threads.GroupBy(t => t.Core).Select(g => new ProcessorCore(g.Key, g.Select(t => t.Index).ToArray(),
            g.Aggregate(0UL, (mask, t) => mask | (1UL << t.Index)))).ToArray();
        All = Cores.Aggregate(0UL, (mask, c) => mask | c.Mask);
        foreach (var group in threads.Where(t => t.Apic.HasValue).GroupBy(t => t.Apic!.Value))
            if (group.Count() == 1) ApicToCore.Add(group.Key, group.First().Core);
        Signature = string.Join(";", threads.Select(t => $"{t.Index}:{t.Core}:{t.Efficiency}:{t.Apic:X}"));
    }

    internal bool ValidSelection(ulong mask) => mask != 0 && mask != All && (mask & ~All) == 0 &&
        Array.TrueForAll(Cores, c => (c.Mask & mask) == 0 || (c.Mask & mask) == c.Mask);

    internal static unsafe CoreTopology Read()
    {
        if (GetActiveProcessorGroupCount() != 1)
            throw new RestUnavailableException("CoreUnsupported");
        GetSystemCpuSetInformation(null, 0, out uint size, 0, 0);
        var buffer = new byte[size];
        var threads = new List<CoreThread>();
        fixed (byte* start = buffer)
        {
            if (!GetSystemCpuSetInformation(start, size, out size, 0, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            for (int offset = 0; offset < size;)
            {
                byte* p = start + offset;
                int length = *(int*)p;
                if (length < 20 || length > size - offset) throw new RestUnavailableException("CoreUnsupported");
                if (*(int*)(p + 4) == 0)
                {
                    if (*(ushort*)(p + 12) != 0 || p[14] >= 64) throw new RestUnavailableException("CoreUnsupported");
                    threads.Add(new(p[14], p[15], p[18], ReadApic(p[14])));
                }
                offset += length;
            }
        }
        return new(threads);
    }

    private static uint? ReadApic(byte index)
    {
        if (!X86Base.IsSupported) return null;
        var thread = GetCurrentThread();
        nuint previous = SetThreadAffinityMask(thread, (nuint)(1UL << index));
        if (previous == 0) return null;
        try
        {
            if (GetCurrentProcessorNumber() != index) return null;
            int max = X86Base.CpuId(0, 0).Eax;
            foreach (int leaf in (ReadOnlySpan<int>)[0x1F, 0x0B])
            {
                if (max < leaf) continue;
                var ids = X86Base.CpuId(leaf, 0);
                if ((ids.Ebx & 65535) != 0) return (uint)ids.Edx;
            }
            if ((uint)X86Base.CpuId(unchecked((int)0x80000000), 0).Eax >= 0x8000001E &&
                (X86Base.CpuId(unchecked((int)0x80000001), 0).Ecx & (1 << 22)) != 0)
                return (uint)X86Base.CpuId(unchecked((int)0x8000001E), 0).Eax;
            var legacy = X86Base.CpuId(1, 0);
            return (legacy.Edx & (1 << 9)) != 0 ? (uint)legacy.Ebx >> 24 : null;
        }
        finally
        {
            if (SetThreadAffinityMask(thread, previous) == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    [DllImport("kernel32.dll")] private static extern ushort GetActiveProcessorGroupCount();
    [DllImport("kernel32.dll")] private static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessorNumber();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nuint SetThreadAffinityMask(nint thread, nuint mask);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern unsafe bool GetSystemCpuSetInformation(byte* info, uint bytes, out uint required, nint process, uint flags);
}
