using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DisplayRest;

internal enum BatteryStyle { Off, Number, Bars, Tooltip }
internal enum BatterySource { Lowest, Cycle, PlayStation, Xbox, Xbox1, Xbox2, Xbox3, Xbox4 }
internal sealed record BatteryOptions(BatteryStyle Style = BatteryStyle.Off, BatterySource Source = BatterySource.Lowest,
    int Seconds = 15, int Warning = 20, bool EnhancedBluetooth = false)
{
    internal bool Valid => Enum.IsDefined(Style) && Enum.IsDefined(Source) && Seconds is 5 or 15 or 30 or 60 &&
        Warning is 0 or 10 or 20 or 30 or 40;
    internal bool Sony => Source <= BatterySource.PlayStation;
}

internal readonly record struct PadCharge(string Name, int Level, bool Charging = false, int XboxLevel = -1)
{
    internal string Describe() => Name + " — " + (XboxLevel >= 0 ? UiText.Get("BatteryLevel" + XboxLevel) :
        (Level == 100 ? "100%" : UiText.Get("BatteryEstimate", Level)) + (Charging ? " " + UiText.Get("BatteryCharging") : ""));

    // XInput only supplies four categories. Use a rank for sorting, never display it as a percentage.
    internal static PadCharge? Xbox(int slot, byte type, byte level)
    {
        if (type is not (2 or 3) || level > 3) return null;
        return new($"Xbox {slot + 1}", level switch { 0 => 0, 1 => 20, 2 => 50, _ => 100 }, XboxLevel: level);
    }

    internal static bool IsSony(uint vendor, uint product) =>
        vendor == 0x054C && product is 0x05C4 or 0x09CC or 0x0BA0 or 0x0CE6 or 0x0DF2;

    internal static bool DualSense(uint product) => product is 0x0CE6 or 0x0DF2;

    // Status byte offsets include the report ID and, for Bluetooth, the transport header.
    internal static PadCharge? Sony(uint product, ReadOnlySpan<byte> report)
    {
        if (!IsSony(0x054C, product) || report.IsEmpty) return null;
        bool ds5 = DualSense(product);
        int index = report[0] switch
        {
            1 when report.Length == 64 => ds5 ? 53 : 30,
            0x31 when ds5 && report.Length >= 78 => 54,
            0x11 when !ds5 && report.Length >= 78 => 32,
            _ => -1
        };
        if (index < 0) return null;
        // A DualShock 4 USB adapter keeps reporting even with no controller connected.
        if (product == 0x0BA0 && report[0] == 1 && (report[31] & 4) != 0) return null;
        int data = report[index], level = data & 15;
        int state = ds5 ? data >> 4 : (data & 16) == 0 ? 0 : level == 11 ? 2 : 1;
        if (state > 2 || (level > 10 && state != 2)) return null;
        string model = product switch { 0x0DF2 => "DualSense Edge", 0x0CE6 => "DualSense", _ => "DualShock 4" };
        return new(model, state == 2 ? 100 : Math.Min(100, level * 10 + 5), state == 1);
    }
}

internal sealed record PadReadings(PadCharge[] Pads, bool MissingSony)
{
    internal static readonly PadReadings Empty = new([], false);

    internal PadCharge? Pick(BatterySource source, int index) => Pads.Length == 0 ? null :
        source == BatterySource.Cycle ? Pads[index % Pads.Length] : Pads.MinBy(p => p.Level);

    internal string Summary(PadCharge? selected)
    {
        if (Pads.Length == 0) return MissingSony ? UiText.Get("BatteryUnavailable") : "";
        var text = string.Join("\n", Pads.Select(p => p.Describe() + (Pads.Length > 1 && p == selected ? " " + UiText.Get("BatterySelected") : "")));
        return MissingSony ? text + "\n" + UiText.Get("BatteryUnavailable") : text;
    }
}

internal sealed class PadBatteryReader
{
    private readonly HashSet<nint> _requested = new();

    internal PadReadings Read(BatteryOptions options)
    {
        if (options.Style == BatteryStyle.Off) return PadReadings.Empty;
        var pads = new List<PadCharge>();
        bool missing = false;
        if (options.Source != BatterySource.PlayStation)
        {
            for (int i = 0; i < 4; i++)
            {
                if (options.Source >= BatterySource.Xbox1 && (int)options.Source - (int)BatterySource.Xbox1 != i) continue;
                if (XInputGetBatteryInformation((uint)i, 0, out var b) == 0 && PadCharge.Xbox(i, b.Type, b.Level) is { } charge)
                    pads.Add(charge);
            }
        }
        if (options.Sony)
        {
            var devices = RawGamepadInput.SonyDevices();
            _requested.RemoveWhere(id => !options.EnhancedBluetooth || !devices.Exists(d => d.Id == id));
            foreach (var device in devices)
            {
                var charge = Sample(device.Id, device.Product, device.Path, options.EnhancedBluetooth);
                if (charge is { } value) pads.Add(devices.Count > 1 ? value with { Name = value.Name + " " + (devices.IndexOf(device) + 1) } : value);
                else missing = true;
            }
        }
        return new(pads.ToArray(), missing);
    }

    // One shared, read-only handle per sample. No permanent raw input subscription or fast timer.
    private unsafe PadCharge? Sample(nint id, uint product, string path, bool enhanced)
    {
        using var file = CreateFileW(path, 0x80000000, 3, 0, 3, 0x40000000, 0);
        if (file.IsInvalid || !HidD_GetPreparsedData(file, out var descriptor)) return null;
        ushort* caps = stackalloc ushort[32]; // HIDP_CAPS
        try
        {
            if (HidP_GetCaps(descriptor, caps) != 0x110000 || caps[2] is 0 or > 1024) return null;
        }
        finally { HidD_FreePreparsedData(descriptor); }

        using var signal = new System.Threading.ManualResetEvent(false);
        byte* buffer = stackalloc byte[caps[2]];
        int length = ReadOne(file, signal, buffer, caps[2]);
        if (length == 0) return null;
        if (enhanced && buffer[0] == 1 && length != 64 && product != 0x0BA0 &&
            caps[4] is > 1 and <= 1024 && _requested.Add(id))
        {
            // Reading the calibration feature switches Bluetooth to extended reports until reconnect.
            // Never enable this implicitly. No rumble, LED or output reports are sent.
            byte* feature = stackalloc byte[caps[4]];
            new Span<byte>(feature, caps[4]).Clear();
            feature[0] = PadCharge.DualSense(product) ? (byte)5 : (byte)2;
            if (HidD_GetFeature(file, feature, caps[4]))
                for (int i = 0; i < 4 && length > 0 && buffer[0] == 1; i++)
                    length = ReadOne(file, signal, buffer, caps[2]);
        }
        return PadCharge.Sony(product, new ReadOnlySpan<byte>(buffer, length));
    }

    private static unsafe int ReadOne(SafeFileHandle file, System.Threading.ManualResetEvent signal, byte* buffer, uint size)
    {
        var io = new System.Threading.NativeOverlapped { EventHandle = signal.SafeWaitHandle.DangerousGetHandle() };
        signal.Reset();
        if (!ReadFile(file, buffer, size, out uint bytes, &io))
        {
            if (Marshal.GetLastWin32Error() != 997) return 0; // ERROR_IO_PENDING
            if (!signal.WaitOne(200)) CancelIoEx(file, &io);
            // The OVERLAPPED and input buffer must outlive completion, even on cancellation.
            if (!GetOverlappedResult(file, &io, out bytes, true)) return 0;
        }
        GC.KeepAlive(signal);
        return bytes <= size ? (int)bytes : 0;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Battery { internal byte Type, Level; }
    [DllImport("xinput1_4.dll")] private static extern uint XInputGetBatteryInformation(uint index, byte type, out Battery info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern unsafe bool ReadFile(SafeFileHandle file, byte* bytes, uint size, out uint read, System.Threading.NativeOverlapped* io);
    [DllImport("kernel32.dll")] private static extern unsafe bool CancelIoEx(SafeFileHandle file, System.Threading.NativeOverlapped* io);
    [DllImport("kernel32.dll")] private static extern unsafe bool GetOverlappedResult(SafeFileHandle file, System.Threading.NativeOverlapped* io, out uint bytes, bool wait);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetPreparsedData(SafeFileHandle file, out nint descriptor);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_FreePreparsedData(nint descriptor);
    [DllImport("hid.dll")] private static extern unsafe int HidP_GetCaps(nint descriptor, ushort* caps);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern unsafe bool HidD_GetFeature(SafeFileHandle file, byte* data, uint length);
}
