using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DisplayRest;

internal static class MonitorDiagnostics
{
    // Keep reports suitable for sharing: never print full device paths, serials or game paths.
    internal sealed record Snapshot(string Text, DualDisplay.Device[] Devices);

    internal static Snapshot Collect(string version, DualDisplay.Device? selected = null)
    {
        var report = new StringBuilder().AppendLine($"PC Rest {version} | Display diagnostics")
            .AppendLine($"Windows {Environment.OSVersion.Version} | {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        UserSettings? settings = null;
        try { settings = ProfileStore.Read().Settings; }
        catch (Exception e) when (ProfileStore.IsError(e)) { report.AppendLine($"Settings unavailable ({ErrorCode(e)})."); }
        DualDisplay.Device[] devices = [];
        try
        {
            devices = DualDisplay.WindowsDevices();
            report.AppendLine($"Connected displays: {devices.Length}");
            if (selected != null)
            {
                report.AppendLine().AppendLine($"Live monitor reply · {selected.Name}");
                var current = devices.FirstOrDefault(d => DisplayOutput.Keys.Equals(d.DevicePath, selected.DevicePath)
                    && DisplayOutput.Keys.Equals(d.Key, selected.Key) && d.Product == selected.Product);
                if (current == null) report.AppendLine("  Selected monitor disconnected or changed mode. Select it again.");
                else try { DualDisplay.ReadDdcInformation(current, report); }
                catch (Exception e) when (e is Win32Exception or RestUnavailableException)
                { report.AppendLine($"  Monitor query unavailable ({ErrorCode(e)})."); }
            }
            else report.AppendLine("Live DDC/CI: not queried.");
            foreach (var device in devices)
            {
                report.AppendLine();
                AppendDevice(report, device, settings);
            }
            if (settings?.Launches is { Length: > 0 } profiles)
            {
                report.AppendLine().AppendLine("Saved game profiles (monitor names recorded at setup)");
                foreach (var p in profiles)
                    report.AppendLine($"  {p.MonitorName}: on launch {Mode(p.Game)} | after exit {Mode(p.Home)}");
            }
        }
        catch (Win32Exception e) { report.AppendLine($"Windows display inventory unavailable ({ErrorCode(e)})."); }
        return new(report.ToString(), devices);
    }

    private static string ErrorCode(Exception e) => e switch
    {
        Win32Exception w => $"Win32 {w.NativeErrorCode}",
        RestUnavailableException r => r.Key,
        _ => e.GetType().Name
    };

    private static string Connection(uint type) => type switch
    {
        0 => "VGA", 4 => "DVI", 5 => "HDMI", 6 => "LVDS", 10 => "DisplayPort", 11 => "Embedded DisplayPort",
        15 => "Miracast", 16 => "Indirect wired", 17 => "Virtual", 18 => "DisplayPort USB tunnel",
        0x80000000 => "Internal", _ => $"Other ({type})"
    };

    private static string Mode(DisplayFormat format) => format.Driver is { } d
        ? $"{d.Width}x{d.Height} @ {d.Hz}{(d.Interlaced ? "i" : "")} Hz"
        : $"B1 0x{format.PanelCode:X4}";

    private static void AppendDevice(StringBuilder report, DualDisplay.Device d, UserSettings? settings)
    {
        var target = d.Path.Target;
        string? pnp = d.DevicePath.Split('#').ElementAtOrDefault(1);
        bool validPnp = pnp is { Length: 7 } && pnp.Take(3).All(char.IsAsciiLetter) && pnp.Skip(3).All(Uri.IsHexDigit);
        report.AppendLine($"{d.Name} | {(d.Primary ? "primary" : d.Active ? "active" : "inactive")} | {Connection(target.Technology)}")
            .AppendLine($"  PnP: {(validPnp ? pnp : "unknown")} | EDID product: {d.Product} (0x{d.Product:X4})");
        string family = d.Gx39 ? "LG 39GX950B" : d.Gx45Bank != 0 ? $"LG 45GX950A (current bank 0x{d.Gx45Bank:X4})" : "unrecognized model";
        report.AppendLine($"  Direct Dual Modes: {family}");
        if (d.Active)
        {
            report.AppendLine($"  HDR support: {HdrDisplays.ProfileSupport(d) switch { true => "yes", false => "no", null => "unknown" }}");
            if (target.RefreshDenominator != 0)
                report.AppendLine($"  Signal: {((double)target.RefreshNumerator / target.RefreshDenominator).ToString("0.###", CultureInfo.InvariantCulture)} Hz");
            try
            {
                var catalog = DisplayTiming.ReadCatalog(d);
                report.AppendLine($"  Windows desktop: {Mode(catalog.Current)}");
                foreach (var size in catalog.Resolutions)
                    report.AppendLine($"    {size.Width}x{size.Height}: {string.Join(", ", catalog.Rates(size).Select(m =>
                        $"{m.Driver!.Value.Hz}{(m.Driver.Value.Interlaced ? "i" : "")}"))} Hz");
            }
            catch (Exception e) when (e is Win32Exception or RestUnavailableException)
            { report.AppendLine($"  Windows modes unavailable ({ErrorCode(e)})."); }
        }
        if (settings == null) return;
        var entry = settings.MonitorModes?.Values.FirstOrDefault(s => s?.WindowsId == d.WindowsIdentity);
        var panel = entry?.Catalogs?.FirstOrDefault(c => c?.Source == FormatSource.Monitor);
        report.AppendLine("  Cached hardware modes: " + (panel?.Modes is { Length: > 0 } modes
            ? string.Join(", ", modes.Select(Mode)) : "none"));
    }
}
