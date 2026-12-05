using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using static DisplayRest.DisplayOutput;

namespace DisplayRest;

internal static unsafe class DisplayTiming
{
    internal readonly record struct DesktopState(ushort Product, string Source, DriverMode Mode, uint SignalRate, uint SignalDivisor);
    [StructLayout(LayoutKind.Explicit, Size = 220, CharSet = CharSet.Unicode)]
    private struct Mode
    {
        [FieldOffset(68)] internal ushort Size;
        [FieldOffset(72)] internal uint Fields;
        [FieldOffset(168)] internal uint Bits;
        [FieldOffset(172)] internal uint Width;
        [FieldOffset(176)] internal uint Height;
        [FieldOffset(180)] internal uint Flags;
        [FieldOffset(184)] internal uint Hz;
        internal readonly DriverMode Format => new(Width, Height, Hz, (Flags & 2) != 0);
    }

    private static Mode Current(DualDisplay.Device device)
    {
        if (!device.Active || device.Source.Length == 0) throw new RestUnavailableException("LaunchInactive");
        if (!device.UniqueSource) throw new RestUnavailableException("ModeCloned");
        var mode = new Mode { Size = (ushort)sizeof(Mode) };
        if (!EnumDisplaySettingsW(device.Source, -1, ref mode) || !mode.Format.Valid)
            throw new RestUnavailableException("ModeDriverUnavailable");
        return mode;
    }

    private static IEnumerable<Mode> Supported(string source, uint bits)
    {
        var mode = new Mode { Size = (ushort)Marshal.SizeOf<Mode>() };
        for (int i = 0; EnumDisplaySettingsW(source, i, ref mode); i++)
            if (mode.Bits == bits && mode.Format.Valid) yield return mode;
    }

    internal static FormatCatalog ReadCatalog(DualDisplay.Device device)
    {
        var current = Current(device);
        var modes = Supported(device.Source, current.Bits).Select(m => m.Format).Append(current.Format)
            .Distinct().OrderByDescending(m => m.Width).ThenByDescending(m => m.Height)
            .ThenBy(m => m.Interlaced).ThenByDescending(m => m.Hz).Select(m => new DisplayFormat(0, m)).ToArray();
        return new(new(0, current.Format), modes);
    }

    internal static void Apply(string key, DriverMode wanted, ref bool changed)
    {
        var device = DualDisplay.Find(key);
        var active = Current(device);
        if (active.Format == wanted) return;
        var mode = Supported(device.Source, active.Bits).FirstOrDefault(m => m.Format == wanted);
        if (mode.Format != wanted) throw new RestUnavailableException("LaunchUnavailable");
        mode.Fields = 0x80000 | 0x100000 | 0x200000 | 0x400000; // width, height, scan flags and refresh
        ChangeDriverMode(device.Source, ref mode, 2); // CDS_TEST
        // Check the route again after validation. The GDI name can be reassigned on a topology change.
        var route = DualDisplay.Find(key);
        if (!route.UniqueSource || !route.Active || !Keys.Equals(route.Source, device.Source))
            throw new RestUnavailableException("LaunchDisconnected");
        ChangeDriverMode(device.Source, ref mode, 0);
        changed = true;
        var timer = Stopwatch.StartNew();
        int steady = 0;
        while (timer.Elapsed < TimeSpan.FromSeconds(25))
        {
            try
            {
                if (Current(DualDisplay.Find(key)).Format == wanted)
                {
                    if (++steady == 2) return;
                }
                else steady = 0;
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or RestUnavailableException) { steady = 0; }
            Thread.Sleep(200);
        }
        throw new RestUnavailableException("LaunchTimeout");
    }

    private static void ChangeDriverMode(string source, ref Mode mode, uint flags)
    {
        if (ChangeDisplaySettingsExW(source, ref mode, 0, flags, 0) != 0)
            throw new RestUnavailableException(WindowsNative.IsInputDesktop() ? "ModeDriverRejected" : "ModeDesktopInactive");
    }

    internal static DesktopState? ReadDesktop(DualDisplay.Device display)
    {
        if (!display.Active || display.Source.Length == 0) return null;
        var active = new Mode { Size = (ushort)sizeof(Mode) };
        if (!EnumDisplaySettingsW(display.Source, -1, ref active) || !active.Format.Valid) return null;
        var target = display.Path.Target;
        return new(display.Product, display.Source, active.Format, target.RefreshNumerator, target.RefreshDenominator);
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool EnumDisplaySettingsW(string device, int index, ref Mode mode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int ChangeDisplaySettingsExW(string device, ref Mode mode, nint hwnd, uint flags, nint param);
}
