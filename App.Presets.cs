using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class App
{
    private CancellationTokenSource? _presetCancellation;
    private bool _exitAfterPreset;
    private bool _retryCpuRelease;
    private long _manualCpuRevision;
    private string? _watchError;

    private void PollApplications()
    {
        KillTimer(_host.Handle, 7);
        if (_exitRequested) return;
        var rule = _settings.CpuApplications;
        try
        {
            var previous = _cpu.Current;
            if (_retryCpuRelease) ReleasePresetCpu();
            _cpu.SetWatched(rule?.Running() == true ? rule.Limit : null);
            _watchError = null;
            if (previous != _cpu.Current) RefreshCpu();
            if (rule?.Enabled == true || _cpu.InPreset) SetTimer(_host.Handle, 7, 2000);
        }
        catch (Exception e) when (CpuLimit.IsError(e))
        {
            string message = CpuLimit.ErrorText(e);
            if (_watchError != message) ShowActionFailure(message);
            _watchError = message;
            SetTimer(_host.Handle, 7, 10000);
        }
    }

    private void ClearAutomaticLimits()
    {
        try { _cpu.SetPreset(null); _cpu.SetWatched(null); }
        catch (Exception e) when (CpuLimit.IsError(e)) { ReportCpuError(e); }
    }

    private void RefreshCpu()
    {
        _window?.RenderCpuState();
        ScheduleCpu();
    }

    private void ReleasePresetCpu()
    {
        _retryCpuRelease = true;
        SetTimer(_host.Handle, 7, 2000);
        _cpu.SetPreset(null);
        _retryCpuRelease = false;
        RefreshCpu();
    }

    private int QueueCommand(PresetCommand command)
    {
        if (_exitRequested || _presetCancellation != null || _runningActions) return 3;
        var steps = command.Resolve(_settings);
        if (steps == null) return 2;
        StartPreset(steps, confirm: true);
        return 1;
    }

    private void StartPreset(PresetStep[] steps, bool confirm)
    {
        if (_exitRequested) return;
        if (_presetCancellation != null || _runningActions)
        {
            ShowActionFailure(UiText.Get("PresetBusy"));
            return;
        }
        if (steps is [{ Action: RestAction.BlackScreen }])
        {
            Execute(new(CommandTarget.BlackScreen), false);
            return;
        }
        var settings = _settings;
        _presetCancellation = new();
        var token = _presetCancellation.Token;
        // Don't block the sender of WM_COPYDATA while asking for confirmation.
        Post(() =>
        {
            if (token.IsCancellationRequested || (confirm && steps.Any(s => s.Action == RestAction.Sleep) &&
                MessageBox(_window?.Handle ?? 0, UiText.Get("ConfirmSleep"), Name, 0x124) != 6))
                FinishPreset(null);
            else
                _ = Task.Run(() => RunPreset(steps, settings, token));
        });
    }

    private void FinishPreset(string? failure)
    {
        _presetCancellation!.Dispose();
        _presetCancellation = null;
        _window?.RefreshActionDevices();
        if (failure != null) ShowActionFailure(failure);
        if (_exitAfterPreset) Exit();
    }

    private Task OnUi(Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try { action(); done.SetResult(); }
            catch (Exception e) { done.SetException(e); }
        });
        return done.Task;
    }

    private static async Task RestoreDesktop(DisplayOutput.Snapshot desktop, CancellationToken token)
    {
        while (true)
        {
            try { desktop.Restore(); return; }
            catch (Win32Exception error) when (error.NativeErrorCode == 5 && !IsInputDesktop() && !token.IsCancellationRequested)
            {
                // Screen saver or locked session. Leave it alone until Windows returns input to our desktop.
                do { await Task.Delay(1000, token); } while (!IsInputDesktop());
            }
        }
    }

    private async Task RunPreset(PresetStep[] steps, UserSettings settings, CancellationToken token)
    {
        var undo = new Stack<Func<Task>>();
        var errors = new List<string>();
        async Task Restore()
        {
            while (undo.TryPop(out var restore))
            {
                try { await restore(); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception e) { errors.Add(UiText.Get("PresetUndoFailed", LaunchProfile.Error(e))); }
            }
        }

        int index = 0;
        try
        {
            for (; index < steps.Length; index++)
            {
                var step = steps[index];
                if (!step.Launch) continue;
                string file = step.Action == RestAction.Game
                    ? (settings.FindLaunch(step.Profile) ?? throw new RestUnavailableException("LaunchMissing")).Executable
                    : step.Target!;
                if (!File.Exists(file)) throw new FileNotFoundException(UiText.Get("LaunchFileMissing", file));
            }

            await Task.Delay(550, token);
            int lastLaunch = Array.FindLastIndex(steps, s => s.Launch);
            for (index = 0; index < steps.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                var step = steps[index];
                switch (step.Action)
                {
                    case RestAction.Delay:
                        await Task.Delay((int)step.Value, token);
                        break;
                    case RestAction.Application:
                        using (var app = new ProfileProcess(step.Target!, step.Arguments, false, token))
                            app.Wait(token);
                        break;
                    case RestAction.Game:
                        settings.FindLaunch(step.Profile)!.Run(returnToInitial: true, cancellation: token);
                        break;
                    case RestAction.CycleOutput:
                    case RestAction.SingleOutput:
                        var desktop = new DisplayOutput.Snapshot();
                        if (DisplayOutput.Select(step.Action == RestAction.SingleOutput ? step.Target : null))
                            undo.Push(async () => { await RestoreDesktop(desktop, token); _control.WakeSelectedDisplay(); });
                        _control.WakeSelectedDisplay();
                        break;
                    case RestAction.MouseOn:
                    case RestAction.MouseOff:
                        bool enabled = step.Action == RestAction.MouseOn;
                        bool before = await _control.SetGamepadMouse(enabled);
                        if (enabled != before) undo.Push(() => _control.SetGamepadMouse(before));
                        break;
                    case RestAction.CpuOn when index < lastLaunch:
                        await OnUi(() =>
                        {
                            _cpu.SetPreset(new(step.MHz, step.Value));
                            _retryCpuRelease = false;
                            SetTimer(_host.Handle, 7, 2000);
                            RefreshCpu();
                        });
                        undo.Push(() => OnUi(ReleasePresetCpu));
                        break;
                    case RestAction.CpuOn:
                    case RestAction.CpuOff:
                        await OnUi(() =>
                        {
                            if (step.Action == RestAction.CpuOff && _cpu.InPreset)
                            {
                                ReleasePresetCpu();
                                return;
                            }
                            var revision = _manualCpuRevision;
                            var prior = _cpu.Manual;
                            var until = _cpu.Current?.Until;
                            if (step.Action == RestAction.CpuOff) _cpu.Restore();
                            else _cpu.Apply(new(step.MHz, step.Value));
                            undo.Push(() => OnUi(() =>
                            {
                                // A later explicit edit supersedes this action and its rollback.
                                if (revision != _manualCpuRevision) return;
                                _cpu.RestoreManual(prior, until);
                                RefreshCpu();
                            }));
                            RefreshCpu();
                        });
                        break;
                    case RestAction.Hdr:
                        var selected = HdrDisplays.Select(HdrDisplays.Read(), settings.HdrTarget);
                        bool desired = HdrDisplays.DesiredState(step.Hdr, selected);
                        foreach (var m in selected)
                            if (m.Enabled != desired)
                                undo.Push(() => { HdrDisplays.Set(m.Key, m.Enabled ? HdrMode.On : HdrMode.Off); return Task.CompletedTask; });
                        HdrDisplays.Set(settings.HdrTarget, step.Hdr);
                        break;
                    default:
                        await RunAction(step.Action, new(step.Action, step.Hdr), settings);
                        break;
                }

                // Each launch scopes the reversible changes since the previous launch.
                if (step.Launch)
                {
                    await Restore();
                    if (errors.Count != 0) break;
                }
            }
            token.ThrowIfCancellationRequested();
            undo.Clear(); // No subsequent application: leave successful standalone actions in effect.
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e) { errors.Add(UiText.Get("PresetStepFailed", index + 1) + " — " + LaunchProfile.Error(e)); }
        finally
        {
            await Restore();
            Post(() => FinishPreset(errors.Count == 0 ? null : string.Join(Environment.NewLine, errors)));
        }
    }
}
