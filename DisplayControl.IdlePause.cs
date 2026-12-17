using System;
using System.ComponentModel;
using System.IO;
using System.Security;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class DisplayControl
{
    private const int IdlePauseTimer = 9;
    private const uint Continuous = 0x80000000;
    private const uint KeepAwake = Continuous | 0x1 | 0x2; // ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED
    internal volatile bool IdleSleepPaused;
    internal volatile string IdleSaverStatus = "IdleHint";
    private bool _restoreSaver, _releasePower;
    internal event Action<bool>? IdlePauseChanged; // true if Windows rejected the request

    // A user preference survives shutdown. The Windows request belongs only to
    // this input thread and must be released while the PC or screens sleep.
    private bool _suspended, _pauseFailed;

    private void SyncIdlePause(bool intervalChanged = false)
    {
        if (!_settings.IdlePauseEnabled)
        {
            _pauseFailed = false;
            StopIdlePause();
            if (!_restoreSaver && !_releasePower) KillTimer(_window, IdlePauseTimer);
            return;
        }
        if (_suspended || _off || _restoreSaver || _releasePower) return;
        if (IsOff || _sleepPending || _sleepAfterModifiers)
        {
            if (!IdleSleepPaused) SetTimer(_window, IdlePauseTimer, 2500);
            return;
        }
        if (!IdleSleepPaused || intervalChanged) StartIdlePause();
    }

    private void StartIdlePause()
    {
        uint repeatMs = (uint)_settings.IdleRepeatSeconds * 1000;
        if (SetTimer(_window, IdlePauseTimer, repeatMs) == 0 || SetThreadExecutionState(KeepAwake) == 0)
        {
            IdleRequestFailed();
            return;
        }
        _pauseFailed = false;
        if (IdleSleepPaused) return;
        try { IdleSaverStatus = ScreenSaver.PauseForSession(); }
        catch (Exception e) when (SaverAccessError(e)) { IdleSaverStatus = "IdleSaverUnavailable"; }
        _restoreSaver = IdleSaverStatus == "IdleSaverPaused";
        IdleSleepPaused = true;
        _postToUi(() => IdlePauseChanged?.Invoke(false));
    }

    private void IdleRequestFailed()
    {
        StopIdlePause(failed: true, notify: !_pauseFailed);
        _pauseFailed = true;
        if (!_restoreSaver && !_releasePower) SetTimer(_window, IdlePauseTimer, 30000);
    }

    private static bool SaverAccessError(Exception e) =>
        e is Win32Exception or IOException or UnauthorizedAccessException or SecurityException;

    private void IdlePauseTick()
    {
        if (IdleSleepPaused)
        {
            if (SetThreadExecutionState(KeepAwake) == 0) IdleRequestFailed();
            return;
        }
        KillTimer(_window, IdlePauseTimer);
        if (_releasePower || _restoreSaver) StopIdlePause(notify: false);
        SyncIdlePause();
    }

    private void StopIdlePause(bool failed = false, bool notify = true)
    {
        if (!IdleSleepPaused && !_releasePower && !_restoreSaver && !failed) return;
        _releasePower |= IdleSleepPaused;
        IdleSleepPaused = false;
        KillTimer(_window, IdlePauseTimer);
        if (_releasePower) _releasePower = SetThreadExecutionState(Continuous) == 0;
        if (_restoreSaver)
        {
            try { ScreenSaver.ResumeAfterPause(); _restoreSaver = false; }
            catch (Exception e) when (SaverAccessError(e)) { failed = true; }
        }
        if (_releasePower || _restoreSaver)
        {
            failed = true;
            SetTimer(_window, IdlePauseTimer, 3000); // Restore as soon as Windows permits it after unlock.
        }
        if (notify) _postToUi(() => IdlePauseChanged?.Invoke(failed));
    }

    private void RefreshIdleSaver()
    {
        if (!IdleSleepPaused) return;
        string status;
        try
        {
            string? restriction = ScreenSaver.PauseRestriction();
            bool enabled = ScreenSaver.Read().Enabled;
            if (_restoreSaver && (restriction != null || enabled))
            {
                ScreenSaver.ResumeAfterPause();
                _restoreSaver = false;
            }
            status = restriction ?? (_restoreSaver ? "IdleSaverPaused" : enabled ? "IdleSaverWindows" : "IdleSaverOff");
        }
        catch (Exception e) when (SaverAccessError(e)) { status = "IdleSaverUnavailable"; }
        if (status == IdleSaverStatus) return;
        IdleSaverStatus = status;
        _postToUi(() => IdlePauseChanged?.Invoke(false));
    }
}
