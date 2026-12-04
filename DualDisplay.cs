using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using static DisplayRest.DisplayOutput;

namespace DisplayRest;

// LG Dual Mode is a mailbox on VCP B1. Queries select a reply and advance its read cursor.
internal static unsafe class DualDisplay
{
    internal sealed record Device(string Key, string Name, bool Primary, bool Lg, ushort Product, string Source,
        bool UniqueSource, PathInfo Path, NvidiaDdc.Port? Port)
    {
        internal bool Gx39 => Lg && Product is (>= 30817 and <= 30819) or (>= 30824 and <= 30832);
        internal bool Active => (Path.Flags & 1) != 0;
    }
    internal sealed record State(int Current, int[] Modes);

    [StructLayout(LayoutKind.Sequential)]
    private struct SourceName { internal Header Header; internal fixed char Name[32]; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeDevice
    {
        internal uint Size;
        internal fixed char Name[32], Description[128];
        internal uint Flags;
        internal fixed char Id[128], Registry[128];
    }

    internal static Device[] Devices()
    {
        var result = new List<Device>();
        var paths = DisplayOutput.Read().Select(m => m.Routes[0]).ToArray();
        var ports = NvidiaDdc.Ports();
        string primary = PrimarySource();
        foreach (var path in paths)
        {
            var t = path.Target;
            var target = new TargetName { Header = new() { Type = 2, Size = (uint)sizeof(TargetName), Adapter = t.Adapter, Id = t.Id } };
            if (DisplayConfigGetDeviceInfo(&target) != 0) continue;
            var source = new SourceName { Header = new() { Type = 1, Size = (uint)sizeof(SourceName), Adapter = path.Source.Adapter, Id = path.Source.Id } };
            bool active = (path.Flags & 1) != 0;
            string gdi = active && DisplayConfigGetDeviceInfo(&source) == 0 ? new(source.Name) : "";
            string name = new(target.FriendlyName), devicePath = new(target.DevicePath);
            bool lg = devicePath.Contains("#GSM", StringComparison.OrdinalIgnoreCase);
            bool unique = active && paths.Count(p => (p.Flags & 1) != 0 && p.Source.Adapter.Equals(path.Source.Adapter) && p.Source.Id == path.Source.Id) == 1;
            var port = NvidiaDdc.Match(ports, t.Adapter, target.EdidManufacturer, target.EdidProduct, gdi, unique);
            string key = AdapterKey(t) + (port != null ? $"/nv/{port.Mask:X8}" : $"/output/{t.Technology}/{target.Connector}/{t.Id}");
            result.Add(new(key, name.Length == 0 ? UiText.Get("UnnamedDisplay", t.Id) : name,
                active && gdi.Length > 0 && gdi == primary && (unique || FirstPhysicalPath(gdi, devicePath)), lg, target.EdidProduct, gdi, unique, path, port));
        }
        return result.OrderByDescending(m => m.Primary).ThenBy(m => m.Name).ToArray();
    }

    private static string PrimarySource()
    {
        var d = new NativeDevice { Size = (uint)sizeof(NativeDevice) };
        for (uint i = 0; EnumDisplayDevices(null, i, ref d, 0); i++)
            if ((d.Flags & 4) != 0) return new string(d.Name);
        return "";
    }

    private static bool FirstPhysicalPath(string source, string path)
    {
        var d = new NativeDevice { Size = (uint)sizeof(NativeDevice) };
        return EnumDisplayDevices(source, 0, ref d, 1) && Keys.Equals(new string(d.Id), path);
    }

    internal static Device Find(string key) => Devices().FirstOrDefault(d => Keys.Equals(d.Key, key))
        ?? throw new RestUnavailableException("LaunchDisconnected");

    internal static State ReadCatalog(Device device)
    {
        // After re-enumeration a panel can already confirm the new format and clock while a DDC
        // table read still fails. A failed GET may advance the cursor. Restart from its selector.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                var current = attempt == 0 ? device : Find(device.Key);
                return WithChannel(current, channel => channel.Catalog());
            }
            catch (RestUnavailableException e) when (attempt < 4 && e.Key is "LaunchNoReply" or "LaunchDisconnected")
            {
                Thread.Sleep(350 * (attempt + 1));
            }
        }
    }

    // Both the editor and profile workers share this lock. Another reader must not advance the reply cursor.
    internal static T WithChannel<T>(Device device, Func<Channel, T> action)
    {
        if (!device.Active) throw new RestUnavailableException("LaunchInactive");
        // B1 is vendor-defined. Only send selector words on the identified Dual Mode hardware family.
        if (!device.Gx39) throw new RestUnavailableException("LaunchUnsupported");
        using var mutex = LaunchProfile.MutexFor("ddc", device.Key);
        if (!LaunchProfile.Acquire(mutex, 5000)) throw new RestUnavailableException("LaunchDdcBusy");
        try { using var channel = new Channel(device); return action(channel); }
        finally { mutex.ReleaseMutex(); }
    }

    internal sealed class Channel : IDisposable
    {
        private readonly NvidiaDdc.Port? _port;
        private nint _handle;
        internal Channel(Device d)
        {
            _port = d.Port;
            if (_port == null && d.UniqueSource) _handle = PhysicalHandle(d.Source);
            if (_port == null && _handle == 0) throw new RestUnavailableException("LaunchUnsupported");
        }

        private int Read()
        {
            if (_port != null) return _port.Read();
            if (GetVCPFeatureAndVCPFeatureReply(_handle, 0xB1, 0, out uint current, out _) && current <= ushort.MaxValue) return (int)current;
            throw new RestUnavailableException("LaunchNoReply");
        }
        internal void Write(int word)
        {
            if (_port != null) _port.Write(word);
            else if (!SetVCPFeature(_handle, 0xB1, (uint)word)) throw new RestUnavailableException("LaunchNoReply");
        }
        internal int Current()
        {
            Write(0x20FF);
            Thread.Sleep(150);
            int current = Read();
            if (!LaunchProfile.ModeValid(current)) throw new RestUnavailableException("LaunchNoReply");
            return current;
        }
        internal State Catalog()
        {
            // Validate the current-format response before reading either option bank.
            int current = Current();
            var result = new List<int>();
            foreach (int bank in new[] { 1, 2 })
            {
                Write(bank << 8 | 255);
                Thread.Sleep(150);
                int header = Read(), count = header & 255;
                if (header >> 8 != bank || count > 32) throw new RestUnavailableException("LaunchNoReply");
                for (int i = 0; i < count; i++)
                {
                    Thread.Sleep(150);
                    int row = Read();
                    if (row >> 8 != i) throw new RestUnavailableException("LaunchNoReply");
                    for (int bit = 0; bit < 8; bit++)
                        if ((row & (1 << bit)) != 0) result.Add((0x20 + bank) << 8 | (i * 8 + bit));
                }
            }
            if (!result.Contains(current)) throw new RestUnavailableException("LaunchNoReply");
            return new(current, result.ToArray());
        }
        public void Dispose() { if (_handle != 0) { DestroyPhysicalMonitor(_handle); _handle = 0; } }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { internal uint Size; internal WindowsNative.Rect Bounds, Work; internal uint Flags; internal fixed char Name[32]; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Physical { internal nint Handle; internal fixed char Name[128]; }
    private delegate bool EnumProc(nint monitor, nint dc, nint rect, nint context);
    private static nint PhysicalHandle(string source)
    {
        nint selected = 0;
        EnumDisplayMonitors(0, 0, (m, _, _, _) =>
        {
            var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
            if (GetMonitorInfoW(m, ref info) && Keys.Equals(source, new string(info.Name)) &&
                GetNumberOfPhysicalMonitorsFromHMONITOR(m, out uint n) && n == 1 &&
                GetPhysicalMonitorsFromHMONITOR(m, 1, out var physical)) selected = physical.Handle;
            return selected == 0;
        }, 0);
        return selected;
    }
    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string? device, uint index, ref NativeDevice data, uint flags);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, EnumProc callback, nint context);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("dxva2.dll")] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint monitor, out uint count);
    [DllImport("dxva2.dll")] private static extern bool GetPhysicalMonitorsFromHMONITOR(nint monitor, uint count, out Physical physical);
    [DllImport("dxva2.dll")] private static extern bool DestroyPhysicalMonitor(nint monitor);
    [DllImport("dxva2.dll")] private static extern bool GetVCPFeatureAndVCPFeatureReply(nint monitor, byte feature, nint type, out uint current, out uint max);
    [DllImport("dxva2.dll")] private static extern bool SetVCPFeature(nint monitor, byte feature, uint value);
}
