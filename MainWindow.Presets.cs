using System;
using System.Linq;
using System.Collections.Generic;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class MainWindow
{
    private readonly List<PresetStep> _steps = new();
    private Guid _editingPreset;
    private Shortcut? _draftShortcut;
    private bool _presetEditor, _presetDirty;

    private void CreatePresetControls()
    {
        _buildingPage = Page.Presets;
        Label(Control.PresetsHeading, 22, 101, 608, 39, Ink, _heading);
        Label(Control.PresetCount, 40, 158, 565, 19, Muted, _small, Panel);
        AddCombo(Control.PresetPick, 40, 189, 274);
        Button(Control.PresetNew, 324, 183, 88);
        Button(Control.PresetDelete, 421, 183, 88);
        Button(Control.PresetRun, 518, 183, 92);
        Label(Control.PresetNameLabel, 40, 231, 570, 19, Ink, _normal, Panel);
        EditAt(Control.PresetName, 40, 251, 570, 30, RestPreset.MaxName);
        Label(Control.PresetDescriptionLabel, 40, 287, 570, 19, Ink, _normal, Panel);
        EditAt(Control.PresetDescription, 40, 308, 570, 53, RestPreset.MaxDescription, multiline: true);
        Label(Control.PresetActions, 40, 371, 380, 22, Ink, _medium, Panel);
        Button(Control.PresetEdit, 430, 366, 180);
        Add(Control.PresetPreview, "LISTBOX", 40, 405, 570, 100, TabStop | 0x00A00101, Ink, Field);
        SetWindowTheme(_controls[Control.PresetPreview], "DarkMode_Explorer", null);
        AddShortcutRow(Control.PresetKey, Control.PresetCapture, Control.PresetClear, 516);
        EditAt(Control.PresetArgs, 40, 561, 452, 29, 256);
        SendMessage(_controls[Control.PresetArgs], 0x00CF, 1);
        Button(Control.PresetCopy, 502, 558, 108);
        Button(Control.PresetLink, 40, 599, 230);
        Button(Control.PresetSave, 425, 599, 185);
    }

    private void RenderPresetLanguage()
    {
        SetLabels(
            (Control.PresetsHeading, "TabPresets"), (Control.PresetNew, "PresetNew"), (Control.PresetDelete, "PresetDelete"),
            (Control.PresetRun, "PresetRun"), (Control.PresetNameLabel, "PresetName"), (Control.PresetDescriptionLabel, "PresetDescription"),
            (Control.PresetEdit, "EditSteps"), (Control.PresetSave, "PresetSave"),
            (Control.PresetCopy, "LaunchCopy"), (Control.PresetLink, "LaunchLink"));
        SetTips(
            (Control.PresetPick, "PresetPickTip"), (Control.PresetNew, "PresetNewTip"), (Control.PresetDelete, "PresetDeleteTip"),
            (Control.PresetRun, "PresetRunTip"), (Control.PresetName, "PresetNameTip"), (Control.PresetDescription, "PresetDescriptionTip"),
            (Control.PresetSave, "PresetSaveTip"), (Control.PresetEdit, "StepsHint"),
            (Control.PresetPreview, "StepsHint"), (Control.PresetArgs, "LaunchArgsTip"),
            (Control.PresetCopy, "PresetCopyTip"));
        RenderPresetList();
    }

    private void RenderPresetList()
    {
        var presets = _settings.PresetList;
        Text(Control.PresetCount, UiText.Get("PresetCount", presets.Length));
        int selected = _editingPreset == Guid.Empty ? 0 : 1 + Array.FindIndex(presets, preset => preset.Id == _editingPreset);
        string placeholder = _presetEditor && _editingPreset == Guid.Empty ? UiText.Get("PresetDraft") : UiText.Get("PresetPick");
        FillCombo(Control.PresetPick, presets.Select(preset => preset.Name).Prepend(placeholder), selected);
        RenderPresetButtons();
    }

    private void RenderPresetButtons()
    {
        var saved = _settings.FindPreset(_editingPreset);
        bool existing = _presetEditor && saved != null;
        _presetDirty = _presetEditor && (_draftShortcut != saved?.Shortcut ||
            Read(Control.PresetName).Trim() != (saved?.Name ?? "") ||
            Read(Control.PresetDescription).Trim() != (saved?.Description ?? "") ||
            !_steps.SequenceEqual(saved?.Sequence ?? []));
        EnableWindow(_controls[Control.PresetNew], _settings.PresetList.Length < RestPreset.Limit);
        EnableWindow(_controls[Control.PresetDelete], existing);
        EnableWindow(_controls[Control.PresetRun], existing && !_presetDirty);
        EnableWindow(_controls[Control.PresetSave], _presetEditor && _presetDirty);
        EnableWindow(_controls[Control.PresetEdit], _presetEditor);
        EnableWindow(_controls[Control.PresetLink], existing && !_presetDirty);
        EnableWindow(_controls[Control.PresetCopy], existing && !_presetDirty);
        string args = existing && !_presetDirty ? saved!.Arguments : "";
        Text(Control.PresetArgs, args);
        SetTip(Control.PresetLink, UiText.Get("PresetLinkTip", "PCRest.exe " + args));
        EnableWindow(_controls[Control.PresetName], _presetEditor);
        EnableWindow(_controls[Control.PresetDescription], _presetEditor);
        EnableWindow(_controls[Control.PresetCapture], _presetEditor);
        EnableWindow(_controls[Control.PresetClear], _presetEditor && _draftShortcut is not null && !_capturing);
        RenderPresetPreview();
    }

    private void RenderPresetPreview()
    {
        Text(Control.PresetActions, UiText.Get("StepsCount", _steps.Count));
        var list = _controls[Control.PresetPreview];
        SendMessage(list, 0x0184);
        if (_steps.Count == 0) SendText(list, 0x0180, 0, UiText.Get(_presetEditor ? "StepsEmpty" : "PresetEmpty"));
        else FillSteps(list);
    }

    private void LoadPreset(RestPreset? preset, bool draft = false)
    {
        StopCapture();
        bool previous = _updating;
        _updating = true;
        _editingPreset = preset?.Id ?? Guid.Empty;
        _draftShortcut = preset?.Shortcut;
        _presetEditor = preset is not null || draft;
        Text(Control.PresetName, preset?.Name ?? "");
        Text(Control.PresetDescription, preset?.Description ?? "");
        _steps.Clear();
        if (preset != null) _steps.AddRange(preset.Sequence);
        _updating = previous;
        RenderActionShortcuts();
        RenderPresetList();
    }

    private bool ConfirmDiscardDraft() => !_presetDirty ||
        MessageBox(Handle, UiText.Get("PresetDiscard"), App.Name, 0x124) == 6;

    private void SavePreset()
    {
        if (!_presetEditor)
            return;
        var name = Read(Control.PresetName).Trim();
        var description = Read(Control.PresetDescription).Trim();
        var idToSave = _editingPreset == Guid.Empty ? Guid.NewGuid() : _editingPreset;
        var preset = new RestPreset(idToSave, name, description, RestAction.None, HdrMode.Toggle, _draftShortcut, _steps.ToArray());
        if (!preset.IsValid())
        {
            SetStatus("PresetInvalid", error: true);
            return;
        }
        if (_steps.Any(step => step.Action == RestAction.Game && _settings.FindLaunch(step.Profile) == null))
        {
            SetStatus("LaunchMissing", error: true);
            return;
        }
        if (_settings.PresetList.Any(existing => existing.Id != idToSave &&
            StringComparer.OrdinalIgnoreCase.Equals(existing.Name, name)))
        {
            SetStatus("PresetNameConflict", error: true);
            return;
        }
        if (_draftShortcut is { } key)
        {
            if (ReportConflict(key, new(CommandTarget.Preset, idToSave), inDisplayCard: false))
                return;
            if (HotkeyRegistration.Check(Handle, key) == HotkeyCheck.InUse)
            {
                ReportAction(UiText.Get("HotkeyBusy", key), true);
                return;
            }
        }
        var existingPresets = _settings.PresetList;
        if (_editingPreset == Guid.Empty && existingPresets.Length >= RestPreset.Limit)
        {
            SetStatus("PresetLimit", error: true);
            return;
        }
        var updated = _editingPreset == Guid.Empty ? [.. existingPresets, preset] :
            existingPresets.Select(existing => existing.Id == idToSave ? preset : existing).ToArray();
        if (Save(_settings with { Presets = updated }))
            LoadPreset(preset);
    }

    private void DeletePreset()
    {
        if (_settings.FindPreset(_editingPreset) is not { } preset ||
            MessageBox(Handle, UiText.Get("PresetConfirmDelete", preset.Name), App.Name, 0x124) != 6)
            return;
        var remaining = _settings.PresetList.Where(existing => existing.Id != _editingPreset).ToArray();
        if (Save(_settings with { Presets = remaining }))
            LoadPreset(null);
    }

    private bool PresetCommand(Control id, uint notification)
    {
        if (id == Control.PresetPick && notification == 1)
        {
            int index = ComboIndex(id) - 1;
            if (ConfirmDiscardDraft())
                LoadPreset(index >= 0 && index < _settings.PresetList.Length ? _settings.PresetList[index] : null);
            else
                RenderPresetList();
            return true;
        }
        if (_presetEditor && id is Control.PresetName or Control.PresetDescription && notification == 0x0300)
        {
            RenderPresetButtons();
            return true;
        }
        if (_presetEditor && (id == Control.PresetEdit && notification == 0 || id == Control.PresetPreview && notification == 2))
        {
            int index = (int)SendMessage(_controls[Control.PresetPreview], 0x188);
            ShowPage(Page.Steps);
            RefreshSteps(Math.Max(0, index));
            return true;
        }
        if (notification != 0)
            return false;
        switch (id)
        {
            case Control.PresetNew:
                if (_settings.PresetList.Length < RestPreset.Limit && ConfirmDiscardDraft())
                    LoadPreset(null, draft: true);
                return true;
            case Control.PresetDelete: DeletePreset(); return true;
            case Control.PresetRun:
                if (!_presetDirty && _editingPreset != Guid.Empty)
                    _execute(new(CommandTarget.Preset, _editingPreset), true);
                return true;
            case Control.PresetCapture:
                if (_presetEditor)
                    BeginCapture(CommandTarget.Preset);
                return true;
            case Control.PresetClear:
                _draftShortcut = null;
                RenderActionShortcuts();
                RenderPresetButtons();
                return true;
            case Control.PresetCopy:
                SendMessage(_controls[Control.PresetArgs], 0x00B1, 0, -1);
                SendMessage(_controls[Control.PresetArgs], 0x0301);
                return true;
            case Control.PresetLink:
                if (!_presetDirty && _settings.FindPreset(_editingPreset) is { } saved)
                {
                    try
                    {
                        string path = TaskbarMenu.CreateShortcut(saved.Name, saved.Arguments,
                            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
                        ReportAction(UiText.Get("LaunchLinkCreated", path), false);
                    }
                    catch (Exception e) { ReportAction(LaunchProfile.Error(e), true); }
                }
                return true;
            case Control.PresetSave: SavePreset(); return true;
            default: return false;
        }
    }
}
