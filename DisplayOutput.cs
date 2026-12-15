using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;

namespace DisplayRest;

internal static unsafe class DisplayOutput
{
    internal sealed record Monitor(string Key, string Name, bool Active, PathInfo[] Routes)
    {
        internal string Selector => "display=" + Convert.ToHexStringLower(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Key.ToUpperInvariant())).AsSpan(0, 8));
    }
    internal static readonly StringComparer Keys = StringComparer.OrdinalIgnoreCase;
    private const uint Active = 1;

    internal static PathInfo[] ActivePaths() => ReadPaths(2); // QDC_ONLY_ACTIVE_PATHS

    internal static Monitor[] Read()
    {
        var result = new List<Monitor>();
        var paths = ReadPaths(1); // QDC_ALL_PATHS includes currently unused connections.
        foreach (var group in paths.Where(p => p.Target.Available != 0)
            .GroupBy(p => (p.Target.Adapter.Low, p.Target.Adapter.High, p.Target.Id)))
        {
            var routes = group.OrderByDescending(p => (p.Flags & Active) != 0).ToArray();
            var target = routes[0].Target;
            var packet = new TargetName { Header = new Header { Type = 2, Size = (uint)sizeof(TargetName),
                Adapter = target.Adapter, Id = target.Id } };
            int status = DisplayConfigGetDeviceInfo(&packet);
            string key = status == 0 && packet.DevicePath[0] != '\0' ? new string(packet.DevicePath) :
                PortKey(target);
            string name = status == 0 && packet.FriendlyName[0] != '\0' ? new string(packet.FriendlyName) :
                UiText.Get("UnnamedDisplay", target.Id);
            result.Add(new(key, name, (routes[0].Flags & Active) != 0, routes));
        }
        return result.OrderBy(m => m.Name, Keys).ThenBy(m => m.Key, Keys).ToArray();
    }

    internal static bool Select(string? key)
    {
        var monitors = Read();
        int index;
        if (key == null)
        {
            if (monitors.Length < 2)
                throw new RestUnavailableException("NeedTwoDisplays");
            index = monitors.Count(m => m.Active) == 1
                ? (Array.FindIndex(monitors, m => m.Active) + 1) % monitors.Length : 0;
        }
        else
        {
            index = key.StartsWith("display=", StringComparison.Ordinal)
                ? Array.FindIndex(monitors, m => Keys.Equals(m.Selector, key))
                : Array.FindIndex(monitors, m => Keys.Equals(m.Key, key));
            if (index < 0)
                throw new RestUnavailableException("OutputDisconnected");
        }
        var monitor = monitors[index];
        if (monitor.Active && monitors.Count(m => m.Active) == 1)
            return false;

        const uint apply = 0x80, storedTopology = 0x10, supplied = 0x20, allowChanges = 0x400, save = 0x200;
        int status = 0;
        foreach (var route in monitor.Routes)
        {
            var path = route;
            path.Flags = Active;
            path.Source.ModeIndex = path.Target.ModeIndex = uint.MaxValue;
            // Prefer a previously saved resolution/refresh rate for this single-monitor topology.
            status = SetDisplayConfig(1, &path, 0, 0, apply | storedTopology);
            if (status == 0)
                return true;
            path.Target.RefreshNumerator = path.Target.RefreshDenominator = path.Target.Scanline = 0;
            path.Target.Rotation = 1; // identity
            path.Target.Scaling = 128; // preferred
            status = SetDisplayConfig(1, &path, 0, 0, apply | supplied | allowChanges | save);
            if (status == 0)
                return true;
        }
        throw new Win32Exception(status);
    }

    internal static string AdapterKey(TargetInfo target)
    {
        var adapter = new AdapterName { Header = new Header { Type = 4, Size = (uint)sizeof(AdapterName),
            Adapter = target.Adapter } };
        if (DisplayConfigGetDeviceInfo(&adapter) == 0 && adapter.DevicePath[0] != '\0')
            return $"port:{new string(adapter.DevicePath)}";
        return $"session:{target.Adapter.High:X8}{target.Adapter.Low:X8}";
    }

    private static string PortKey(TargetInfo target) => $"{AdapterKey(target)}:{target.Id}";

    internal sealed class Snapshot
    {
        private readonly PathInfo[] _paths;
        private readonly ModeInfo[] _modes;

        internal Snapshot() => _paths = ReadPaths(2, out _modes);

        internal void Restore()
        {
            const uint apply = 0x80, supplied = 0x20, save = 0x200;
            int status;
            fixed (PathInfo* paths = _paths)
            fixed (ModeInfo* modes = _modes)
                status = SetDisplayConfig((uint)_paths.Length, paths, (uint)_modes.Length, (nint)modes, apply | supplied | save);
            if (status != 0) throw new Win32Exception(status);
        }
    }

    private static PathInfo[] ReadPaths(uint flags) => ReadPaths(flags, out _);

    private static PathInfo[] ReadPaths(uint flags, out ModeInfo[] snapshot)
    {
        const int insufficientBuffer = 122;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            int status = GetDisplayConfigBufferSizes(flags, out uint paths, out uint modes);
            if (status != 0)
                throw new Win32Exception(status);
            var pathInfo = new PathInfo[paths];
            var modeInfo = new ModeInfo[modes];
            fixed (PathInfo* p = pathInfo)
            fixed (ModeInfo* m = modeInfo)
                status = QueryDisplayConfig(flags, ref paths, p, ref modes, m, null);
            if (status == insufficientBuffer)
                continue;
            if (status != 0)
                throw new Win32Exception(status);
            Array.Resize(ref pathInfo, (int)paths);
            Array.Resize(ref modeInfo, (int)modes);
            snapshot = modeInfo;
            return pathInfo;
        }
        throw new Win32Exception(insufficientBuffer);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AdapterId { internal uint Low; internal int High; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Header { internal int Type; internal uint Size; internal AdapterId Adapter; internal uint Id; }
    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterName { internal Header Header; internal fixed char DevicePath[128]; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct TargetName
    {
        internal Header Header;
        internal uint Flags, Technology;
        internal ushort EdidManufacturer, EdidProduct;
        internal uint Connector;
        internal fixed char FriendlyName[64];
        internal fixed char DevicePath[128];
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct SourceInfo { internal AdapterId Adapter; internal uint Id, ModeIndex, Status; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct TargetInfo
    {
        internal AdapterId Adapter;
        internal uint Id, ModeIndex, Technology, Rotation, Scaling, RefreshNumerator, RefreshDenominator, Scanline, Available, Status;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct PathInfo { internal SourceInfo Source; internal TargetInfo Target; internal uint Flags; }
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct ModeInfo { internal ulong Alignment; }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint paths, PathInfo* pathInfo, ref uint modes, ModeInfo* modeInfo, uint* topology);

    [DllImport("user32.dll")]
    private static extern int SetDisplayConfig(uint paths, PathInfo* pathArray, uint modes, nint modeArray, uint flags);
    [DllImport("user32.dll")]
    internal static extern int DisplayConfigGetDeviceInfo(void* packet);
}
