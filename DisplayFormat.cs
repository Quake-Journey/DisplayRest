using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DisplayRest;

internal enum FormatSource { Monitor, Windows }

internal readonly record struct DriverMode(uint Width, uint Height, uint Hz, bool Interlaced)
{
    internal bool Valid => Width > 0 && Height > 0 && Hz > 1;
    internal (uint Width, uint Height) Size => (Width, Height);
    internal string RateLabel => UiText.Get("LaunchHz", Hz) + (Interlaced ? " (i)" : "");
}

[JsonConverter(typeof(DisplayFormatConverter))]
internal readonly record struct DisplayFormat(int PanelCode, DriverMode? Driver = null)
{
    internal FormatSource Source => Driver.HasValue ? FormatSource.Windows : FormatSource.Monitor;
    internal bool Valid => Driver is { } mode ? PanelCode == 0 && mode.Valid : LaunchProfile.ModeValid(PanelCode);
    internal string Describe(DualDisplay.Device? device) => Driver is { } mode
        ? $"{mode.Width} × {mode.Height} · {mode.RateLabel}"
        : device?.Gx45Bank > 0 ? UiText.Get(PanelCode == 0x2100 ? "Gx45Fast" : "Gx45Native")
        : LaunchProfile.Describe(PanelCode, device?.Gx39 == true);
}

// Keep previously saved numeric monitor commands. Windows settings use explicit resolution and refresh fields.
internal sealed class DisplayFormatConverter : JsonConverter<DisplayFormat>
{
    public override DisplayFormat Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.Number when reader.TryGetInt32(out int code) => new(code),
            JsonTokenType.StartObject => new(0, JsonSerializer.Deserialize(ref reader, SettingsJson.Default.DriverMode)),
            _ => throw new JsonException()
        };
    public override void Write(Utf8JsonWriter writer, DisplayFormat value, JsonSerializerOptions options)
    {
        if (value.Driver is { } mode) JsonSerializer.Serialize(writer, mode, SettingsJson.Default.DriverMode);
        else writer.WriteNumberValue(value.PanelCode);
    }
}

internal sealed record FormatCatalog(DisplayFormat Current, DisplayFormat[] Modes)
{
    internal FormatSource Source => Current.Source;
    internal (uint Width, uint Height)[] Resolutions => Modes.Where(m => m.Driver.HasValue)
        .Select(m => m.Driver!.Value.Size).Distinct().ToArray();

    internal DisplayFormat[] Rates((uint Width, uint Height) size) =>
        Modes.Where(m => m.Driver is { } driver && driver.Size == size).ToArray();
    internal static FormatCatalog[] Discover(DualDisplay.Device device, FormatCatalog? knownDriver = null)
    {
        if (!device.Active) throw new RestUnavailableException("LaunchInactive");
        var catalogs = new List<FormatCatalog>(2);
        if (device.Gx45Bank != 0)
            catalogs.Add(Read(device, FormatSource.Monitor));
        else if (device.Gx39)
        {
            try { catalogs.Add(Read(device, FormatSource.Monitor)); }
            catch (Exception e) when (e is RestUnavailableException or Win32Exception) { }
        }
        try { catalogs.Add(knownDriver ?? Read(device, FormatSource.Windows)); }
        catch (RestUnavailableException) when (catalogs.Count > 0) { }
        return catalogs.ToArray();
    }

    internal DisplayFormat Alternate()
    {
        if (Current.Driver is { } active)
            return Modes.FirstOrDefault(m => m != Current && m.Driver is { } d && d.Width == active.Width &&
                d.Height == active.Height && d.Interlaced == active.Interlaced, Modes.FirstOrDefault(m => m != Current, Current));
        return Modes.FirstOrDefault(m => m.PanelCode >> 8 != Current.PanelCode >> 8, Current);
    }

    internal static FormatCatalog Read(DualDisplay.Device device, FormatSource source)
    {
        if (source == FormatSource.Windows) return DisplayTiming.ReadCatalog(device);
        if (device.Gx45Bank != 0)
            return new(new(device.Gx45Bank), [new(0x2200), new(0x2100)]);
        var state = DualDisplay.ReadCatalog(device);
        return new(new(state.Current), state.Modes.Select(m => new DisplayFormat(m)).ToArray());
    }
}

// Shared by the profile and manual-switch editors. A stored endpoint is never interpreted in the other source.
internal sealed class FormatChoices
{
    internal DisplayFormat First, Second;
    internal FormatCatalog[] Catalogs { get; private set; } = [];
    internal FormatCatalog? Selected { get; private set; }

    internal void Load(DisplayFormat first = default, DisplayFormat second = default)
    {
        First = first;
        Second = second;
        Update([]);
    }

    internal void Update(FormatCatalog[] catalogs)
    {
        Catalogs = catalogs;
        Selected = First.Valid ? catalogs.FirstOrDefault(c => c.Source == First.Source) : null;
        Selected ??= catalogs.FirstOrDefault();
        if (Selected == null) return;
        if (!First.Valid) First = Selected.Current;
        if (!Second.Valid) Second = Selected.Alternate();
    }

    internal bool SelectSource(int index)
    {
        var catalog = Catalogs.ElementAtOrDefault(index);
        if (catalog == null || catalog == Selected) return false;
        Selected = catalog;
        First = catalog.Current;
        Second = catalog.Alternate();
        return true;
    }

    internal bool SelectMode(DisplayFormat mode, bool first)
    {
        if (Selected == null || !Selected.Modes.Contains(mode)) return false;
        if (First.Source != Selected.Source || Second.Source != Selected.Source)
        {
            First = Selected.Current;
            Second = Selected.Alternate();
        }
        if (first) First = mode; else Second = mode;
        return true;
    }
}
