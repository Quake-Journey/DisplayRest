using System;
using System.Linq;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class MainWindow
{
    private Guid _mapId;
    private Shortcut? _mapInput, _mapOutput;
    private bool _mapDirty, _mapLoaded, _recordOutput;

    private void CreateMapControls()
    {
        _buildingPage = Page.Maps;
        Label(Control.MapHeading, 22, 101, 608, 39, Ink, _heading);
        Label(Control.MapCount, 40, 158, 565, 20, Muted, _small, Panel);
        AddCombo(Control.MapPick, 40, 192, 340);
        Button(Control.MapNew, 391, 186, 104);
        Button(Control.MapDelete, 506, 186, 104);
        Label(Control.MapNameLabel, 40, 267, 270, 21, Ink, _medium, Panel);
        EditAt(Control.MapName, 40, 298, 362, 30, RestPreset.MaxName);
        CheckBox(Control.MapEnabled, 415, 302, 196, Panel);
        Label(Control.MapInputLabel, 40, 346, 565, 25, Ink, _medium, Panel);
        AddShortcutRow(Control.MapInput, Control.MapCapture, Control.MapClear, 377);
        Label(Control.MapOutputLabel, 40, 431, 565, 25, Ink, _medium, Panel);
        AddShortcutRow(Control.MapOutput, Control.MapRecord, Control.MapClearOutput, 462);
        Button(Control.MapSave, 402, 522, 208);
    }

    private void RenderMapLanguage()
    {
        SetLabels((Control.MapHeading, "MapHeading"), (Control.MapNew, "PresetNew"), (Control.MapDelete, "PresetDelete"),
            (Control.MapNameLabel, "PresetName"), (Control.MapEnabled, "MapEnabled"), (Control.MapSave, "MapSave"),
            (Control.MapInputLabel, "MapInput"), (Control.MapOutputLabel, "MapOutput"));
        SetTips((Control.TabMaps, "MapTip"), (Control.MapPick, "MapPickTip"), (Control.MapNew, "MapNewTip"),
            (Control.MapDelete, "MapDeleteTip"), (Control.MapName, "MapNameTip"), (Control.MapEnabled, "MapEnabledTip"),
            (Control.MapSave, "MapSaveTip"));
        if (!_mapLoaded) LoadMap(_settings.Maps.FirstOrDefault());
        else RenderMapList();
    }

    private void RenderMapList()
    {
        var maps = _settings.Maps;
        bool room = maps.Length < KeyMap.Limit;
        var names = maps.Select(m => m.Enabled ? m.Name : UiText.Get("MapDisabledName", m.Name));
        int index = Array.FindIndex(maps, m => m.Id == _mapId);
        FillCombo(Control.MapPick, room ? names.Prepend(UiText.Get("MapNewEntry")) : names, room ? index + 1 : index);
        Text(Control.MapCount, UiText.Get("MapCount", maps.Length));
        EnableWindow(_controls[Control.MapNew], room);
        EnableWindow(_controls[Control.MapDelete], _mapId != Guid.Empty);
        RenderMapRows();
    }

    private void RenderMapRows()
    {
        RenderRow(CommandTarget.KeyMap, _mapInput, Control.MapInput, Control.MapCapture, Control.MapClear);
        RenderRow(CommandTarget.KeyMap, _mapOutput, Control.MapOutput, Control.MapRecord, Control.MapClearOutput, output: true);
        SetTips((Control.MapInput, "MapInputTip"), (Control.MapOutput, "MapOutputTip"),
            (Control.MapRecord, _capturing && _captureTarget == CommandTarget.KeyMap && _recordOutput ? "CancelTip" : "MapRecordHint"));
        EnableWindow(_controls[Control.MapSave], _mapDirty && !_capturing);
    }

    private void LoadMap(KeyMap? map)
    {
        StopCapture();
        bool wasUpdating = _updating;
        _updating = true;
        Text(Control.Status, "");
        _mapId = map?.Id ?? Guid.Empty;
        _mapInput = map?.Input;
        _mapOutput = map?.Output;
        Text(Control.MapName, map?.Name ?? "");
        Check(Control.MapEnabled, map?.Enabled ?? true);
        _mapLoaded = true;
        _mapDirty = false;
        RenderMapList();
        _updating = wasUpdating;
    }

    private bool ConfirmMapDiscard() => !_mapDirty || MessageBox(Handle, UiText.Get("MapDiscard"), App.Name, 0x124) == 6;

    private bool MapInputAvailable(Shortcut key)
    {
        if (!IsChecked(Control.MapEnabled)) return true;
        if (ReportConflict(key, new(CommandTarget.KeyMap, _mapId), false)) return false;
        if (HotkeyRegistration.Check(Handle, key) != HotkeyCheck.InUse) return true;
        ReportAction(UiText.Get("HotkeyBusy", key), true);
        return false;
    }

    private void AcceptMapShortcut(Shortcut shortcut, bool output)
    {
        if (output)
        {
            if (shortcut.IsGamepad) return;
            _mapOutput = shortcut;
        }
        else
        {
            if (!MapInputAvailable(shortcut)) return;
            _mapInput = shortcut;
        }
        _mapDirty = true;
        RenderMapRows();
    }

    private void SaveMap()
    {
        string name = Read(Control.MapName).Trim();
        if (name.Length == 0 || _mapInput == null || _mapOutput == null)
        {
            SetStatus("MapIncomplete", true);
            return;
        }
        var maps = _settings.Maps;
        if (_mapId == Guid.Empty && maps.Length >= KeyMap.Limit) return;
        if (!MapInputAvailable(_mapInput)) return;
        var map = new KeyMap(_mapId == Guid.Empty ? Guid.NewGuid() : _mapId, name, _mapInput, _mapOutput, IsChecked(Control.MapEnabled));
        var updated = _mapId == Guid.Empty ? [.. maps, map] : maps.Select(m => m.Id == _mapId ? map : m).ToArray();
        if (Save(_settings with { KeyMaps = updated }))
        {
            LoadMap(map);
            SetStatus("SettingsSaved");
        }
    }

    private bool MapCommand(Control id, uint notification)
    {
        if (id == Control.MapPick && notification == 1)
        {
            int index = ComboIndex(id) - (_settings.Maps.Length < KeyMap.Limit ? 1 : 0);
            if (ConfirmMapDiscard()) LoadMap(_settings.Maps.ElementAtOrDefault(index));
            else RenderMapList();
            return true;
        }
        if ((id == Control.MapName && notification == 0x0300) || (id == Control.MapEnabled && notification == 0))
        {
            _mapDirty = true;
            EnableWindow(_controls[Control.MapSave], !_capturing);
            return true;
        }
        if (notification != 0) return false;
        switch (id)
        {
            case Control.MapNew:
                if (_settings.Maps.Length < KeyMap.Limit && ConfirmMapDiscard()) LoadMap(null);
                break;
            case Control.MapDelete:
                if (_settings.FindMap(_mapId) is { } map &&
                    MessageBox(Handle, UiText.Get("MapDeleteConfirm", map.Name), App.Name, 0x124) == 6)
                {
                    var remaining = _settings.Maps.Where(m => m.Id != _mapId).ToArray();
                    if (Save(_settings with { KeyMaps = remaining })) LoadMap(remaining.FirstOrDefault());
                }
                break;
            case Control.MapCapture: BeginCapture(CommandTarget.KeyMap); break;
            case Control.MapRecord: BeginCapture(CommandTarget.KeyMap, output: true); break;
            case Control.MapClear:
            case Control.MapClearOutput:
                StopCapture();
                if (id == Control.MapClear) _mapInput = null;
                else _mapOutput = null;
                _mapDirty = true;
                RenderMapRows();
                break;
            case Control.MapSave: SaveMap(); break;
            default: return false;
        }
        return true;
    }
}
