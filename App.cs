using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class App
{
    internal const string Name = "PC Rest";
    private const string Instance = @"Local\DisplayRest-23E24AF4-B771-4A7E-A2C6-3B7753BD5680";
    internal const string AppId = "DisplayRest.DisplayRest";
    private const int ProcessActions = AppMessage + 1;
    private const int TrayCallback = AppMessage + 2;
    private const int OpenCommand = 1;
    private const int ToggleCommand = 2;
    private const int IdlePauseCommand = 4;
    private const int ExitCommand = 3;
    private const int StopPresetCommand = 5;
    private const int FirstPresetCommand = 20;

    private readonly ConcurrentQueue<Action> _messages = new();
    private UserSettings _settings = new();
    private NativeWindow _host = null!;
    private DisplayControl _control = null!;
    private MainWindow? _window;
    private BlackScreen? _blackScreen;
    private int _taskbarCreated;
    private bool _displaysOff;
    private bool _settingsError;
    private bool _taskbarIdSet;
    private bool _jumpListApplied;
    private bool _exitRequested;
    private bool _showingDuplicateWarning;
    private AutomaticUpdate? _updates;
    private MainWindow.UpdateWindow? _updateWindow;
    private bool _updatingApp;
    private bool _runningActions;
    private readonly CpuLimit _cpu = new();
    private readonly CoreRule _coreRule = new();
    private string? _coreRuleError;
    private string? _lastCpuError;

    [STAThread]
    private static int Main(string[] args)
    {
        UiText.Use(LanguagePreference.System);
        PresetCommand? command = null;
        if (args.Length != 0 && args[0].Equals(LaunchProfile.ExecuteOption, StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length > 1 && args[1].Equals("game-profile", StringComparison.OrdinalIgnoreCase))
                return LaunchProfile.Run(args);
            command = PresetCommand.Parse(args);
            if (command == null) return LaunchProfile.ReportCommandError(UiText.Get("PresetUsage"), 2);
        }
        if (args is ["--launch-profile" or "--toggle-monitor", _])
            return LaunchProfile.Run(args);
        if (args is ["--fetch-help", "ru" or "en" or "all"] or ["--fetch-help", "ru" or "en" or "all", "pdf" or "docx"])
        {
            UserGuide.Format = args.Length == 3 && args[2] == "docx" ? GuideFormat.Docx : GuideFormat.Pdf;
            return UpdateWorker.FetchHelp(args[1]);
        }
        if (args is ["--check-update"] or ["--check-update", "--notes"])
            return UpdateWorker.Check(notes: args.Length == 2);
        if (args.Length != 0 && args[0] == "--update-worker")
            return UpdateWorker.Run(Instance, args);
        if (command == null && args.Contains("--exit", StringComparer.OrdinalIgnoreCase))
        {
            if (EventWaitHandle.TryOpenExisting(Instance + "-exit", out var signal))
            {
                using (signal)
                    signal.Set();
            }
            return 0;
        }
        bool resume = command != null || args.Contains("--resume-tray", StringComparer.OrdinalIgnoreCase);
        if ((!resume || command != null) && EventWaitHandle.TryOpenExisting(AutomaticUpdate.InstallName(Instance), out var installing))
        {
            using (installing)
            {
                if (!installing.WaitOne(15000))
                    return 1;
            }
        }
        using var open = new EventWaitHandle(false, EventResetMode.AutoReset, Instance + "-open");
        using var instance = new Mutex(false, Instance, out bool primary);
        // Version 1.0's existing startup registration uses --tray.
        bool loginStartup = args.Contains("--tray", StringComparer.OrdinalIgnoreCase);
        if (!primary)
        {
            if (command != null) return command.Send();
            if (!loginStartup && !resume)
                open.Set();
            return 0;
        }
        using var exit = new EventWaitHandle(false, EventResetMode.AutoReset, Instance + "-exit");
        return new App().Run(open, exit, resume, command);
    }

    private int Run(EventWaitHandle open, EventWaitHandle exit, bool resume, PresetCommand? command)
    {
        try { _settings = UserSettings.Load(); }
        catch (Exception error) when (ProfileStore.IsError(error))
        {
            _settingsError = true;
        }

        UiText.Use(_settings.Language);
        UserGuide.Format = _settings.HelpFormat;
        if (command != null && command.Resolve(_settings) == null) return command.Error(2);
        _taskbarIdSet = SetCurrentProcessExplicitAppUserModelID(AppId) == 0;
        try
        {
            using var host = new NativeWindow("DisplayRest.Host", HostMessage);
            _host = host;
            using var control = new DisplayControl(_settings, Post);
            _control = control;
            _control.ShortcutCaptured += (shortcut, id) => _window?.AcceptShortcut(shortcut, id);
            _control.CommandPressed += command => Execute(command, confirm: false);
            _control.MapSendFailed += () => ShowActionFailure(UiText.Get("MapSendFailed"));
            _control.GamepadMouseChanged += () => _window?.RenderMouseMode();
            _control.IdlePauseChanged += failed =>
            {
                _window?.RenderIdlePauseState();
                if (failed) ShowActionFailure(UiText.Get("IdlePauseError"));
            };
            _control.BlackScreenDismissed += CloseBlackScreen;
            _control.DisplayChanged += off =>
            {
                _displaysOff = off;
                _window?.DisplayChanged(off);
            };

            _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            TrayIcon(0);
            if (_settings.TrayBattery is { Style: not BatteryStyle.Off }) ConfigureBattery();
            var openWait = ThreadPool.RegisterWaitForSingleObject(open, (_, _) => Post(ShowDuplicateWarning), null, Timeout.Infinite, false);
            var exitWait = ThreadPool.RegisterWaitForSingleObject(exit, (_, _) => Post(Exit), null, Timeout.Infinite, false);
            try
            {
                ConfigureUpdateTimer();
                PollCpu();
                PollApplications();
                PollCoreRule();
                if (command != null) QueueCommand(command);
                if (!resume && !_settings.StartInTray)
                    OpenWindow();
                if (resume && command == null)
                {
                    SetTimer(_host.Handle, 3, 10000);
                    UserGuide.AfterUpdate();
                }
                NativeWindow.Pump(() => _blackScreen is null ? _window?.Handle ?? 0 : 0,
                    message => _updateWindow?.FilterMessage(message) == true ||
                        (_blackScreen is null && _window?.FilterMessage(message) == true));
            }
            finally
            {
                exitWait.Unregister(null);
                openWait.Unregister(null);
                ClearAutomaticLimits();
                if (!_updatingApp && _cpu.Current is { Until: not null })
                    ChangeCpu(null);
                _updateWindow?.Dispose();
                _updates?.Dispose();
                CloseBlackScreen();
                DestroySettingsWindow();
                KillTimer(_host.Handle, BatteryTimer);
                TrayIcon(2);
            }
            return 0;
        }
        catch (Win32Exception error)
        {
            MessageBox(0, UiText.Get("DisplayControlError", error.NativeErrorCode), Name, 0x10);
            return 1;
        }
    }

    private void Post(Action action)
    {
        _messages.Enqueue(action);
        PostMessage(_host.Handle, ProcessActions);
    }

    private nint? HostMessage(nint window, int message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case PresetCommand.CopyData:
                return PresetCommand.Receive(lParam) is { } cmd ? QueueCommand(cmd) : 0;
            case TimerMessage when wParam == 8:
                KillTimer(window, 8);
                if (_window == null && _presetCancellation == null)
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                return 0;
            case TimerMessage when wParam == BatteryTimer:
                ReadBattery();
                return 0;
            case TimerMessage when wParam == 7:
                PollApplications();
                return 0;
            case 0x007E: // WM_DISPLAYCHANGE
            case 0x0219 when wParam == 7: // DBT_DEVNODES_CHANGED
                MonitorModeCache.TopologyChanged();
                SetTimer(window, 6, 650);
                return 0;
            case TimerMessage when wParam == 6:
                KillTimer(window, 6);
                MonitorModeCache.DiscoverConnected();
                ReadBattery();
                return 0;
            case ProcessActions:
                while (!_exitRequested && _messages.TryDequeue(out var action))
                    action();
                return 0;
            case TrayCallback:
                if (lParam is 0x0202 or 0x0203)
                    OpenWindow();
                else if (lParam is 0x0205 or 0x007B)
                    TrayMenu();
                return 0;
            case CloseMessage:
                Exit();
                return 0;
            case TimerMessage when wParam == 2:
                // The next check is armed after polling or when the user answers the offer.
                KillTimer(window, 2);
                if (_updates?.Poll() is uint delay && delay != 0 && !_exitRequested)
                    SetTimer(window, 2, delay);
                return 0;
            case TimerMessage when wParam == 3:
                KillTimer(window, 3);
                AutomaticUpdate.CleanWorkerCopy();
                return 0;
            case TimerMessage when wParam == 4:
            case 0x001E: // WM_TIMECHANGE
            case PowerBroadcast when wParam is 7 or 18: // Resume
                PollCpu();
                return 0;
            case TimerMessage when wParam == 5:
                PollCoreRule();
                return 0;
            case 0x0016 when wParam != 0: // WM_ENDSESSION
                Exit();
                return 0;
            default:
                if (_taskbarCreated != 0 && message == _taskbarCreated)
                    TrayIcon(0);
                return null;
        }
    }

    private void TrayIcon(uint operation)
    {
        nint custom = operation == 2 ? 0 : _chargeIcon?.Create() ?? 0;
        var data = new NotifyIconData
        {
            Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NotifyIconData>(),
            Window = _host.Handle,
            Id = 1,
            Flags = 7, // callback, icon, tooltip
            Callback = TrayCallback,
            Icon = custom != 0 ? custom : NativeWindow.Icon,
            Tip = _trayTip
        };
        try { ShellNotifyIcon(operation, ref data); }
        finally { if (custom != 0) ChargeIcon.DestroyIcon(custom); }
    }

    private void ShowActionFailure(string message)
    {
        if (_window is { } window)
        {
            window.ReportAction(message, error: true);
            return;
        }
        var data = new NotifyIconData
        {
            Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NotifyIconData>(),
            Window = _host.Handle,
            Id = 1,
            Flags = 0x10, // NIF_INFO
            Info = message[..Math.Min(message.Length, 255)],
            InfoTitle = Name,
            InfoFlags = 2
        };
        ShellNotifyIcon(1, ref data);
    }

    private void Execute(CommandId command, bool confirm)
    {
        if (_exitRequested)
            return;
        if (command.Target is CommandTarget.Launch or CommandTarget.ToggleFormat)
        {
            try { LaunchProfile.Start(command); }
            catch (Exception e) when (e is Win32Exception or IOException) { ShowActionFailure(e.Message); }
            return;
        }
        if (command.Target == CommandTarget.PauseIdleSleep)
        {
            SavePreferences(_settings with { IdlePauseEnabled = !_settings.IdlePauseEnabled });
            return;
        }
        if (command.Target == CommandTarget.CpuLimit)
        {
            ChangeCpu(_cpu.Manual == null ? _settings.Cpu ?? new CpuProfile() : null);
            return;
        }
        if (command.Target == CommandTarget.GamepadMouse)
        {
            _control.ToggleGamepadMouse();
            return;
        }
        if (command.Target == CommandTarget.Preset && _settings.FindPreset(command.Preset)?.Steps is { } steps)
        {
            StartPreset(steps, confirm);
            return;
        }
        if (command.Target == CommandTarget.BlackScreen ||
            (command.Target == CommandTarget.Preset && _settings.FindPreset(command.Preset)?.Actions == RestAction.BlackScreen))
        {
            if (_blackScreen is not null)
                CloseBlackScreen();
            else
            {
                try { ShowBlackScreen(); }
                catch (Win32Exception error) { ShowActionFailure(UiText.Get("ActionNativeError", error.NativeErrorCode)); }
            }
            return;
        }
        if (_runningActions)
            return;
        if (command.Target == CommandTarget.Displays)
        {
            _control.Toggle();
            return;
        }
        RestRequest? request = command.Target switch
        {
            CommandTarget.Sleep => new(RestAction.Sleep),
            CommandTarget.Hdr => new(RestAction.Hdr),
            CommandTarget.Gamepads => new(RestAction.Gamepads),
            CommandTarget.SingleOutput when command.Screen != null => new(RestAction.SingleOutput, Screen: command.Screen),
            CommandTarget.CycleOutput => new(RestAction.CycleOutput),
            CommandTarget.Preset when _settings.FindPreset(command.Preset) is { } preset => new(preset.Actions, preset.HdrMode),
            _ => null
        };
        if (request is null)
            return;
        var settings = _settings;
        _runningActions = true;
        if (confirm && (request.Actions & RestAction.Sleep) != 0 &&
            MessageBox(_window?.Handle ?? 0, UiText.Get("ConfirmSleep"), Name, 0x124) != 6)
        {
            _runningActions = false;
            return;
        }
        _ = Task.Run(async () =>
        {
            // Allow the hotkey or the mouse button that invoked the command to be released.
            await Task.Delay(550).ConfigureAwait(false);
            var failures = new List<(RestAction Action, string Key, int? Code)>();
            foreach (var action in request.Steps())
            {
                try
                {
                    await RunAction(action, request, settings).ConfigureAwait(false);
                }
                catch (RestUnavailableException error) { failures.Add((action, error.Key, null)); }
                catch (Win32Exception error) { failures.Add((action, "ActionNativeError", error.NativeErrorCode)); }
                catch (Exception error) when (error is EntryPointNotFoundException or DllNotFoundException)
                { failures.Add((action, "ActionUnsupported", null)); }
            }
            Post(() =>
            {
                _runningActions = false;
                _window?.RefreshActionDevices();
                if (failures.Count == 0)
                    return;
                var messages = failures.Select(item =>
                    $"{UiText.Get(ActionText(item.Action))} — {UiText.Get(item.Key, item.Code)}");
                ShowActionFailure(string.Join(Environment.NewLine, messages));
            });
        });
    }

    private async Task RunAction(RestAction action, RestRequest request, UserSettings settings)
    {
        switch (action)
        {
            case RestAction.SingleOutput:
            case RestAction.CycleOutput:
                DisplayOutput.Select(request.Screen);
                _control.WakeSelectedDisplay();
                break;
            case RestAction.Gamepads: BluetoothGamepads.Disconnect(settings.GamepadTarget); break;
            case RestAction.Hdr: HdrDisplays.Set(settings.HdrTarget, request.HdrMode); break;
            case RestAction.BlackScreen: await ShowBlackScreenForPreset().ConfigureAwait(false); break;
            case RestAction.Lock: PcPower.Lock(); break;
            case RestAction.Displays: await _control.TurnOffForPreset().ConfigureAwait(false); break;
            case RestAction.Sleep: PcPower.Sleep(); break;
        }
    }

    internal static string ActionText(RestAction action) => action switch
    {
        RestAction.Sleep => "PcSleep",
        RestAction.Hdr => "Hdr",
        RestAction.Gamepads => "GamepadDisconnect",
        RestAction.Lock => "PresetLock",
        RestAction.BlackScreen => "BlackScreen",
        RestAction.SingleOutput => "SingleOutput",
        RestAction.CycleOutput => "CycleOutput",
        _ => "PresetDisplays"
    };

    private void ShowBlackScreen()
    {
        _blackScreen ??= new BlackScreen(() => Post(CloseBlackScreen));
        _control.BlackScreenVisible = true;
    }

    private Task ShowBlackScreenForPreset()
    {
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try { ShowBlackScreen(); shown.SetResult(); }
            catch (Win32Exception error) { shown.SetException(error); }
        });
        return shown.Task;
    }

    private void CloseBlackScreen()
    {
        _control.BlackScreenVisible = false;
        _blackScreen?.Dispose();
        _blackScreen = null;
    }

    private void TrayMenu()
    {
        var menu = CreatePopupMenu();
        if (menu == 0)
            return;
        try
        {
            AppendMenu(menu, 0, OpenCommand, UiText.Get("MenuOpen"));
            AppendMenu(menu, 0, ToggleCommand, UiText.Get(_displaysOff ? "MenuDisplayOn" : "MenuDisplayOff"));
            AppendMenu(menu, _settings.IdlePauseEnabled ? 8u : 0u, IdlePauseCommand, UiText.Get("IdlePause"));
            var running = _presetCancellation;
            if (running is { IsCancellationRequested: false })
                AppendMenu(menu, 0, StopPresetCommand, UiText.Get("MenuStopPreset"));
            var presets = _settings.PresetList;
            if (presets.Length != 0)
                AppendMenu(menu, 0x800, 0, null);
            for (int index = 0; index < presets.Length; index++)
                AppendMenu(menu, 0, (nuint)(FirstPresetCommand + index), presets[index].Name.Replace("&", "&&"));
            AppendMenu(menu, 0x800, 0, null);
            AppendMenu(menu, 0, ExitCommand, UiText.Get("MenuExit"));
            GetCursorPos(out var point);
            SetForegroundWindow(_host.Handle);
            var command = TrackPopupMenu(menu, 0x102, point.X, point.Y, 0, _host.Handle, 0);
            PostMessage(_host.Handle, 0);
            switch (command)
            {
                case OpenCommand: OpenWindow(); break;
                case ToggleCommand: _control.Toggle(); break;
                case IdlePauseCommand: Execute(new(CommandTarget.PauseIdleSleep), false); break;
                case StopPresetCommand:
                    if (running != null && running == _presetCancellation &&
                        MessageBox(_host.Handle, UiText.Get("StopPresetConfirm"), Name, 0x124) == 6 &&
                        running == _presetCancellation)
                        running.Cancel();
                    break;
                case ExitCommand: Exit(); break;
                default:
                    uint index = command - FirstPresetCommand;
                    if (index < presets.Length)
                        Execute(new(CommandTarget.Preset, presets[index].Id), confirm: true);
                    break;
            }
        }
        finally { DestroyMenu(menu); }
    }

    private void OpenWindow()
    {
        try
        {
            _window ??= new MainWindow(_control, _settings, _displaysOff, _settingsError, UpdateSettings, SwitchProfile, _cpu, ChangeCpu,
                _coreRule, ScheduleCoreRule, Post,
                Execute, CheckUpdates,
                minimize: DestroySettingsWindow, close: CloseSettingsWindow, exit: Exit);
            if (_updates is not null)
                _window.ShowUpdateStatus(_updates.Status);
            ApplyTaskbarMenu();
            _window.SetBatteryStatus(_batteryStatus);
            _window.Show();
        }
        catch (Win32Exception error)
        {
            MessageBox(0, UiText.Get("DisplayControlError", error.NativeErrorCode), Name, 0x10);
        }
    }

    private void ShowDuplicateWarning()
    {
        if (_showingDuplicateWarning)
            return;
        _showingDuplicateWarning = true;
        try
        {
            OpenWindow();
            MessageBox(_window?.Handle ?? 0, UiText.Get("AlreadyRunning"), Name, 0x30);
        }
        finally { _showingDuplicateWarning = false; }
    }

    private void ConfigureUpdateTimer()
    {
        _updates ??= new AutomaticUpdate(Instance, Post, CanInstallUpdate, CanShowUpdate, OfferUpdate,
            reminder => SavePreferences(_settings with { Reminder = reminder }),
            status => _window?.ShowUpdateStatus(status), () => { _updatingApp = true; Exit(); });
        _updates.Configure(_settings.AutoUpdate, _settings.UpdateIntervalHours, _settings.Reminder);
        SetTimer(_host.Handle, 2, 250);
    }

    private void PollCpu()
    {
        try { _cpu.Load(); }
        catch (Exception e) when (CpuLimit.IsError(e)) { ReportCpuError(e); return; }
        if (_cpu.Current is { } s && (s.Pending || s.Until <= DateTimeOffset.UtcNow))
            ChangeCpu(null);
        else
            ScheduleCpu();
    }

    private void PollCoreRule()
    {
        try { _coreRule.Sync(); _coreRuleError = null; }
        catch (Exception e) when (CoreRule.IsError(e))
        {
            string error = CoreRule.ErrorText(e);
            if (_coreRuleError != error) ShowActionFailure(error);
            _coreRuleError = error;
        }
        _window?.RenderCoreStatus();
        ScheduleCoreRule();
    }

    private void ScheduleCoreRule()
    {
        if (_coreRule.Monitoring) SetTimer(_host.Handle, 5, 3000);
        else KillTimer(_host.Handle, 5);
    }

    private bool ChangeCpu(CpuProfile? profile)
    {
        try
        {
            if (profile == null) _cpu.Restore();
            else _cpu.Apply(profile);
            _manualCpuRevision++;
            _lastCpuError = null;
            return true;
        }
        catch (Exception e) when (CpuLimit.IsError(e)) { ReportCpuError(e); return false; }
        finally
        {
            _window?.RenderCpuState();
            ScheduleCpu();
        }
    }

    private void ScheduleCpu()
    {
        KillTimer(_host.Handle, 4);
        if (_exitRequested || _cpu.Current == null) return;
        if (_cpu.Current.Pending || (_lastCpuError != null && _cpu.Current.Until <= DateTimeOffset.UtcNow))
            SetTimer(_host.Handle, 4, 60000);
        else if (_cpu.Current.Until is { } until)
            SetTimer(_host.Handle, 4, (uint)Math.Clamp((until - DateTimeOffset.UtcNow).TotalMilliseconds, 250, 60000));
    }

    private void ReportCpuError(Exception e)
    {
        string text = CpuLimit.ErrorText(e);
        if (_window != null || _lastCpuError != text) ShowActionFailure(text);
        _lastCpuError = text;
    }

    private void CheckUpdates()
    {
        if (_updateWindow != null) { _updateWindow.Show(); return; }
        _updates!.CheckManually();
        SetTimer(_host.Handle, 2, 250);
    }

    private bool UpdateReady => !_exitRequested && !_showingDuplicateWarning && _presetCancellation == null &&
        !_runningActions && !_displaysOff && _blackScreen == null && _window?.BusyForUpdate != true;

    private bool CanShowUpdate() => UpdateReady && IsInputDesktop();

    // Check twice, including immediately before allowing the worker to replace this process.
    private bool CanInstallUpdate(bool confirmed) => (confirmed || _settings.AutoUpdate) &&
        UpdateReady && _window?.HasPendingEdits != true;

    private void OfferUpdate(AvailableUpdate release)
    {
        _updateWindow = new MainWindow.UpdateWindow(release, install => Post(() =>
        {
            _updateWindow?.Dispose();
            _updateWindow = null;
            _updates!.Answer(install);
            SetTimer(_host.Handle, 2, 250);
            if (_window == null) SetTimer(_host.Handle, 8, 3500);
        }));
        _updateWindow.Show();
    }

    // The tray, keyboard and settings window all share the same preference.
    // Keep an open editor in sync without replacing any unsaved fields.
    private void SavePreferences(UserSettings settings)
    {
        try { settings.Save(); }
        catch (Exception e) when (ProfileStore.IsError(e))
        {
            // A read-only profile must still allow the user to end an active pause.
            ShowActionFailure(UiText.Get("SettingsWriteError"));
            if (settings.IdlePauseEnabled || !_settings.IdlePauseEnabled) return;
        }
        UpdateSettings(settings);
        _window?.SyncPreferences(settings);
    }

    private void UpdateSettings(UserSettings settings)
    {
        UserGuide.Format = settings.HelpFormat;
        bool languageChanged = settings.Language != _settings.Language;
        bool enableAutomatic = settings.AutoUpdate && !_settings.AutoUpdate;
        bool updatesChanged = settings.AutoUpdate != _settings.AutoUpdate || settings.UpdateIntervalHours != _settings.UpdateIntervalHours;
        bool applicationsChanged = settings.CpuApplications != _settings.CpuApplications;
        bool batteryChanged = settings.TrayBattery != _settings.TrayBattery;
        _settings = settings;
        if (batteryChanged || (languageChanged && _batteryOptions != null)) ConfigureBattery();
        if (applicationsChanged)
        {
            _watchError = null;
            PollApplications();
        }
        _settingsError = false;
        _control.Update(settings);
        if (enableAutomatic && _updateWindow != null)
        {
            _updateWindow.Dispose();
            _updateWindow = null;
        }
        if (updatesChanged)
            ConfigureUpdateTimer();
        else if (_updates?.WaitingToInstall == true) SetTimer(_host.Handle, 2, 250);
        if (languageChanged)
        {
            _jumpListApplied = false;
            ApplyTaskbarMenu();
        }
    }

    private void SwitchProfile(UserSettings settings, bool migrated)
    {
        UiText.Use(settings.Language);
        UpdateSettings(settings);
        ConfigureUpdateTimer();
        if (migrated) return;
        // Recreate editors on a profile replacement so their draft IDs and values
        // cannot be saved into the profile just selected.
        Post(() =>
        {
            DestroySettingsWindow();
            try { _coreRule.ReadState(); }
            catch (Exception e) when (CoreRule.IsError(e)) { ShowActionFailure(CoreRule.ErrorText(e)); }
            PollCoreRule();
            OpenWindow();
            _window?.ShowStorageSettings();
        });
    }

    private void ApplyTaskbarMenu()
    {
        if (_taskbarIdSet && !_jumpListApplied)
            _jumpListApplied = TaskbarMenu.SetExitTask(AppId, UiText.Get("MenuExit"));
    }

    private void CloseSettingsWindow()
    {
        if (_settings.CloseToTray)
            DestroySettingsWindow();
        else
            Exit();
    }

    private void DestroySettingsWindow()
    {
        var window = _window;
        _window = null;
        window?.Dispose();
        if (window != null && !_exitRequested)
            SetTimer(_host.Handle, 8, 3500);
        if (!_exitRequested && _updates?.WaitingToInstall == true)
            SetTimer(_host.Handle, 2, 250);
    }

    private void Exit()
    {
        if (_presetCancellation != null)
        {
            _exitAfterPreset = true;
            _presetCancellation.Cancel();
            return;
        }
        _exitRequested = true;
        if (_window?.CloseCorePickerForExit() == true) return;
        PostQuitMessage(0);
    }
}
