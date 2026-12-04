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
    [StructLayout(LayoutKind.Sequential)]
    private struct Preferred
    {
        internal Header Header;
        internal uint Width, Height;
        internal ulong PixelRate;
        internal uint HNum, HDen, VNum, VDen, ActiveW, ActiveH, TotalW, TotalH, Standard, Scan;
    }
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

    internal static bool Ready(DualDisplay.Device display, int wanted, bool correct, ref bool timingSet)
    {
        var target = display.Path.Target;
        var pref = new Preferred { Header = new() { Type = 3, Size = (uint)sizeof(Preferred), Adapter = target.Adapter, Id = target.Id } };
        if (DisplayConfigGetDeviceInfo(&pref) != 0 || pref.Width == 0 || pref.Height == 0) return false;
        double hz = display.Gx39 ? (wanted >> 8 == 0x21 ? 330 : 165) : Rate(pref.VNum, pref.VDen);
        if (hz <= 1) return false;
        var active = new Mode { Size = (ushort)sizeof(Mode) };
        if (!EnumDisplaySettingsW(display.Source, -1, ref active)) return false;
        double actual = Rate(target.RefreshNumerator, target.RefreshDenominator);
        if (actual == 0 && display.UniqueSource) actual = active.Hz;
        if (Math.Abs(actual - hz) <= 1 && (!display.UniqueSource || (active.Width == pref.Width && active.Height == pref.Height))) return true;
        if (!correct || timingSet || !display.UniqueSource) return false;
        var mode = new Mode { Size = (ushort)sizeof(Mode) };
        for (int i = 0; EnumDisplaySettingsW(display.Source, i, ref mode); i++)
        {
            if (mode.Width != pref.Width || mode.Height != pref.Height || Math.Abs(mode.Hz - hz) > 1 || mode.Bits != active.Bits) continue;
            mode.Fields = 0x80000 | 0x100000 | 0x400000; // width, height, refresh only
            if (ChangeDisplaySettingsExW(display.Source, ref mode, 0, 2, 0) == 0)
            {
                timingSet = ChangeDisplaySettingsExW(display.Source, ref mode, 0, 0, 0) == 0;
                break;
            }
        }
        return false;
    }
    private static double Rate(uint num, uint den) => den == 0 ? 0 : (double)num / den;
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool EnumDisplaySettingsW(string device, int index, ref Mode mode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int ChangeDisplaySettingsExW(string device, ref Mode mode, nint hwnd, uint flags, nint param);
}
