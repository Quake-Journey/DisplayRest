using System;
using System.Linq;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class MainWindow
{
    private DualDisplay.Device[] _toggleDevices = [];
    private readonly FormatChoices _toggleFormats = new();
    private string? _toggleMonitor, _toggleName, _toggleLoaded, _toggleError;
    private int _toggleGeneration;
    private Shortcut? _toggleShortcut;
    private bool _toggleDirty;

    private void CreateToggleControls()
    {
        _buildingPage = Page.Toggle;
        Label(Control.ToggleHeading, 22, 101, 403, 39, Ink, _heading);
        Button(Control.ToggleBack, 429, 102, 201);
        CreateModeHeader(Control.ToggleMonitorLabel, Control.ToggleMonitor, Control.ToggleSourceLabel, Control.ToggleSource,
            Control.ToggleRefresh, Control.ToggleState);
        Label(Control.ToggleFirstLabel, 40, 283, 276, 24, Ink, _medium, Panel);
        Label(Control.ToggleSecondLabel, 332, 283, 278, 24, Ink, _medium, Panel);
        AddModePicker(ToggleFirstPicker, 40, 317);
        AddModePicker(ToggleSecondPicker, 332, 317);
        Label(Control.ToggleKeyLabel, 40, 376, 570, 23, Ink, _normal, Panel);
        AddShortcutRow(Control.ToggleKey, Control.ToggleCapture, Control.ToggleClear, 407);
        Button(Control.ToggleSave, 250, 461, 170);
        Button(Control.ToggleRun, 430, 461, 180);
    }

    private void RenderToggleLanguage()
    {
        SetLabels((Control.ToggleOpen, "ToggleOpen"), (Control.ToggleHeading, "ToggleHeading"),
            (Control.ToggleBack, "LaunchHeading"), (Control.ToggleMonitorLabel, "LaunchMonitor"),
            (Control.ToggleRefresh, "Refresh"), (Control.ToggleFirstLabel, "ToggleFirst"), (Control.ToggleSecondLabel, "ToggleSecond"),
            (Control.ToggleKeyLabel, "IdleKeyLabel"), (Control.ToggleSave, "LaunchSave"), (Control.ToggleRun, "ToggleRun"),
            (Control.ToggleSourceLabel, "ModeSource"));
        SetTips((Control.ToggleOpen, "ToggleTip"), (Control.ToggleBack, "LaunchTip"), (Control.ToggleMonitor, "LaunchMonitorTip"),
            (Control.ToggleRefresh, "ModeRefreshTip"), (Control.ToggleFirst, "ToggleTip"), (Control.ToggleSecond, "ToggleTip"),
            (Control.ToggleSave, "ToggleSaveTip"), (Control.ToggleRun, "ToggleTip"), (Control.ToggleSource, "ModeSourceTip"));
        SetModePickerTips(ToggleFirstPicker, ToggleSecondPicker);
        RenderToggleDevices();
    }

    private void RenderToggleDevices()
    {
        // Keep disconnected saved monitors selectable so an obsolete global binding can be removed.
        var savedOffline = _settings.Toggles.Where(t => !_toggleDevices.Any(d => DisplayOutput.Keys.Equals(d.Key, t.Monitor))).ToArray();
        var names = _toggleDevices.Select(MonitorLabel).Concat(savedOffline.Select(t => t.Name + " · " + UiText.Get("OutputOffline")));
        int index = Array.FindIndex(_toggleDevices, d => DisplayOutput.Keys.Equals(d.Key, _toggleMonitor));
        if (index < 0 && Array.FindIndex(savedOffline, t => DisplayOutput.Keys.Equals(t.Monitor, _toggleMonitor)) is >= 0 and var savedIndex)
            index = _toggleDevices.Length + savedIndex;
        FillCombo(Control.ToggleMonitor, names, index);
        int count = _toggleFormats.Selected?.Modes.Length ?? 0;
        RenderModeChoices(_toggleFormats, _toggleDevices.ElementAtOrDefault(index), Control.ToggleSource, ToggleFirstPicker,
            ToggleSecondPicker, Control.ToggleState, _toggleError);
        foreach (var id in new[] { Control.ToggleFirst, Control.ToggleSecond, Control.ToggleCapture, Control.ToggleRun })
            EnableWindow(_controls[id], count >= 2);
        EnableWindow(_controls[Control.ToggleSave], count >= 2 || _settings.FindToggle(_toggleMonitor) != null);
    }

    private void ReadToggleDevices(bool refresh = false)
    {
        int generation = ++_toggleGeneration;
        ReadMonitorFormats(_toggleMonitor, refresh, () =>
        {
            _toggleFormats.Update([]);
            _toggleError = UiText.Get("LaunchReading");
            RenderToggleDevices();
        }, (devices, device, catalogs, error) =>
        {
            if (generation != _toggleGeneration) return;
            _toggleDevices = devices;
            if (device != null) { _toggleMonitor = device.Key; _toggleName = device.Name; }
            if (!DisplayOutput.Keys.Equals(_toggleLoaded, _toggleMonitor))
            {
                var previous = _settings.FindToggle(_toggleMonitor);
                _toggleLoaded = _toggleMonitor;
                _toggleFormats.Load(previous?.First ?? default, previous?.Second ?? default);
                _toggleShortcut = previous?.Shortcut;
                _toggleDirty = false;
            }
            _toggleFormats.Update(catalogs);
            _toggleError = error;
            RenderActionShortcuts();
            RenderToggleDevices();
        });
    }

    private bool ConfirmToggleDiscard() => !_toggleDirty || MessageBox(Handle, UiText.Get("ToggleDiscard"), App.Name, 0x124) == 6;

    private FormatToggle? SaveToggle()
    {
        if (_toggleMonitor == null) return null;
        var previous = _settings.FindToggle(_toggleMonitor);
        var toggle = new FormatToggle(_toggleMonitor, _toggleName ?? previous?.Name ?? "",
            _toggleFormats.First, _toggleFormats.Second, _toggleShortcut);
        if (!toggle.Valid || (_toggleFormats.Selected is { } state && (!state.Modes.Contains(toggle.First) || !state.Modes.Contains(toggle.Second))) ||
            (_toggleFormats.Selected == null && (previous == null || _toggleShortcut != null)))
        {
            SetStatus("ToggleDistinct", true);
            return null;
        }
        if (_toggleShortcut != null && !FormatKeyAvailable(_toggleShortcut, new(CommandTarget.ToggleFormat, Screen: _toggleMonitor))) return null;
        if (previous != toggle && !Save(_settings with
        { FormatToggles = [.. _settings.Toggles.Where(t => !DisplayOutput.Keys.Equals(t.Monitor, _toggleMonitor)), toggle] })) return null;
        _toggleDirty = false;
        SetStatus("SettingsSaved");
        return toggle;
    }

    private bool ToggleCommand(Control id, uint notification)
    {
        if (notification == 1)
        {
            int index = ComboIndex(id);
            if (id == Control.ToggleMonitor)
            {
                var keys = _toggleDevices.Select(d => d.Key).Concat(_settings.Toggles.Where(t =>
                    !_toggleDevices.Any(d => DisplayOutput.Keys.Equals(d.Key, t.Monitor))).Select(t => t.Monitor));
                string? selected = keys.ElementAtOrDefault(index);
                if (selected == null || DisplayOutput.Keys.Equals(_toggleMonitor, selected)) return true;
                if (!ConfirmToggleDiscard()) { RenderToggleDevices(); return true; }
                StopCapture();
                _toggleMonitor = selected;
                _toggleName = _settings.FindToggle(selected)?.Name;
                ReadToggleDevices();
            }
            else if ((id == Control.ToggleSource && _toggleFormats.SelectSource(index)) ||
                ChooseFormat(id, index, ToggleFirstPicker, _toggleFormats, true) ||
                ChooseFormat(id, index, ToggleSecondPicker, _toggleFormats, false))
            {
                _toggleDirty = true;
                RenderToggleDevices();
            }
            return true;
        }
        if (notification != 0) return false;
        switch (id)
        {
            case Control.ToggleBack: ShowPage(Page.Launch); break;
            case Control.ToggleRefresh: ReadToggleDevices(refresh: true); break;
            case Control.ToggleCapture: BeginCapture(CommandTarget.ToggleFormat); break;
            case Control.ToggleClear: StopCapture(); _toggleShortcut = null; _toggleDirty = true; RenderActionShortcuts(); break;
            case Control.ToggleSave: SaveToggle(); break;
            case Control.ToggleRun:
                if (SaveToggle() is { } t) _execute(new(CommandTarget.ToggleFormat, Screen: t.Monitor), true);
                break;
            default: return false;
        }
        return true;
    }
}
