using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class App
{
    private const int BatteryTimer = 11;
    private BatteryOptions? _batteryOptions;
    private PadBatteryReader? _reader;
    private PadReadings _readings = PadReadings.Empty;
    private int _cycle;
    private bool _reading;
    private string _batteryStatus = "";
    private string _trayTip = Name;
    private ChargeIcon? _chargeIcon;

    private void ConfigureBattery()
    {
        KillTimer(_host.Handle, BatteryTimer);
        _batteryOptions = _settings.TrayBattery is { Style: not BatteryStyle.Off } options ? options : null;
        _cycle = 0;
        _readings = PadReadings.Empty;
        _reader = _batteryOptions == null ? null : new();
        RenderBattery();
        if (_batteryOptions == null) return;
        SetTimer(_host.Handle, BatteryTimer, (uint)_batteryOptions.Seconds * 1000);
        ReadBattery();
    }

    private void ReadBattery()
    {
        if (_reading || _exitRequested || _reader is not { } reader || _batteryOptions is not { } options) return;
        _reading = true;
        _ = Task.Run(() =>
        {
            PadReadings readings;
            try { readings = reader.Read(options); }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or
                DllNotFoundException or EntryPointNotFoundException) { readings = PadReadings.Empty; }
            Post(() =>
            {
                _reading = false;
                if (_exitRequested) return;
                if (reader != _reader) { ReadBattery(); return; }
                _readings = readings;
                _cycle = readings.Pads.Length == 0 ? 0 : _cycle % readings.Pads.Length;
                RenderBattery();
                if (options.Source == BatterySource.Cycle) _cycle++;
            });
        });
    }

    private void RenderBattery()
    {
        var options = _batteryOptions;
        var current = options == null ? null : _readings.Pick(options.Source, _cycle);
        string summary = _readings.Summary(current);
        var status = summary.Replace("\n", "\r\n");
        if (status != _batteryStatus)
        {
            _batteryStatus = status;
            _window?.SetBatteryStatus(status);
        }
        string tip = summary.Length == 0 ? Name : Name + "\n" + summary;
        if (tip.Length > 127) tip = tip[..126] + "…";
        ChargeIcon? icon = options is { Style: BatteryStyle.Bars or BatteryStyle.Number } && current is { } p
            ? ChargeIcon.For(p, options) : null;
        if (_trayTip == tip && _chargeIcon == icon) return;
        _trayTip = tip;
        _chargeIcon = icon;
        TrayIcon(1);
    }
}

// Draw a system font at double size, then downsample for the small tray icon.
internal readonly record struct ChargeIcon(int Number, int Bars, uint Ink)
{
    internal static ChargeIcon For(PadCharge pad, BatteryOptions options)
    {
        bool xbox = pad.XboxLevel >= 0;
        bool low = options.Warning != 0 && (xbox ? pad.XboxLevel <= 1 : pad.Level <= options.Warning);
        int bars = xbox ? pad.XboxLevel switch { 0 => 0, 1 => 1, 2 => 2, _ => 4 } : (pad.Level + 24) / 25;
        return new(options.Style == BatteryStyle.Number && !xbox ? pad.Level : -1, bars,
            pad.Charging ? 0xFF75D7FF : low ? 0xFFFF867B : 0xFF72E4CC);
    }

    internal unsafe nint Create()
    {
        Span<uint> pixels = stackalloc uint[32 * 32];
        Span<byte> mask = stackalloc byte[32 * 4];
        pixels.Clear();
        mask.Fill(255);
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < 32; x++)
        {
            int dx = Math.Min(x, 31 - x), dy = Math.Min(y, 31 - y);
            if (dx + dy < 4) continue;
            mask[y * 4 + x / 8] &= (byte)~(128 >> (x & 7));
            pixels[y * 32 + x] = Number < 0 && BatteryPixel(x, y) ? Ink : 0xFF121D2C;
        }
        if (Number >= 0 && !DrawNumber(pixels)) return 0;
        fixed (byte* and = mask)
        fixed (uint* xor = pixels)
            return CreateIcon(0, 32, 32, 1, 32, and, xor);
    }

    private bool BatteryPixel(int x, int y)
    {
        if (x >= 28) return x <= 30 && y is >= 13 and <= 18;
        if (x < 2 || y < 6 || y > 25) return false;
        if (x < 4 || x >= 26 || y < 8 || y >= 24) return true;
        return y is >= 10 and < 22 && x >= 6 && x < 6 + Bars * 5 && (x - 6) % 5 < 3;
    }

    private unsafe bool DrawNumber(Span<uint> pixels)
    {
        // BITMAPINFOHEADER for a top-down monochrome text mask in a 32-bit DIB.
        int* info = stackalloc int[10] { 40, 64, -64, 1 | (32 << 16), 0, 0, 0, 0, 0, 0 };
        nint dc = CreateCompatibleDC(0);
        if (dc == 0) return false;
        nint bitmap = CreateDIBSection(dc, info, 0, out uint* bits, 0, 0);
        nint font = CreateFont(-54, Number == 100 ? 16 : 24, 0, 0, 700, 0, 0, 0, 1, 0, 0, 4, 0, "Segoe UI");
        try
        {
            if (bitmap == 0 || font == 0) return false;
            new Span<uint>(bits, 64 * 64).Clear();
            SelectObject(dc, bitmap);
            SelectObject(dc, font);
            SetBkMode(dc, 1);
            SetTextColor(dc, 0xFFFFFF);
            var area = new Rect { Top = -2, Bottom = 62, Right = 64 };
            if (DrawText(dc, Number.ToString(), -1, ref area, 0x25) == 0 || !GdiFlush()) return false;
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i] == 0) continue;
                uint* q = bits + (i / 32 * 128 + i % 32 * 2);
                uint a = ((q[0] & 255) + (q[1] & 255) + (q[64] & 255) + (q[65] & 255)) / 4;
                static uint Blend(uint ink, uint bg, uint weight) => ((ink & 255) * weight + bg * (255 - weight)) / 255;
                pixels[i] = 0xFF000000 | (Blend(Ink >> 16, 18, a) << 16) | (Blend(Ink >> 8, 29, a) << 8) | Blend(Ink, 44, a);
            }
            return true;
        }
        finally
        {
            DeleteDC(dc);
            if (bitmap != 0) DeleteObject(bitmap);
            if (font != 0) DeleteObject(font);
        }
    }

    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    [DllImport("gdi32.dll")] private static extern unsafe nint CreateDIBSection(nint dc, int* info, uint usage, out uint* bits, nint section, uint offset);
    [DllImport("user32.dll")] private static extern unsafe nint CreateIcon(nint instance, int width, int height,
        byte planes, byte bits, byte* mask, uint* pixels);
    [DllImport("user32.dll")] internal static extern bool DestroyIcon(nint icon);
}
