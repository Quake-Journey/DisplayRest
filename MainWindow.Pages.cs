using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class MainWindow
{
    private enum Page { Displays, Pc, Gamepads, Presets, Settings, Saver, Maps, Launch, Output, Cpu, Cores, Toggle, Diagnostics, Steps, CpuApps, Commands, Battery }
    private static readonly string[] PageKeys = ["TabDisplays", "TabPc", "TabGamepads", "TabPresets", "TabSettings", "TabSaver", "TabMaps", "TabLaunch"];
    private readonly Dictionary<Control, Page> _controlPages = new();
    private Page? _buildingPage;
    private Page _page;
    private static readonly int[] UpdateHours = [1, 12, 24];
    private CommandTarget _captureTarget;
    private static long _lastCaptureId;
    private long _captureId;
    private HdrDisplays.Monitor[] _monitors = [];
    private BluetoothGamepads.Controller[] _controllers = [];

    private Control TabControl(Page page) => page == Page.Commands ? Control.CommandsOpen : Control.TabDisplays + (int)(page switch
        { Page.Output => Page.Displays, Page.Steps => Page.Presets, Page.Cpu or Page.Cores or Page.CpuApps => Page.Pc, Page.Toggle => Page.Launch, Page.Diagnostics => Page.Settings, Page.Battery => Page.Gamepads, _ => page });

    private void CreateNavigation()
    {
        (Page Page, int Width)[] tabs = [(Page.Displays, 77), (Page.Saver, 84), (Page.Pc, 86),
            (Page.Gamepads, 82), (Page.Maps, 79), (Page.Presets, 71), (Page.Launch, 52), (Page.Settings, 82)];
        int x = 12;
        foreach (var tab in tabs)
        {
            Button(TabControl(tab.Page), x, 55, tab.Width);
            x += tab.Width + 2;
        }
    }

    private void CreateHdrControls()
    {
        Label(Control.HdrHeading, 40, 520, 565, 22, Ink, _medium, Panel);
        AddCombo(Control.HdrPick, 40, 548, 282);
        Button(Control.HdrRefresh, 331, 542, 108);
        Button(Control.HdrRun, 448, 542, 162);
        Label(Control.HdrState, 40, 579, 570, 22, Muted, _small, Panel);
        AddShortcutRow(Control.HdrKey, Control.HdrCapture, Control.HdrClear, 606);
    }

    private void CreatePcControls()
    {
        _buildingPage = Page.Pc;
        Label(Control.PcHeading, 22, 101, 214, 39, Ink, _heading);
        Button(Control.CpuOpen, 243, 102, 182);
        Button(Control.CoresOpen, 432, 102, 198);
        Label(Control.PcIntro, 40, 165, 570, 48, Ink, _normal, Panel, wrap: true);
        Label(Control.PcStatus, 40, 215, 570, 30, Muted, _small, Panel, wrap: true);
        AddShortcutRow(Control.PcKey, Control.PcCapture, Control.PcClear, 256);
        Button(Control.PcRun, 40, 309, 172);
        Label(Control.IdleTitle, 40, 398, 350, 28, Ink, _medium, Panel);
        Button(Control.IdleToggle, 427, 392, 183);
        Label(Control.IdleStatus, 40, 437, 566, 53, Muted, _normal, Panel, wrap: true);
        Label(Control.IdleRepeatLabel, 40, 503, 285, 23, Ink, _normal, Panel);
        EditAt(Control.IdleRepeat, 340, 497, 108, 32, 8);
        Button(Control.IdleApply, 460, 495, 150);
        Text(Control.IdleRepeat, _settings.IdleRepeatSeconds.ToString());
        Label(Control.IdleKeyLabel, 40, 548, 565, 22, Ink, _normal, Panel);
        AddShortcutRow(Control.IdleKey, Control.IdleCapture, Control.IdleClear, 579);
    }

    private void CreateGamepadControls()
    {
        _buildingPage = Page.Gamepads;
        Label(Control.GamepadHeading, 22, 101, 380, 39, Ink, _heading);
        Button(Control.BatteryOpen, 409, 102, 221);
        Label(Control.GamepadIntro, 40, 165, 570, 52, Ink, _normal, Panel, wrap: true);
        AddCombo(Control.GamepadPick, 40, 230, 282);
        Button(Control.GamepadRefresh, 331, 223, 108);
        Button(Control.GamepadRun, 448, 223, 162);
        Label(Control.GamepadState, 40, 269, 570, 37, Muted, _small, Panel, wrap: true);
        AddShortcutRow(Control.GamepadKey, Control.GamepadCapture, Control.GamepadClear, 319);
        Label(Control.MouseModeTitle, 40, 409, 385, 24, Ink, _medium, Panel);
        Button(Control.MouseModeToggle, 447, 403, 163);
        Label(Control.MouseModeHint, 40, 450, 570, 65, Muted, _normal, Panel, wrap: true);
        AddShortcutRow(Control.MouseModeKey, Control.MouseModeCapture, Control.MouseModeClear, 522);
    }

    private void CreateSettingsControls()
    {
        _buildingPage = Page.Settings;
        Label(Control.SettingsHeading, 22, 101, 380, 39, Ink, _heading);
        Button(Control.DiagnosticsOpen, 432, 102, 198);
        CheckBox(Control.CloseToTray, 40, 158, 545, Panel);
        CheckBox(Control.StartInTray, 40, 191, 545, Panel);
        CheckBox(Control.Startup, 40, 224, 545, Panel);
        CheckBox(Control.AutoUpdate, 40, 257, 545, Panel);
        Label(Control.UpdateIntervalLabel, 40, 298, 200, 24, Ink, _normal, Panel);
        AddCombo(Control.UpdateInterval, 244, 292, 366);
        Button(Control.CheckUpdates, 40, 334, 570);
        Label(Control.UpdateState, 40, 374, 570, 48, Muted, _small, Panel, wrap: true);
        Label(Control.HelpFormatLabel, 40, 454, 200, 24, Ink, _medium, Panel);
        AddCombo(Control.HelpFormatPick, 244, 449, 366);
        Label(Control.StorageLabel, 40, 494, 200, 24, Ink, _medium, Panel);
        AddCombo(Control.StoragePick, 244, 489, 366);
        Label(Control.StoragePath, 40, 530, 570, 40, Muted, _small, Panel, wrap: true);
        Button(Control.ProjectLink, 40, 591, 270);
        Button(Control.SettingsExit, 435, 591, 175);
    }

    private void AddShortcutRow(Control field, Control capture, Control clear, int y)
    {
        Label(field, 51, y + 7, 335, 22, Accent, _normal, Field);
        Button(capture, 411, y, 103);
        Button(clear, 520, y, 90);
    }

    private void AddCombo(Control id, int x, int y, int width)
    {
        Add(id, "COMBOBOX", x, y, width, 240, TabStop | 3 | 0x00200000, Ink, Panel);
        SetWindowTheme(_controls[id], "DarkMode_Explorer", null);
    }

    private void FillCombo(Control id, IEnumerable<string> values, int selected)
    {
        nint combo = _controls[id];
        SendMessage(combo, ComboReset);
        foreach (var value in values)
            SendText(combo, ComboAdd, 0, value);
        SendMessage(combo, ComboSelect, selected);
    }

    private int ComboIndex(Control id) => (int)SendMessage(_controls[id], ComboSelected);

    private void ShowPage(Page page)
    {
        StopCapture();
        if (page == Page.Battery && !_controls.ContainsKey(Control.BatteryHeading))
        {
            CreateBatteryControls();
            _buildingPage = null;
        }
        if (page == Page.Commands && !_controls.ContainsKey(Control.CmdKind))
        {
            CreateCommandControls();
            _buildingPage = null;
            RenderCommandLanguage();
        }
        _page = page;
        InvalidateRect(_controls[Control.CommandsOpen], 0, false);
        foreach (var (id, controlPage) in _controlPages)
            ShowWindow(_controls[id], controlPage == page ? 4 : 0);
        foreach (var index in Enumerable.Range(0, PageKeys.Length))
            InvalidateRect(_controls[TabControl((Page)index)], 0, false);
        Text(Control.Status, "");
        InvalidateRect(Handle, 0, false);
        RefreshPage();
        if (page == Page.Commands) LoadCommandChoices();
        if (page == Page.Steps) ShowStepInputs(StepType);
        if (page == Page.Launch) ReadLaunchDevices();
        if (page == Page.Toggle) ReadToggleDevices();
        if (page == Page.Diagnostics && _diagnosticsText == null) RefreshDiagnostics();
    }

    private void PaintPage(nint dc)
    {
        void Card(int top, int bottom) => Rounded(dc, Bounds(22, top, 630, bottom), _outline, _panel, 12);
        void ShortcutField(int top) => Rounded(dc, Bounds(40, top, 400, top + 34), _outline, _field, 8);
        switch (_page)
        {
            case Page.Displays:
                Card(146, 337);
                Card(342, 508);
                Card(513, 647);
                ShortcutField(192);
                ShortcutField(606);
                break;
            case Page.Pc: Card(146, 369); ShortcutField(256); Card(380, 640); ShortcutField(579); break;
            case Page.Cpu: Card(146, 418); Card(430, 526); Card(539, 646); ShortcutField(586); break;
            case Page.Cores: Card(146, 301); Card(311, 554); Card(564, 646); break;
            case Page.Gamepads: Card(146, 378); ShortcutField(319); Card(389, 581); ShortcutField(522); break;
            case Page.Output:
                Card(146, 357); Card(371, 498); Card(517, 646);
                ShortcutField(440); ShortcutField(590);
                break;
            case Page.Commands: Card(146, 424); Card(434, 646); break;
            case Page.Steps: Card(146, 355); Card(365, 643); break;
            case Page.CpuApps: Card(146, 443); Card(454, 643); break;
            case Page.Presets: Card(146, 643); ShortcutField(516); break;
            case Page.Maps: Card(146, 239); Card(252, 576); ShortcutField(377); ShortcutField(462); break;
            case Page.Launch: Card(146, 250); Card(260, 644); ShortcutField(524); break;
            case Page.Toggle: Card(146, 250); Card(260, 515); ShortcutField(407); break;
            case Page.Saver: Card(146, 327); Card(337, 500); ShortcutField(440); break;
            case Page.Settings: Card(146, 424); Card(434, 574); break;
            case Page.Diagnostics: Card(146, 644); break;
            case Page.Battery: Card(146, 461); Card(472, 646); break;
        }
    }

    private void RenderPages()
    {
        SetLabels((Control.BatteryOpen, "BatteryOpen"), (Control.HelpFormatLabel, "HelpFormat"));
        SetTips((Control.BatteryOpen, "BatteryOpenTip"), (Control.HelpFormatLabel, "HelpFormatHint"),
            (Control.HelpFormatPick, "HelpFormatHint"));
        FillCombo(Control.HelpFormatPick, ["PDF", "DOCX"], (int)_settings.HelpFormat);
        for (int i = 0; i < PageKeys.Length; i++)
            Text(TabControl((Page)i), UiText.Get(PageKeys[i]));
        SetLabels(
            (Control.OpenOutput, "OutputHeading"), (Control.OutputHeading, "OutputHeading"),
            (Control.BackToDisplays, "BackToDisplays"), (Control.OutputRefresh, "Refresh"),
            (Control.SingleOutputTitle, "SingleOutput"), (Control.SingleOutputRun, "OutputApply"),
            (Control.CycleOutputTitle, "CycleOutput"), (Control.CycleOutputRun, "OutputNext"),
            (Control.MouseModeTitle, "GamepadMouse"), (Control.MouseModeHint, "MouseModeHint"),
            (Control.HdrHeading, "Hdr"), (Control.HdrRefresh, "Refresh"), (Control.HdrRun, "HdrToggle"),
            (Control.PcHeading, "TabPc"), (Control.PcIntro, "PcIntro"), (Control.PcRun, "PcRun"),
            (Control.GamepadHeading, "TabGamepads"), (Control.GamepadIntro, "GamepadIntro"),
            (Control.GamepadRefresh, "Refresh"), (Control.GamepadRun, "GamepadDisconnect"),
            (Control.UpdateIntervalLabel, "UpdateInterval"), (Control.CheckUpdates, "UpdateCheck"),
            (Control.SettingsHeading, "TabSettings"), (Control.SettingsExit, "MenuExit"));
        SetTips(
            (Control.OpenOutput, "OutputHint"), (Control.BackToDisplays, "BackToDisplays"),
            (Control.OutputList, "OutputHint"), (Control.OutputRefresh, "RefreshTip"),
            (Control.SingleOutputRun, "SingleOutputTip"), (Control.CycleOutputRun, "CycleOutputTip"),
            (Control.CycleOutputTitle, "CycleOutputTip"),
            (Control.MouseModeToggle, "MouseModeTip"), (Control.MouseModeHint, "MouseModeTip"),
            (Control.HdrPick, "HdrPickTip"), (Control.HdrRun, "HdrToggleTip"), (Control.HdrRefresh, "RefreshTip"),
            (Control.PcRun, "PcRunTip"), (Control.GamepadPick, "GamepadPickTip"),
            (Control.GamepadRun, "GamepadRunTip"), (Control.GamepadRefresh, "RefreshTip"),
            (Control.UpdateInterval, "UpdateIntervalTip"), (Control.CheckUpdates, "UpdateCheckTip"),
            (Control.SettingsExit, "SettingsExitTip"));
        FillCombo(Control.UpdateInterval, [UiText.Get("UpdateHourly"), UiText.Get("UpdateHalfDay"), UiText.Get("UpdateDaily")],
            Array.IndexOf(UpdateHours, _settings.UpdateIntervalHours));
        ShowUpdateStatus(_updateStatus);
        RenderStorage();
        RenderDiagnosticsLanguage();
        RenderMouseMode();
        SetLabels((Control.IdleTitle, "IdlePause"), (Control.IdleRepeatLabel, "IdleRepeat"),
            (Control.IdleApply, "Apply"), (Control.IdleKeyLabel, "IdleKeyLabel"));
        SetTips((Control.IdleToggle, "IdlePauseTip"), (Control.IdleRepeat, "IdleIntervalTip"), (Control.IdleApply, "IdleIntervalTip"));
        RenderIdlePauseState();
        RenderCpuLanguage();
        RenderCoreLanguage();
        RenderActionShortcuts();
        RenderSaverLanguage();
        RenderPresetLanguage();
        RenderStepLanguage();
        RenderApplicationsLanguage();
        RenderMapLanguage();
        RenderLaunchLanguage();
        RenderToggleLanguage();
        RenderHdrState();
        RenderGamepadState();
        RenderPcState();
        RefreshPage();
    }

    private void RefreshPage()
    {
        switch (_page)
        {
            case Page.Displays: RefreshPlan(); RefreshHdr(); break;
            case Page.Output: RefreshOutputs(); break;
            case Page.Pc: RenderPcState(); break;
            case Page.Cpu: RenderCpuState(); break;
            case Page.Presets: RenderPresetPreview(); break;
            case Page.Cores: RefreshCorePage(); break;
            case Page.Gamepads: RefreshGamepads(); break;
            case Page.Settings: RefreshStartup(); break;
            case Page.Battery: RenderBatteryPage(); break;
            case Page.Saver: RefreshSaver(); break;
        }
    }

    internal void RefreshActionDevices()
    {
        if (_page == Page.Displays)
            RefreshHdr();
        else if (_page == Page.Gamepads)
            RefreshGamepads();
        else if (_page == Page.Output)
            RefreshOutputs();
    }

    internal void ReportAction(string message, bool error)
    {
        var handle = _controls[Control.Status];
        _colors[handle] = (Control.Status, error ? Error : Accent, Background);
        Text(Control.Status, message);
    }

    internal void ShowUpdateStatus(UpdateStatus status)
    {
        _updateStatus = status;
        ShowNotice(Control.UpdateState, status.Key is null ? null : new(status.Key, status.Error, status.Version));
        EnableWindow(_controls[Control.CheckUpdates], !status.Busy);
    }

    private void RenderPcState()
    {
        bool allowed = PcPower.CanSleep;
        Text(Control.PcStatus, UiText.Get(allowed ? "PcSleepAvailable" : "PcSleepUnavailable"));
        EnableWindow(_controls[Control.PcRun], allowed);
    }

    internal void RenderIdlePauseState()
    {
        Text(Control.IdleToggle, UiText.Get(_settings.IdlePauseEnabled ? "IdleStop" : "IdleStart"));
        Text(Control.IdleStatus, UiText.Get(!_settings.IdlePauseEnabled ? "IdleHint" :
            _control.IdleSleepPaused ? _control.IdleSaverStatus : "IdleResumePending"));
        EnableWindow(_controls[Control.IdleApply], IdleRepeatEdited);
        if (_page == Page.Saver) RefreshSaver();
    }

    private bool IdleRepeatEdited => Read(Control.IdleRepeat) != _settings.IdleRepeatSeconds.ToString();

    private bool ApplyIdleRepeat()
    {
        if (!int.TryParse(Read(Control.IdleRepeat), out int seconds) || seconds is < 1 or > UserSettings.MaxIdleRepeat)
        {
            SetStatus("IdleIntervalTip", true);
            return false;
        }
        if (seconds != _settings.IdleRepeatSeconds && !Save(_settings with { IdleRepeatSeconds = seconds })) return false;
        Text(Control.IdleRepeat, seconds.ToString());
        EnableWindow(_controls[Control.IdleApply], false);
        return true;
    }

    internal void RenderMouseMode() =>
        Text(Control.MouseModeToggle, UiText.Get(_control.GamepadMouseEnabled ? "MouseModeDisable" : "MouseModeEnable"));

    private void RefreshHdr()
    {
        try
        {
            _monitors = HdrDisplays.Read();
            RenderHdrState();
        }
        catch (Win32Exception error)
        {
            _monitors = [];
            RenderHdrState();
            Text(Control.HdrState, UiText.Get("DeviceReadError", error.NativeErrorCode));
        }
    }

    private void RenderHdrState()
    {
        var names = new List<string> { UiText.Get("HdrAll") };
        names.AddRange(_monitors.Select(monitor => monitor.Name));
        int selected = _settings.HdrTarget is null ? 0 :
            1 + Array.FindIndex(_monitors, monitor => StringComparer.OrdinalIgnoreCase.Equals(monitor.Key, _settings.HdrTarget));
        if (selected == 0 && _settings.HdrTarget is not null)
        {
            selected = names.Count;
            names.Add(UiText.Get("PreviousDevice"));
        }
        FillCombo(Control.HdrPick, names, selected);
        var active = HdrDisplays.Select(_monitors, _settings.HdrTarget);
        if (active.Length == 0)
            Text(Control.HdrState, UiText.Get(_settings.HdrTarget is null ? "HdrUnavailable" : "HdrTargetUnavailable"));
        else
        {
            int enabled = active.Count(monitor => monitor.Enabled);
            string status = enabled == 0 ? "HdrOff" : enabled != active.Length ? "HdrMixed" :
                active.All(monitor => monitor.UsingHdr) ? "HdrOn" : "HdrConfigured";
            Text(Control.HdrState, UiText.Get(status));
        }
        EnableWindow(_controls[Control.HdrRun], active.Length != 0);
    }

    private void RefreshGamepads()
    {
        try
        {
            _controllers = BluetoothGamepads.Read();
            RenderGamepadState();
        }
        catch (Exception error) when (error is Win32Exception or DllNotFoundException or EntryPointNotFoundException)
        {
            _controllers = [];
            RenderGamepadState();
            Text(Control.GamepadState, error is Win32Exception native ? UiText.Get("DeviceReadError", native.NativeErrorCode) :
                UiText.Get("ActionUnsupported"));
        }
    }

    private void RenderGamepadState()
    {
        var names = new List<string> { UiText.Get("GamepadAll") };
        names.AddRange(_controllers.Select(device => $"{device.Name} · {device.Address & 0xFFFF:X4}"));
        int selected = _settings.GamepadTarget == 0 ? 0 :
            1 + Array.FindIndex(_controllers, device => device.Address == _settings.GamepadTarget);
        if (selected == 0 && _settings.GamepadTarget != 0)
        {
            selected = names.Count;
            names.Add(UiText.Get("PreviousDevice"));
        }
        FillCombo(Control.GamepadPick, names, selected);
        int connected = _settings.GamepadTarget == 0 ? _controllers.Length :
            _controllers.Count(device => device.Address == _settings.GamepadTarget);
        Text(Control.GamepadState, connected != 0 ? UiText.Get("GamepadConnected", connected) :
            UiText.Get(_settings.GamepadTarget == 0 ? "GamepadUnavailable" : "GamepadTargetUnavailable"));
        EnableWindow(_controls[Control.GamepadRun], connected != 0);
    }

    private bool PageCommand(Control id, uint notification)
    {
        if (id is >= Control.BatteryOpen and <= Control.BatteryState) return BatteryCommand(id, notification);
        if (id is >= Control.CommandsOpen and <= Control.CmdExplain) return CommandBuilder(id, notification);
        if (id is >= Control.DiagnosticsOpen and <= Control.DiagnosticsProbe && notification == 0)
            return DiagnosticsCommand(id);
        if (id == Control.IdleRepeat && notification == 0x0300)
        {
            EnableWindow(_controls[Control.IdleApply], IdleRepeatEdited);
            return true;
        }
        if (id == Control.StoragePick && notification == 1) { SelectStorage(); return true; }
        if (id == Control.ProjectLink && notification == 0) { OpenProject(); return true; }
        if (id == Control.ToggleOpen && notification == 0) { ShowPage(Page.Toggle); return true; }
        if (id is >= Control.ToggleBack and <= Control.ToggleSecondRate) return ToggleCommand(id, notification);
        if (id is >= Control.LaunchPick and <= Control.LaunchLink or >= Control.LaunchSource and <= Control.LaunchGameRate ||
            id is Control.LaunchRefresh or Control.LaunchMonitor or Control.LaunchCopy or Control.LaunchGameHdr or Control.LaunchHomeHdr
                or Control.LaunchGameArguments or Control.LaunchViaSteam)
            return LaunchCommand(id, notification);
        if (id is >= Control.MapPick and <= Control.MapSave)
            return MapCommand(id, notification);
        if (id >= Control.CoresOpen && id <= Control.CoresState)
            return CoreCommand(id, notification);
        if (notification == 1 && id is Control.CpuDurationMode or Control.CpuUnits)
        {
            if (id == Control.CpuUnits && uint.TryParse(Read(Control.CpuValue), out uint entered))
            {
                bool mhz = ComboIndex(id) == 1;
                if (!new CpuProfile(mhz, entered).Valid)
                    Text(Control.CpuValue, mhz ? "3000" : "75");
            }
            RenderCpuDuration();
            return true;
        }
        if (id is >= Control.StepHeading and <= Control.StepInfo) return StepCommand(id, notification);
        if (id is >= Control.AppsOpen and <= Control.AppsHint) return ApplicationsCommand(id, notification);
        if (PresetCommand(id, notification))
            return true;
        if (id == Control.HelpFormatPick && notification == 1)
        {
            int index = ComboIndex(id);
            if (index is 0 or 1) Save(_settings with { HelpFormat = (GuideFormat)index });
            return true;
        }
        if (id == Control.UpdateInterval && notification == 1)
        {
            int index = ComboIndex(id);
            if (index >= 0 && index < UpdateHours.Length)
                Save(_settings with { UpdateIntervalHours = UpdateHours[index] });
            return true;
        }
        if (id == Control.SaverTime && notification == 0x0300)
        {
            EnableWindow(_controls[Control.SaverApply], SaverTimeEdited);
            return true;
        }
        if (notification == 1 && id is Control.HdrPick or Control.GamepadPick)
        {
            int index = ComboIndex(id);
            if (id == Control.HdrPick && index >= 0 && index <= _monitors.Length)
            {
                Save(_settings with { HdrTarget = index == 0 ? null : _monitors[index - 1].Key });
                RenderHdrState();
            }
            else if (id == Control.GamepadPick && index >= 0 && index <= _controllers.Length)
            {
                Save(_settings with { GamepadTarget = index == 0 ? 0 : _controllers[index - 1].Address });
                RenderGamepadState();
            }
            return true;
        }
        if (id == Control.OutputList && notification == 1)
        {
            StopCapture();
            RenderOutputRow();
            return true;
        }
        if (notification != 0)
            return false;
        if (id is >= Control.TabDisplays and <= Control.TabLaunch)
        {
            ShowPage((Page)(id - Control.TabDisplays));
            return true;
        }
        switch (id)
        {
            case Control.IdleToggle:
                if (_settings.IdlePauseEnabled || !IdleRepeatEdited || ApplyIdleRepeat())
                    _execute(new(CommandTarget.PauseIdleSleep), false);
                return true;
            case Control.IdleApply: ApplyIdleRepeat(); return true;
            case Control.IdleCapture: BeginCapture(CommandTarget.PauseIdleSleep); return true;
            case Control.IdleClear: Save(_settings.SetShortcut(CommandTarget.PauseIdleSleep, null)); return true;
            case Control.OpenOutput: ShowPage(Page.Output); return true;
            case Control.BackToDisplays: ShowPage(Page.Displays); return true;
            case Control.OutputRefresh: RefreshOutputs(); return true;
            case Control.SingleOutputRun:
                if (SelectedScreen is { Connected: true } screen)
                    _execute(new(CommandTarget.SingleOutput, Screen: screen.Key), false);
                return true;
            case Control.CycleOutputRun: _execute(new(CommandTarget.CycleOutput), false); return true;
            case Control.MouseModeToggle: _execute(new(CommandTarget.GamepadMouse), false); return true;
            case Control.SingleOutputCapture: BeginCapture(CommandTarget.SingleOutput); return true;
            case Control.CycleOutputCapture: BeginCapture(CommandTarget.CycleOutput); return true;
            case Control.MouseModeCapture: BeginCapture(CommandTarget.GamepadMouse); return true;
            case Control.SingleOutputClear:
                if (SaveScreenShortcut(null)) RefreshOutputs();
                return true;
            case Control.CycleOutputClear: Save(_settings.SetShortcut(CommandTarget.CycleOutput, null)); return true;
            case Control.MouseModeClear: Save(_settings.SetShortcut(CommandTarget.GamepadMouse, null)); return true;
            case Control.CheckUpdates: _checkUpdates(); return true;
            case Control.SaverEnabled: ApplySaverEnabled(); return true;
            case Control.SaverApply: ApplySaverTimeout(); return true;
            case Control.BlackRun: _execute(new(CommandTarget.BlackScreen), false); return true;
            case Control.BlackCapture: BeginCapture(CommandTarget.BlackScreen); return true;
            case Control.BlackClear: Save(_settings.SetShortcut(CommandTarget.BlackScreen, null)); return true;
            case Control.SettingsExit:
                if (MessageBox(Handle, UiText.Get(_presetDirty || _mapDirty ? "SettingsConfirmExitDraft" : "SettingsConfirmExit"),
                    App.Name, 0x124) == 6)
                    _exit();
                return true;
            case Control.HdrRefresh: RefreshHdr(); return true;
            case Control.GamepadRefresh: RefreshGamepads(); return true;
            case Control.HdrRun: _execute(new(CommandTarget.Hdr), false); return true;
            case Control.PcRun: _execute(new(CommandTarget.Sleep), true); return true;
            case Control.GamepadRun: _execute(new(CommandTarget.Gamepads), false); return true;
            case Control.CpuOpen: ShowPage(Page.Cpu); return true;
            case Control.CpuBack: ShowPage(Page.Pc); return true;
            case Control.CpuApply: ApplyCpu(); return true;
            case Control.CpuRestore:
                if (_setCpu(null)) SetStatus(_cpu.Current != null ? "CpuManualRemoved" : "CpuRestored");
                return true;
            case Control.CpuCapture: BeginCapture(CommandTarget.CpuLimit); return true;
            case Control.CpuClear: Save(_settings.SetShortcut(CommandTarget.CpuLimit, null)); return true;
            case Control.HdrCapture: BeginCapture(CommandTarget.Hdr); return true;
            case Control.PcCapture: BeginCapture(CommandTarget.Sleep); return true;
            case Control.GamepadCapture: BeginCapture(CommandTarget.Gamepads); return true;
            case Control.HdrClear: Save(_settings.SetShortcut(CommandTarget.Hdr, null)); return true;
            case Control.PcClear: Save(_settings.SetShortcut(CommandTarget.Sleep, null)); return true;
            case Control.GamepadClear: Save(_settings.SetShortcut(CommandTarget.Gamepads, null)); return true;
            default: return false;
        }
    }

    private void BeginCapture(CommandTarget target, bool output = false)
    {
        bool cancel = _capturing && _captureTarget == target && _recordOutput == output;
        StopCapture();
        if (cancel)
            return;
        _captureTarget = target;
        _recordOutput = output;
        _capturing = true;
        _shortcutStatus = null;
        _captureId = ++_lastCaptureId;
        _control.Capture(Handle, _captureId, keyboardOnly: output);
        if (target != CommandTarget.Displays)
            SetStatus(output ? "MapRecordHint" : "CaptureHint");
        RenderShortcut();
        RenderActionShortcuts();
    }

    private bool ReportConflict(Shortcut shortcut, CommandId owner, bool inDisplayCard)
    {
        if (_settings.Conflict(shortcut, owner) is not { } conflict)
            return false;
        var label = conflict.Label(_settings);
        if (inDisplayCard)
            ShowNotice(Control.ShortcutStatus, _shortcutStatus = new("HotkeyInternal", true, label));
        else
            ReportAction(UiText.Get("HotkeyInternal", label), true);
        return true;
    }

    private void AcceptActionShortcut(CommandTarget target, Shortcut shortcut)
    {
        var owner = new CommandId(target, target == CommandTarget.Preset ? _editingPreset : default,
            target == CommandTarget.SingleOutput ? SelectedScreen?.Key : null);
        if (ReportConflict(shortcut, owner, inDisplayCard: false))
            return;
        var result = HotkeyRegistration.Check(Handle, shortcut);
        if (result == HotkeyCheck.InUse)
        {
            ReportAction(UiText.Get("HotkeyBusy", shortcut), error: true);
            return;
        }
        if (target == CommandTarget.Preset)
        {
            _draftShortcut = shortcut;
            RenderPresetButtons();
            RenderActionShortcuts();
        }
        else if (!(target == CommandTarget.SingleOutput ? SaveScreenShortcut(shortcut) : Save(_settings.SetShortcut(target, shortcut))))
            return;
        SetStatus(ShortcutStatusKey(result, target == CommandTarget.Preset));
    }

    private static string ShortcutStatusKey(HotkeyCheck result, bool draft = false) => result switch
    {
        HotkeyCheck.Available => "HotkeyAvailable",
        HotkeyCheck.Gamepad => draft ? "GamepadDraft" : "GamepadAssigned",
        _ => draft ? "HotkeyDraftUnverified" : "HotkeyUnverified"
    };

    private void RenderActionShortcuts()
    {
        RenderRow(CommandTarget.ToggleFormat, _toggleShortcut, Control.ToggleKey, Control.ToggleCapture, Control.ToggleClear);
        RenderRow(CommandTarget.Launch, _launchShortcut, Control.LaunchKey, Control.LaunchCapture, Control.LaunchClear);
        RenderRow(CommandTarget.PauseIdleSleep, _settings.IdlePauseShortcut, Control.IdleKey, Control.IdleCapture, Control.IdleClear);
        RenderMapRows();
        RenderRow(CommandTarget.CpuLimit, _settings.CpuShortcut, Control.CpuKey, Control.CpuCapture, Control.CpuClear);
        RenderOutputRow();
        RenderRow(CommandTarget.CycleOutput, _settings.CycleOutputShortcut, Control.CycleOutputKey, Control.CycleOutputCapture, Control.CycleOutputClear);
        RenderRow(CommandTarget.GamepadMouse, _settings.GamepadMouseShortcut, Control.MouseModeKey, Control.MouseModeCapture, Control.MouseModeClear);
        RenderRow(CommandTarget.Hdr, _settings.HdrShortcut, Control.HdrKey, Control.HdrCapture, Control.HdrClear);
        RenderRow(CommandTarget.BlackScreen, _settings.BlackScreenShortcut, Control.BlackKey, Control.BlackCapture, Control.BlackClear);
        RenderRow(CommandTarget.Sleep, _settings.SleepShortcut, Control.PcKey, Control.PcCapture, Control.PcClear);
        RenderRow(CommandTarget.Gamepads, _settings.GamepadShortcut, Control.GamepadKey, Control.GamepadCapture, Control.GamepadClear);
        RenderRow(CommandTarget.Preset, _draftShortcut, Control.PresetKey, Control.PresetCapture, Control.PresetClear);
    }

    private void RenderRow(CommandTarget target, Shortcut? key, Control field, Control capture, Control clear, bool output = false)
    {
        bool waiting = _capturing && _captureTarget == target && _recordOutput == output;
        Text(field, waiting ? UiText.Get("HotkeyWaiting") : key?.ToString() ?? UiText.Get("HotkeyNone"));
        Text(capture, UiText.Get(waiting ? "Cancel" : key is null ? "HotkeyAssign" : "HotkeyChange"));
        Text(clear, UiText.Get("ClearHotkey"));
        SetTips((field, "ActionHotkeyTip"), (capture, waiting ? "CancelTip" : "CaptureTip"), (clear, "ActionClearHotkeyTip"));
        EnableWindow(_controls[clear], key is not null && !waiting);
    }
}
