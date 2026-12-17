using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace DisplayRest;

internal sealed record UpdateStatus(string? Key = null, string? Version = null, bool Busy = false, bool Error = false);

internal sealed record UpdateReminder(string Version, DateTimeOffset Until);
internal sealed record AvailableUpdate(string Version, string Notes);

internal sealed class AutomaticUpdate(string instance, Action<Action> post, Func<bool, bool> canInstall,
    Func<bool> canOffer, Action<AvailableUpdate> offer, Action<UpdateReminder> postpone,
    Action<UpdateStatus> changed, Action exit) : IDisposable
{
    private static readonly string WorkerPath = Path.Combine(Path.GetTempPath(), "PCRest-update", "update-worker.exe");
    private Process? _probe, _worker;
    private System.Threading.Tasks.Task<string>? _probeOutput;
    private EventWaitHandle? _request, _approved, _deferred;
    private RegisteredWaitHandle? _wait;
    private DateTimeOffset _nextCheck, _lastSuccess, _retryInstallAfter;
    private AvailableUpdate? _available;
    private UpdateReminder? _reminder;
    private bool _enabled, _manual, _offering, _confirmed, _disposed;
    private int _hours;
    internal UpdateStatus Status { get; private set; } = new();
    internal bool WaitingToInstall => _available != null && !_offering && _worker == null;

    internal void Configure(bool enabled, int hours, UpdateReminder? reminder)
    {
        bool justEnabled = !_enabled && enabled;
        // Switching to automatic while an offer is open dismisses it without
        // granting an explicit confirmation that would survive switching back off.
        if (justEnabled && _offering) _offering = _manual = false;
        _enabled = enabled;
        _hours = hours;
        _reminder = reminder;
        _nextCheck = _lastSuccess == default ? DateTimeOffset.UtcNow.AddSeconds(15) :
            justEnabled ? DateTimeOffset.UtcNow : _lastSuccess.AddHours(hours);
    }

    internal void CheckManually()
    {
        if (_disposed || _worker != null || _offering || _confirmed) return;
        _manual = true;
        if (_probe == null && _available == null) StartProbe();
        else Report("UpdateChecking", busy: true);
    }

    // Only the small result crosses the pipe. HTTP, JSON, hashing and file replacement
    // stay in child processes. Drain the pipe while the probe is still running.
    internal uint Poll()
    {
        if (_disposed || _offering) return 0;
        if (_probe is { HasExited: true } probe && _probeOutput is { IsCompleted: true } output)
        {
            _probe = null;
            _probeOutput = null;
            using (probe)
            {
                if (probe.ExitCode != 0 || !output.IsCompletedSuccessfully)
                    Failed("UpdateCheckError");
                else
                    Checked(output.Result);
            }
        }
        if (_worker is { HasExited: true } worker)
        {
            int code = worker.ExitCode;
            ReleaseWorker();
            if (code == UpdateWorker.InstallDeferred)
            {
                // A previous worker may still be verifying its restart, or editing
                // started during the download. Keep consent, but never spin on retries.
                _retryInstallAfter = DateTimeOffset.UtcNow.AddSeconds(5);
            }
            else Failed(code == UpdateWorker.ReleaseChanged ? "UpdateReleaseChanged" : "UpdateInstallError");
        }
        if (_probe == null && _worker == null)
        {
            if (_available is { } release)
            {
                if (!_confirmed && (_manual || !_enabled))
                {
                    if (canOffer())
                    {
                        _offering = true;
                        Report("UpdateAvailable", release.Version);
                        try { offer(release); }
                        catch (Win32Exception) { _offering = false; Failed("UpdateCheckError"); }
                        if (_offering) return 0;
                    }
                    else Report("UpdateAvailable", release.Version);
                }
                else if (DateTimeOffset.UtcNow >= _retryInstallAfter && canInstall(_confirmed)) StartInstall();
                else Report("UpdateWaiting", release.Version);
            }
            else if (DateTimeOffset.UtcNow >= _nextCheck) StartProbe();
        }
        if (_probe != null || _worker != null) return 500;
        if (_available != null) return 5000;
        return (uint)Math.Clamp((_nextCheck - DateTimeOffset.UtcNow).TotalMilliseconds, 250, 86400000);
    }

    private void StartProbe()
    {
        try
        {
            var info = StartInfo(Environment.ProcessPath!, "--check-update", "--notes");
            info.RedirectStandardOutput = true;
            info.StandardOutputEncoding = System.Text.Encoding.UTF8;
            _probe = Process.Start(info) ?? throw new IOException();
            _probeOutput = _probe.StandardOutput.ReadToEndAsync();
            Report("UpdateChecking", busy: _manual);
        }
        catch (Exception error) when (LaunchError(error))
        {
            _probe?.Dispose();
            _probe = null;
            Failed("UpdateCheckError");
        }
    }

    private void Checked(string response)
    {
        _lastSuccess = DateTimeOffset.UtcNow;
        _nextCheck = _lastSuccess.AddHours(_hours);
        using var lines = new StringReader(response);
        string version = lines.ReadLine()?.Trim() ?? "";
        if (version.Length == 0)
        {
            _manual = false;
            Report("UpdateCurrent");
        }
        else if (!Version.TryParse(version, out _)) Failed("UpdateCheckError");
        else if (!_manual && _reminder?.Version == version && _reminder.Until > _lastSuccess)
        {
            if (_reminder.Until < _nextCheck) _nextCheck = _reminder.Until;
            Report("UpdatePostponed", version);
        }
        else _available = new(version, lines.ReadToEnd());
    }

    internal void Answer(bool install)
    {
        if (!_offering || _available == null) return;
        _offering = _manual = false;
        _confirmed = install;
        if (install) return;
        string version = _available.Version;
        _available = null;
        _nextCheck = DateTimeOffset.UtcNow.AddHours(_hours);
        _reminder = new(version, _nextCheck);
        Report("UpdatePostponed", version);
        postpone(_reminder);
    }

    private void StartInstall()
    {
        var version = _available!.Version;
        var token = Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(WorkerPath)!);
            File.Copy(Environment.ProcessPath!, WorkerPath, overwrite: true);
            _request = new EventWaitHandle(false, EventResetMode.AutoReset, RequestName(instance, token));
            _approved = new EventWaitHandle(false, EventResetMode.AutoReset, ApprovalName(instance, token));
            _deferred = new EventWaitHandle(false, EventResetMode.AutoReset, DeferredName(instance, token));
            var approval = _approved;
            _wait = ThreadPool.RegisterWaitForSingleObject(_request, (_, _) => post(() =>
            {
                if (_approved != approval || _disposed)
                    return;
                if (canInstall(_confirmed))
                {
                    approval.Set();
                    exit();
                }
                else
                    _deferred!.Set();
            }), null, Timeout.Infinite, executeOnlyOnce: true);
            _worker = Process.Start(StartInfo(WorkerPath, "--update-worker", Environment.ProcessId.ToString(), token, version))
                ?? throw new IOException();
            Report("UpdateDownloading", version, busy: true);
        }
        catch (Exception error) when (LaunchError(error))
        {
            ReleaseWorker();
            Failed("UpdateInstallError");
        }
    }

    private static bool LaunchError(Exception error) => error is IOException or UnauthorizedAccessException or
        Win32Exception or System.Security.SecurityException or InvalidOperationException;

    private void Failed(string key)
    {
        _manual = _confirmed = false;
        _available = null;
        _nextCheck = DateTimeOffset.UtcNow.AddMinutes(5);
        Report(key, error: true);
    }

    private void Report(string? key, string? version = null, bool busy = false, bool error = false)
    {
        var status = new UpdateStatus(key, version, busy, error);
        if (Status == status) return;
        Status = status;
        changed(Status);
    }

    public void Dispose()
    {
        _disposed = true;
        _probe?.Dispose();
        _probe = null;
        ReleaseWorker();
    }

    private void ReleaseWorker()
    {
        bool canDelete = _worker is null || _worker.HasExited;
        _worker?.Dispose();
        _worker = null;
        _wait?.Unregister(null);
        _wait = null;
        _request?.Dispose();
        _request = null;
        _deferred?.Dispose();
        _deferred = null;
        _approved?.Dispose();
        _approved = null;
        if (canDelete)
            CleanWorkerCopy();
    }

    internal static string RequestName(string instance, string token) => $"{instance}-update-request-{token}";
    internal static string ApprovalName(string instance, string token) => $"{instance}-update-approved-{token}";
    internal static string DeferredName(string instance, string token) => $"{instance}-update-deferred-{token}";
    internal static string InstallName(string instance) => instance + "-installing-update";
    internal static void CleanWorkerCopy() => TryDelete(WorkerPath);

    internal static ProcessStartInfo StartInfo(string path, params string[] args)
    {
        var info = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(path) ?? ""
        };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        return info;
    }

    internal static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
