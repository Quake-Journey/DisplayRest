using System;
using System.Globalization;
using System.Linq;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class MainWindow
{
    private CpuProfile _cpuEditorBaseline = new();

    private void CreateCpuControls()
    {
        _buildingPage = Page.Cpu;
        Label(Control.CpuHeading, 22, 101, 385, 39, Ink, _heading);
        Button(Control.CpuBack, 426, 102, 204);
        Label(Control.CpuValueLabel, 40, 165, 570, 25, Ink, _medium, Panel);
        EditAt(Control.CpuValue, 40, 202, 205, 32, 5);
        AddCombo(Control.CpuUnits, 259, 203, 351);
        Label(Control.CpuTimeLabel, 40, 256, 570, 25, Ink, _medium, Panel);
        AddCombo(Control.CpuDurationMode, 40, 291, 298);
        EditAt(Control.CpuTime, 353, 289, 102, 32, 10);
        Label(Control.CpuTimeHint, 465, 294, 145, 22, Muted, _normal, Panel);
        Button(Control.CpuApply, 40, 358, 156);
        Button(Control.CpuRestore, 206, 358, 200);
        Button(Control.AppsOpen, 416, 358, 194);
        Label(Control.CpuState, 40, 452, 570, 63, Ink, _normal, Panel, wrap: true);
        Label(Control.CpuKeyLabel, 40, 550, 570, 24, Ink, _medium, Panel);
        AddShortcutRow(Control.CpuKey, Control.CpuCapture, Control.CpuClear, 586);
        // A standalone preset may have left a different active limit. The initially
        // displayed values are not an unsaved edit and must not block an update.
        var profile = _cpuEditorBaseline = _cpu.Manual ?? _settings.Cpu ?? new CpuProfile();
        Text(Control.CpuValue, profile.Value.ToString(CultureInfo.InvariantCulture));
        Text(Control.CpuTime, (profile.Minutes == 0 ? 30u : profile.Minutes).ToString(CultureInfo.InvariantCulture));
    }

    private void RenderCpuLanguage()
    {
        SetLabels((Control.CpuOpen, "CpuTitle"), (Control.CpuHeading, "CpuTitle"), (Control.CpuBack, "CpuBack"),
            (Control.CpuValueLabel, "CpuValue"), (Control.CpuTimeLabel, "CpuDuration"), (Control.CpuTimeHint, "CpuMinutes"),
            (Control.CpuApply, "Apply"), (Control.CpuRestore, "CpuRestore"), (Control.CpuKeyLabel, "CpuToggle"));
        SetTips((Control.CpuOpen, "CpuValueTip"), (Control.CpuValue, "CpuValueTip"), (Control.CpuUnits, "CpuValueTip"),
            (Control.CpuDurationMode, "CpuTimeTip"), (Control.CpuTime, "CpuTimeTip"), (Control.CpuApply, "CpuValueTip"),
            (Control.CpuRestore, "CpuRestoreTip"), (Control.CpuBack, "CpuBack"));
        var p = _cpu.Manual ?? _settings.Cpu ?? new CpuProfile();
        int units = ComboIndex(Control.CpuUnits), duration = ComboIndex(Control.CpuDurationMode);
        FillCombo(Control.CpuUnits, [UiText.Get("CpuPercent"), UiText.Get("CpuMHz")], units < 0 ? (p.MHz ? 1 : 0) : units);
        FillCombo(Control.CpuDurationMode, [UiText.Get("CpuManual"), UiText.Get("CpuTimed")],
            duration < 0 ? (p.Minutes == 0 ? 0 : 1) : duration);
        RenderCpuDuration();
        RenderCpuState();
    }

    private void RenderCpuDuration() => EnableWindow(_controls[Control.CpuTime], ComboIndex(Control.CpuDurationMode) == 1);

    private bool CpuEdited => !TryReadCpu(out var p) || p != _cpuEditorBaseline;

    internal void RenderCpuState()
    {
        var state = _cpu.Current;
        EnableWindow(_controls[Control.CpuRestore], _cpu.Manual != null || state?.Pending == true);
        if (state == null || state.Pending)
        {
            Text(Control.CpuState, UiText.Get(state == null ? "CpuOff" : "CpuPending"));
            return;
        }
        try
        {
            string value = string.Join(" + ", _cpu.EffectiveLimits.DefaultIfEmpty(state.Profile)
                .Select(p => p.Value + (p.MHz ? " " + UiText.Get("CpuMHz") : "%")));
            string duration = state.Until is { } end ? UiText.Get("CpuUntil", end.LocalDateTime.ToString("g")) : UiText.Get("CpuManual");
            if (_cpu.Combined)
                duration = UiText.Get("CpuCombined") + (state.Until != null ? "\r\n" + UiText.Get("CpuManualEnd", duration) : "");
            else if (state.Temporary) duration = UiText.Get(_cpu.InPreset ? "CpuPresetActive" : "CpuAppsActive");
            string scheme = PowerPlan.ReadName(state.Scheme);
            if (state.Scheme != PowerPlan.ActiveId()) scheme = UiText.Get("CpuInactiveScheme", scheme);
            Text(Control.CpuState, $"{scheme} · {value}\r\n{duration}");
        }
        catch (Exception e) when (CpuLimit.IsError(e)) { Text(Control.CpuState, CpuLimit.ErrorText(e)); }
    }

    private bool TryReadCpu(out CpuProfile profile)
    {
        uint minutes = 0;
        bool valueOK = uint.TryParse(Read(Control.CpuValue).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value);
        bool timeOK = ComboIndex(Control.CpuDurationMode) == 0 || (uint.TryParse(Read(Control.CpuTime).Trim(),
            NumberStyles.None, CultureInfo.InvariantCulture, out minutes) && minutes > 0);
        profile = new(ComboIndex(Control.CpuUnits) == 1, value, minutes);
        return valueOK && timeOK && profile.Valid;
    }

    private void ApplyCpu()
    {
        if (!TryReadCpu(out var profile)) { SetStatus("CpuInvalid", true); return; }
        if (_setCpu(profile) && Save(_settings with { Cpu = profile }))
        {
            _cpuEditorBaseline = profile;
            SetStatus("CpuApplied");
        }
    }
}
