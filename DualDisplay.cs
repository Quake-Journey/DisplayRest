using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.IO;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Threading;
using System.Text;
using static DisplayRest.DisplayOutput;

namespace DisplayRest;

// LG Dual Mode is a mailbox on VCP B1. Queries select a reply and advance its read cursor.
internal static unsafe class DualDisplay
{
    internal sealed record Device(string Key, string Name, bool Primary, bool Lg, ushort Product, string Source,
        bool UniqueSource, PathInfo Path, NvidiaDdc.Port? Port, string DevicePath = "", ushort Manufacturer = 0)
    {
        internal string? StoredId { get; init; }
        internal uint? WindowsSerial { get; init; }
        internal string WindowsIdentity
        {
            get
            {
                var parts = DevicePath.Split('#');
                if (Gx39 && parts.Length >= 3) parts[1] = "LG-39GX950B";
                return $"{ProfileStore.MachineKey}|{(parts.Length >= 3 ? string.Join("#", parts) : Key)}|{WindowsSerial:X8}".ToUpperInvariant();
            }
        }
        internal bool Gx39 => Lg && Product is (>= 30817 and <= 30819) or (>= 30824 and <= 30832);
        // LG Screen Hub names the 45GX950A family 45GT95UE. Each triplet is DP, HDMI, USB-C.
        // The EDID changes with the hardware bank, independently of Windows desktop timings.
        internal int Gx45Bank => Lg ? BankFor45Product(Product) : 0;
        internal static int BankFor45Product(ushort product) => product switch
        {
            >= 40605 and <= 40607 or >= 40616 and <= 40618 => 0x2200,
            >= 40608 and <= 40610 or >= 40613 and <= 40615 => 0x2100,
            _ => 0
        };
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
        return BindPorts(WindowsDevices());
    }

    internal static Device[] BindPorts(Device[] devices, Func<AdapterId, uint, bool>? include = null)
    {
        List<NvidiaDdc.Port>? ports = null;
        var result = new Device[devices.Length];
        for (int i = 0; i < devices.Length; i++)
        {
            var d = devices[i];
            var target = d.Path.Target;
            NvidiaDdc.Port? port = null;
            if (d.Key.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase) || d.Key.StartsWith("session:"))
            {
                if (d.UniqueSource) port = NvidiaDdc.SourcePort(d);
                if (port == null)
                {
                    ports ??= NvidiaDdc.Ports(include);
                    port = NvidiaDdc.Match(ports, target.Adapter, d.Manufacturer, d.Product, d.Source, d.UniqueSource);
                }
            }
            result[i] = port == null ? d : d with { Key = $"{AdapterKey(target)}/nv/{port.Mask:X8}", Port = port };
        }
        return result;
    }

    // This is the EDID Windows already stored when the monitor was installed.
    private static uint? StoredSerial(string devicePath)
    {
        var parts = devicePath.Split('#');
        if (parts.Length < 3) return null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\DISPLAY\" +
                parts[1] + "\\" + parts[2] + @"\Device Parameters");
            return key?.GetValue("EDID") is byte[] { Length: >= 16 } bytes ? BitConverter.ToUInt32(bytes, 12) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }

    // DisplayConfig describes Windows' connected endpoints without probing the monitor.
    internal static Device[] WindowsDevices()
    {
        var result = new List<Device>();
        var paths = DisplayOutput.Read().Select(m => m.Routes[0]).ToArray();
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
            string key = $"{AdapterKey(t)}/output/{t.Technology}/{target.Connector}/{t.Id}";
            var device = new Device(key, name.Length == 0 ? UiText.Get("UnnamedDisplay", t.Id) : name,
                active && gdi.Length > 0 && gdi == primary && (unique || FirstPhysicalPath(gdi, devicePath)), lg, target.EdidProduct, gdi, unique, path, null, devicePath, target.EdidManufacturer) { WindowsSerial = StoredSerial(devicePath) };
            result.Add(device.Gx45Bank == 0 ? device : device with
                { Key = key[..(key.LastIndexOf('/') + 1)] + "45gx950a" });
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

    internal static Device Find(string key) => MonitorModeCache.FindConnected(key)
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
        if (!device.Gx39 && device.Gx45Bank == 0) throw new RestUnavailableException("LaunchUnsupported");
        using var mutex = LaunchProfile.MutexFor("ddc", device.Key);
        if (!LaunchProfile.Acquire(mutex, 5000)) throw new RestUnavailableException("LaunchDdcBusy");
        try { using var channel = new Channel(device); return action(channel); }
        finally { mutex.ReleaseMutex(); }
    }

    internal sealed class Channel : IDisposable
    {
        private readonly NvidiaDdc.Port? _port;
        private readonly int _gx45Bank;
        private nint? _handle;
        internal Channel(Device d)
        {
            _gx45Bank = d.Gx45Bank;
            _port = d.Port;
            if (_port == null && MonitorModeCache.PortMask(d.Key) is uint mask)
                _port = NvidiaDdc.OpenOutput(d, mask) ?? throw new RestUnavailableException("LaunchDisconnected");
            if (_port == null && d.UniqueSource) _handle = PhysicalHandle(d);
            if (_port == null && !_handle.HasValue) throw new RestUnavailableException("LaunchUnsupported");
        }

        private int Read()
        {
            if (_port != null) return _port.Read();
            if (_handle is { } handle && GetVCPFeatureAndVCPFeatureReply(handle, 0xB1, 0, out uint current, out _) && current <= ushort.MaxValue) return (int)current;
            throw new RestUnavailableException("LaunchNoReply");
        }
        internal void Write(int word)
        {
            // The two publicly documented B1 commands for 45GX950A (ColorControl 10.4).
            if (_gx45Bank != 0 && word is not (0x2100 or 0x2200))
                throw new RestUnavailableException("LaunchUnsupported");
            if (_port != null) _port.Write(word);
            else if (_handle is not { } handle || !SetVCPFeature(handle, 0xB1, (uint)word)) throw new RestUnavailableException("LaunchNoReply");
        }
        internal int Current()
        {
            if (_gx45Bank != 0) return _gx45Bank;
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
        public void Dispose() { if (_handle is { } handle) { DestroyPhysicalMonitor(handle); _handle = null; } }
    }

    // Both Win32 structures contain WCHAR buffers. ANSI marshalling truncates the
    // GDI name at the first backslash, before the physical monitor can be opened.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo { internal uint Size; internal WindowsNative.Rect Bounds, Work; internal uint Flags; internal fixed char Name[32]; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Physical { internal nint Handle; internal fixed char Name[128]; }
    private delegate bool EnumProc(nint monitor, nint dc, nint rect, nint context);
    private static nint? PhysicalHandle(Device device, StringBuilder? report = null)
    {
        // The API's success flag determines ownership. A physical handle can be zero.
        nint? selected = null;
        bool matched = false;
        bool enumerated = EnumDisplayMonitors(0, 0, (m, _, _, _) =>
        {
            var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
            if (!GetMonitorInfoW(m, ref info))
            {
                report?.AppendLine($"  GetMonitorInfoW failed (Win32 {Marshal.GetLastWin32Error()}).");
                return true;
            }
            if (!Keys.Equals(device.Source, new string(info.Name))) return true;
            matched = true;
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(m, out uint n))
                report?.AppendLine($"  Physical monitor count failed (Win32 {Marshal.GetLastWin32Error()}).");
            else if (n != 1)
                report?.AppendLine($"  Expected one physical monitor for the selected source, found {n}.");
            else if (!GetPhysicalMonitorsFromHMONITOR(m, 1, out var physical))
                report?.AppendLine($"  Physical monitor open failed (Win32 {Marshal.GetLastWin32Error()}).");
            else
                selected = physical.Handle;
            return false;
        }, 0);
        if (!matched)
        {
            if (!enumerated) report?.AppendLine($"  EnumDisplayMonitors failed (Win32 {Marshal.GetLastWin32Error()}).");
            else report?.AppendLine("  No GDI monitor matched the selected Windows display source.");
        }
        if (selected is not { } handle) return null;

        // Windows can reuse a GDI name during hotplug. Check the current DisplayConfig
        // route after opening the handle, before sending anything over the cable.
        bool sameDevice = false;
        try
        {
            sameDevice = device.DevicePath.Length > 0 && WindowsDevices().Any(d =>
                d.Active && d.UniqueSource && Keys.Equals(d.Source, device.Source) &&
                Keys.Equals(d.DevicePath, device.DevicePath) && d.Product == device.Product &&
                d.Path.Target.Adapter.Equals(device.Path.Target.Adapter) && d.Path.Target.Id == device.Path.Target.Id);
            if (!sameDevice) report?.AppendLine("  Display route changed during lookup. Select the monitor again.");
            return sameDevice ? handle : null;
        }
        finally { if (!sameDevice) DestroyPhysicalMonitor(handle); }
    }

    internal static void ReadDdcInformation(Device device, StringBuilder report)
    {
        if (!device.Active || !device.UniqueSource)
            throw new RestUnavailableException(device.Active ? "ModeCloned" : "LaunchInactive");
        var port = device.Key.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase) ? NvidiaDdc.SourcePort(device) : null;
        if (port != null)
            device = device with { Key = $"{AdapterKey(device.Path.Target)}/nv/{port.Mask:X8}", Port = port };
        using var mutex = LaunchProfile.MutexFor("ddc", device.Key);
        if (!LaunchProfile.Acquire(mutex, 5000)) throw new RestUnavailableException("LaunchDdcBusy");
        try { ReadMonitorReply(device, report); }
        finally { mutex.ReleaseMutex(); }
    }

    private static void ReadMonitorReply(Device device, StringBuilder report)
    {
        var port = device.Port;
        if (PhysicalHandle(device, report) is not { } handle)
        {
            report.AppendLine("  Windows DDC/CI handle unavailable.");
            if (port != null)
            {
                try { report.AppendLine($"  MCCS version (VCP DF via NVAPI): 0x{port.Read(0xDF):X4}"); }
                catch (RestUnavailableException) { report.AppendLine("  VCP DF via NVAPI: no valid reply."); }
            }
        }
        else
        {
            try
            {
                report.AppendLine("  Windows DDC/CI handle opened.");
                if (GetVCPFeatureAndVCPFeatureReply(handle, 0xDF, 0, out uint version, out _))
                    report.AppendLine($"  MCCS version (VCP DF): 0x{version:X4}");
                else report.AppendLine($"  VCP DF: no reply (Win32 {Marshal.GetLastWin32Error()}).");
                if (GetCapabilitiesStringLength(handle, out uint length) && length is > 0 and <= 65536)
                {
                    var buffer = new byte[length];
                    fixed (byte* bytes = buffer)
                    {
                        if (CapabilitiesRequestAndCapabilitiesReply(handle, bytes, length))
                            report.AppendLine("  MCCS capabilities: " + Encoding.ASCII.GetString(buffer).TrimEnd('\0'));
                        else report.AppendLine($"  MCCS capabilities: no reply (Win32 {Marshal.GetLastWin32Error()}).");
                    }
                }
                else report.AppendLine("  MCCS capabilities length unavailable.");
            }
            finally { DestroyPhysicalMonitor(handle); }
        }
        if (!device.Gx39) return;
        using var channel = new Channel(device);
        var state = channel.Catalog();
        report.AppendLine($"  Dual Modes current (B1): 0x{state.Current:X4}  {LaunchProfile.Describe(state.Current, true)}");
        foreach (int code in state.Modes)
            report.AppendLine($"    0x{code:X4}  {LaunchProfile.Describe(code, true)}");
    }
    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string? device, uint index, ref NativeDevice data, uint flags);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EnumDisplayMonitors(nint dc, nint clip, EnumProc callback, nint context);
    [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint monitor, out uint count);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetPhysicalMonitorsFromHMONITOR(nint monitor, uint count, out Physical physical);
    [DllImport("dxva2.dll")] private static extern bool DestroyPhysicalMonitor(nint monitor);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetVCPFeatureAndVCPFeatureReply(nint monitor, byte feature, nint type, out uint current, out uint max);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetCapabilitiesStringLength(nint monitor, out uint length);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool CapabilitiesRequestAndCapabilitiesReply(nint monitor, byte* buffer, uint length);
    [DllImport("dxva2.dll")] private static extern bool SetVCPFeature(nint monitor, byte feature, uint value);
}
