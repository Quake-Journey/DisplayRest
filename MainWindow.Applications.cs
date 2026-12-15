using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class MainWindow
{
    private readonly List<string> _watchedFiles = new();

    private bool ApplicationsEdited => IsChecked(Control.AppsEnabled) != (_settings.CpuApplications?.Enabled == true) ||
        !_watchedFiles.SequenceEqual(_settings.CpuApplications?.Paths ?? [], CoreRule.Paths) ||
        (_settings.CpuApplications is { } saved && (Read(Control.AppsValue) != saved.Limit.Value.ToString() ||
            saved.Limit.MHz != (ComboIndex(Control.AppsUnits) == 1)));

    private void CreateApplicationControls()
    {
        _buildingPage = Page.CpuApps;
        Label(Control.AppsHeading, 22, 101, 390, 39, Ink, _heading);
        Button(Control.AppsBack, 429, 102, 201);
        CheckBox(Control.AppsEnabled, 40, 166, 568, Panel);
        Add(Control.AppsFiles, "LISTBOX", 40, 206, 570, 159, TabStop | 0x00B00101, Ink, Field);
        SetWindowTheme(_controls[Control.AppsFiles], "DarkMode_Explorer", null);
        Button(Control.AppsAdd, 40, 385, 275);
        Button(Control.AppsRemove, 326, 385, 284);
        Label(Control.AppsLimit, 40, 469, 570, 23, Ink, _medium, Panel);
        EditAt(Control.AppsValue, 40, 497, 144, 30, 5);
        AddCombo(Control.AppsUnits, 199, 498, 411);
        Label(Control.AppsHint, 40, 539, 570, 51, Muted, _small, Panel, wrap: true);
        Button(Control.AppsSave, 410, 595, 200);
        var rule = _settings.CpuApplications;
        if (rule != null) _watchedFiles.AddRange(rule.Paths);
        Check(Control.AppsEnabled, rule?.Enabled == true);
        Text(Control.AppsValue, (rule?.Limit ?? _settings.Cpu ?? new CpuProfile()).Value.ToString());
    }

    private void RenderApplicationsLanguage()
    {
        SetLabels((Control.AppsOpen, "AppsOpen"), (Control.AppsHeading, "AppsHeading"),
            (Control.AppsBack, "AppsBack"), (Control.AppsEnabled, "AppsEnabled"),
            (Control.AppsAdd, "CoreAdd"), (Control.AppsRemove, "CoreRemove"), (Control.AppsLimit, "CpuValue"),
            (Control.AppsHint, "AppsHint"), (Control.AppsSave, "Apply"));
        SetTips((Control.AppsOpen, "AppsHint"), (Control.AppsEnabled, "AppsHint"), (Control.AppsFiles, "AppsFilesTip"),
            (Control.AppsAdd, "AppsFilesTip"), (Control.AppsRemove, "AppsRemoveTip"), (Control.AppsUnits, "CpuValueTip"),
            (Control.AppsValue, "CpuValueTip"), (Control.AppsSave, "AppsApplyTip"), (Control.AppsBack, "AppsBack"));
        int units = ComboIndex(Control.AppsUnits);
        FillCombo(Control.AppsUnits, [UiText.Get("CpuPercent"), UiText.Get("CpuMHz")],
            units >= 0 ? units : (_settings.CpuApplications?.Limit ?? _settings.Cpu)?.MHz == true ? 1 : 0);
        RefreshFiles(0);
    }

    private void RefreshFiles(int index)
    {
        var list = _controls[Control.AppsFiles];
        SendMessage(list, 0x0184);
        int width = 0;
        foreach (var path in _watchedFiles)
        {
            string label = $"{Path.GetFileName(path)}    ·    {path}";
            SendText(list, 0x0180, 0, label);
            width = Math.Max(width, label.Length * Px(10));
        }
        SendMessage(list, 0x0194, width);
        SendMessage(list, 0x0186, Math.Min(index, _watchedFiles.Count - 1));
        EnableWindow(_controls[Control.AppsRemove], _watchedFiles.Count > 0);
    }

    private bool ApplicationsCommand(Control id, uint notification)
    {
        if (id == Control.AppsUnits && notification == 1) { AdjustUnits(id, Control.AppsValue); return true; }
        if (notification != 0) return false;
        switch (id)
        {
            case Control.AppsOpen: ShowPage(Page.CpuApps); break;
            case Control.AppsBack: ShowPage(Page.Cpu); break;
            case Control.AppsAdd:
                try
                {
                    if (PickFile() is { } path && PresetStep.IsExecutable(path))
                    {
                        if (_watchedFiles.Count == 0) Check(Control.AppsEnabled, true);
                        if (!_watchedFiles.Contains(path, CoreRule.Paths)) _watchedFiles.Add(path);
                        RefreshFiles(_watchedFiles.FindIndex(p => CoreRule.Paths.Equals(p, path)));
                    }
                }
                catch (Exception e) { ReportAction(LaunchProfile.Error(e), true); }
                break;
            case Control.AppsRemove:
                int i = (int)SendMessage(_controls[Control.AppsFiles], 0x0188);
                if (i < 0) break;
                _watchedFiles.RemoveAt(i);
                if (_watchedFiles.Count == 0) Check(Control.AppsEnabled, false);
                RefreshFiles(i);
                break;
            case Control.AppsSave:
                bool enabled = IsChecked(Control.AppsEnabled);
                if (enabled && _watchedFiles.Count == 0) { SetStatus("AppsEmpty", true); break; }
                uint.TryParse(Read(Control.AppsValue), out var value);
                var limit = new CpuProfile(ComboIndex(Control.AppsUnits) == 1, value);
                if (_watchedFiles.Count > 0 && !limit.Valid)
                {
                    if (enabled) { SetStatus("CpuLimitInvalid", true); break; }
                    // Turning a rule off must remain possible while the amount field is empty.
                    limit = _settings.CpuApplications?.Limit ?? new CpuProfile();
                    Text(Control.AppsValue, limit.Value.ToString());
                    SendMessage(_controls[Control.AppsUnits], ComboSelect, limit.MHz ? 1 : 0);
                }
                Save(_settings with { CpuApplications = _watchedFiles.Count == 0 ? null : new(limit, _watchedFiles.ToArray(), enabled) });
                break;
            default: return false;
        }
        return true;
    }
}
