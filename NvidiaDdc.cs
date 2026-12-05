using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace DisplayRest;

// NVAPI exposes the physical output even when Windows combines multiple targets under one GDI source.
internal static unsafe class NvidiaDdc
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Edid { internal uint Version; internal fixed byte Data[256]; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Transfer
    {
        internal uint Version, Mask;
        internal byte Ddc, Address;
        internal nint Register;
        internal uint RegisterSize;
        internal byte* Data;
        internal uint Size, LegacySpeed, Speed;
        internal byte PortId;
        internal uint UsePortId;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint Query(uint id);

    private static readonly Lazy<bool> Ready = new(Initialize);
    private static bool Initialize()
    {
        try
        {
            var init = (delegate* unmanaged[Cdecl]<int>)Query(0x0150e828);
            return init != null && init() == 0 &&
                new uint[] { 0xe5ac921f, 0x1730bfc9, 0x37d32e69, 0x0ff07fde, 0x2fde12c5, 0xe812eb07 }.All(id => Query(id) != 0);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { return false; }
    }

    internal sealed record Port(nint Gpu, uint Mask, DisplayOutput.AdapterId Adapter, ushort Manufacturer, ushort Product, uint Serial = 0)
    {
        private void Io(uint api, Span<byte> data)
        {
            fixed (byte* bytes = data)
            {
                var args = new Transfer
                {
                    Version = (uint)sizeof(Transfer) | (3u << 16),
                    Mask = Mask,
                    Ddc = 1,
                    Address = 0x6e,
                    Data = bytes,
                    Size = (uint)data.Length,
                    LegacySpeed = 0xffff
                };
                if (((delegate* unmanaged[Cdecl]<nint, Transfer*, int>)Query(api))(Gpu, &args) != 0)
                    throw new RestUnavailableException("LaunchNoReply");
            }
        }
        internal int Read(byte feature = 0xb1)
        {
            Span<byte> request = stackalloc byte[] { 0x51, 0x82, 0x01, feature, 0 };
            request[^1] = Checksum(request[..^1], 0x6e);
            Io(0xe812eb07, request);
            Thread.Sleep(65);
            Span<byte> reply = stackalloc byte[11];
            Io(0x2fde12c5, reply);
            if (reply[0] != 0x6e || reply[1] != 0x88 || reply[2] != 2 || reply[3] != 0 ||
                reply[4] != feature || Checksum(reply, 0x50) != 0) throw new RestUnavailableException("LaunchNoReply");
            return reply[8] << 8 | reply[9];
        }
        internal void Write(int value)
        {
            Span<byte> request = stackalloc byte[] { 0x51, 0x84, 0x03, 0xb1, (byte)(value >> 8), (byte)value, 0 };
            request[^1] = Checksum(request[..^1], 0x6e);
            Io(0xe812eb07, request);
        }
        private static byte Checksum(ReadOnlySpan<byte> bytes, byte seed)
        {
            foreach (byte value in bytes) seed ^= value;
            return seed;
        }
    }
    // GDI source to physical output is a driver lookup. It never requests an EDID or sends I2C traffic.
    internal static Port? SourcePort(DualDisplay.Device device)
    {
        if (!Ready.Value) return null;
        var displayId = (delegate* unmanaged[Cdecl]<byte*, uint*, int>)Query(0xae457190);
        var gpuAndOutput = (delegate* unmanaged[Cdecl]<uint, nint*, uint*, int>)Query(0x112ba1a5);
        uint id, mask;
        nint gpu;
        fixed (byte* name = System.Text.Encoding.ASCII.GetBytes(device.Source + "\0"))
        {
            if (displayId == null || gpuAndOutput == null || displayId(name, &id) != 0 ||
                gpuAndOutput(id, &gpu, &mask) != 0 || mask == 0) return null;
        }
        DisplayOutput.AdapterId adapter;
        if (((delegate* unmanaged[Cdecl]<nint, DisplayOutput.AdapterId*, int>)Query(0x0ff07fde))(gpu, &adapter) != 0 ||
            !adapter.Equals(device.Path.Target.Adapter)) return null;
        return new(gpu, mask, adapter, device.Manufacturer, device.Product, device.WindowsSerial ?? 0);
    }

    internal static Port? OpenOutput(DualDisplay.Device device, uint mask)
    {
        if (device.UniqueSource && SourcePort(device) is { } mapped)
            return mapped.Mask == mask ? mapped : null;
        var adapter = device.Path.Target.Adapter;
        return Match(Ports((a, m) => a.Equals(adapter) && m == mask), adapter, device.Manufacturer,
            device.Product, device.Source, device.UniqueSource);
    }

    internal static List<Port> Ports(Func<DisplayOutput.AdapterId, uint, bool>? include = null)
    {
        var result = new List<Port>();
        if (!Ready.Value) return result;
        nint* handles = stackalloc nint[64];
        uint count = 0;
        if (((delegate* unmanaged[Cdecl]<nint*, uint*, int>)Query(0xe5ac921f))(handles, &count) != 0 || count > 64) return result;
        for (int i = 0; i < count; i++)
        {
            nint gpu = handles[i];
            DisplayOutput.AdapterId adapter;
            uint mask = 0;
            if (((delegate* unmanaged[Cdecl]<nint, DisplayOutput.AdapterId*, int>)Query(0x0ff07fde))(gpu, &adapter) != 0 ||
                ((delegate* unmanaged[Cdecl]<nint, uint*, int>)Query(0x1730bfc9))(gpu, &mask) != 0) continue;
            for (int bit = 0; bit < 32; bit++)
            {
                uint output = 1u << bit;
                if ((mask & output) == 0 || (include != null && !include(adapter, output))) continue;
                var edid = new Edid { Version = (uint)sizeof(Edid) | (1u << 16) };
                if (((delegate* unmanaged[Cdecl]<nint, uint, Edid*, int>)Query(0x37d32e69))(gpu, output, &edid) == 0)
                    result.Add(new(gpu, output, adapter, (ushort)(edid.Data[8] | edid.Data[9] << 8),
                        (ushort)(edid.Data[10] | edid.Data[11] << 8),
                        (uint)(edid.Data[12] | edid.Data[13] << 8 | edid.Data[14] << 16 | edid.Data[15] << 24)));
            }
        }
        return result;
    }
    internal static Port? Match(List<Port> ports, DisplayOutput.AdapterId adapter, ushort maker, ushort product, string source, bool unique)
    {
        var same = ports.Where(p => p.Adapter.Equals(adapter) && p.Manufacturer == maker && p.Product == product).ToArray();
        if (same.Length == 1) return same[0];
        if (same.Length == 0 || !unique) return null;
        var displayId = (delegate* unmanaged[Cdecl]<byte*, uint*, int>)Query(0xae457190);
        var gpuAndOutput = (delegate* unmanaged[Cdecl]<uint, nint*, uint*, int>)Query(0x112ba1a5);
        uint id, mask;
        nint gpu;
        fixed (byte* name = System.Text.Encoding.ASCII.GetBytes(source + "\0"))
        {
            if (displayId == null || gpuAndOutput == null || displayId(name, &id) != 0 || gpuAndOutput(id, &gpu, &mask) != 0) return null;
        }
        foreach (var port in same) if (port.Gpu == gpu && port.Mask == mask) return port;
        return null;
    }
}
