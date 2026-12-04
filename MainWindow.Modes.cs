using System;
using System.Linq;
using System.Threading.Tasks;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class MainWindow
{
    private void FillMonitorChoices(Control control, DualDisplay.Device[] devices, string? key, string? previous)
    {
        var names = devices.Select(MonitorLabel).ToList();
        int selected = Array.FindIndex(devices, d => DisplayOutput.Keys.Equals(d.Key, key));
        if (selected < 0 && key != null)
        {
            selected = names.Count;
            names.Add(previous + " · " + UiText.Get("OutputOffline"));
        }
        FillCombo(control, names, selected);
    }

    private static string MonitorLabel(DualDisplay.Device d) => d.Primary ? UiText.Get("LaunchPrimary", d.Name) : d.Active ? d.Name :
        d.Name + " · " + UiText.Get("OutputStandby");

    private void CreateModeHeader(Control monitorLabel, Control monitor, Control sourceLabel, Control source, Control refresh, Control status)
    {
        Label(monitorLabel, 40, 155, 265, 22, Ink, _medium, Panel);
        AddCombo(monitor, 40, 182, 270);
        Label(sourceLabel, 322, 155, 174, 22, Ink, _medium, Panel);
        AddCombo(source, 322, 182, 174);
        Button(refresh, 506, 176, 104);
        Label(status, 40, 215, 570, 31, Muted, _small, Panel, wrap: true);
    }

    private readonly record struct ModePicker(Control Panel, Control Resolution, Control Rate);
    private static readonly ModePicker LaunchHomePicker = new(Control.LaunchHome, Control.LaunchHomeResolution, Control.LaunchHomeRate);
    private static readonly ModePicker LaunchGamePicker = new(Control.LaunchGame, Control.LaunchGameResolution, Control.LaunchGameRate);
    private static readonly ModePicker ToggleFirstPicker = new(Control.ToggleFirst, Control.ToggleFirstResolution, Control.ToggleFirstRate);
    private static readonly ModePicker ToggleSecondPicker = new(Control.ToggleSecond, Control.ToggleSecondResolution, Control.ToggleSecondRate);

    private void AddModePicker(ModePicker picker, int x, int y)
    {
        AddCombo(picker.Panel, x, y, 278);
        AddCombo(picker.Resolution, x, y, 160);
        AddCombo(picker.Rate, x + 166, y, 112);
    }

    private void SetModePickerTips(ModePicker first, ModePicker second) =>
        SetTips((first.Resolution, "ModeResolutionTip"), (second.Resolution, "ModeResolutionTip"),
            (first.Rate, "ModeRateTip"), (second.Rate, "ModeRateTip"));

    private void RenderModeChoices(FormatChoices choices, DualDisplay.Device? device, Control source, ModePicker first,
        ModePicker second, Control status, string? error)
    {
        var catalog = choices.Selected;
        FillCombo(source, choices.Catalogs.Select(c => UiText.Get(c.Source == FormatSource.Windows ? "ModeWindows" : "ModePanel")),
            Array.FindIndex(choices.Catalogs, c => c == catalog));
        EnableWindow(_controls[source], choices.Catalogs.Length > 1);
        bool gx39 = device?.Gx39 == true;
        RenderModePicker(first, catalog, choices.First, gx39);
        RenderModePicker(second, catalog, choices.Second, gx39);
        Text(status, catalog == null ? error ?? UiText.Get("LaunchReading") :
            !catalog.Modes.Contains(choices.First) || !catalog.Modes.Contains(choices.Second) ? UiText.Get("ModeReselect") :
                UiText.Get("LaunchCurrent", catalog.Current.Describe(gx39)));
    }

    private void RenderModePicker(ModePicker picker, FormatCatalog? catalog, DisplayFormat selected, bool gx39)
    {
        bool driver = catalog?.Source == FormatSource.Windows;
        bool visible = _controlPages[picker.Panel] == _page;
        ShowWindow(_controls[picker.Panel], !driver && visible ? 4 : 0);
        ShowWindow(_controls[picker.Resolution], driver && visible ? 4 : 0);
        ShowWindow(_controls[picker.Rate], driver && visible ? 4 : 0);
        if (driver)
        {
            var sizes = catalog!.Resolutions;
            var size = selected.Driver?.Size ?? default;
            var rates = catalog.Rates(size);
            FillCombo(picker.Resolution, sizes.Select(s => $"{s.Width} × {s.Height}"), Array.IndexOf(sizes, size));
            FillCombo(picker.Rate, rates.Select(m => m.Driver!.Value.RateLabel), Array.IndexOf(rates, selected));
        }
        else
        {
            var modes = catalog?.Modes ?? [];
            FillCombo(picker.Panel, modes.Select(m => m.Describe(gx39)), Array.IndexOf(modes, selected));
        }
    }

    private bool ChooseFormat(Control id, int index, ModePicker picker, FormatChoices choices, bool first)
    {
        if (choices.Selected is not { } catalog || index < 0) return false;
        if (id == picker.Panel && catalog.Source == FormatSource.Monitor)
            return choices.SelectMode(catalog.Modes.ElementAtOrDefault(index), first);
        if (catalog.Source != FormatSource.Windows || (id != picker.Resolution && id != picker.Rate)) return false;
        var old = (first ? choices.First : choices.Second).Driver ?? catalog.Current.Driver!.Value;
        if (id == picker.Rate) return choices.SelectMode(catalog.Rates(old.Size).ElementAtOrDefault(index), first);
        var rates = catalog.Rates(catalog.Resolutions.ElementAtOrDefault(index));
        // Keep the rate on resolution changes when offered, otherwise use the closest advertised rate.
        var next = rates.OrderBy(m => m.Driver!.Value.Interlaced != old.Interlaced)
            .ThenBy(m => Math.Abs((long)m.Driver!.Value.Hz - old.Hz)).FirstOrDefault();
        return choices.SelectMode(next, first);
    }

    private void ReadMonitorFormats(string? key, Action<DualDisplay.Device[], DualDisplay.Device?, FormatCatalog[], string?> complete)
    {
        Task.Run(() =>
        {
            DualDisplay.Device[] devices = [];
            DualDisplay.Device? device = null;
            FormatCatalog[] catalogs = [];
            Exception? error = null;
            try
            {
                devices = DualDisplay.Devices();
                device = key == null ? devices.FirstOrDefault(d => d.Primary) : devices.FirstOrDefault(d => DisplayOutput.Keys.Equals(key, d.Key));
                if (device == null) throw new RestUnavailableException("LaunchDisconnected");
                catalogs = FormatCatalog.Discover(device);
            }
            catch (Exception e) { error = e; }
            _post(() =>
            {
                if (_initialized) complete(devices, device, catalogs, error == null ? null : LaunchProfile.Error(error));
            });
        });
    }
}
