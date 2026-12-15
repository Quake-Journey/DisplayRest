using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace DisplayRest;

internal sealed class SteamGame
{
    private readonly uint _id;
    private readonly string _client, _log;
    private long _position;
    private bool _requested, _added, _removed;
    internal bool Running => Registry.GetValue($@"HKEY_CURRENT_USER\Software\Valve\Steam\Apps\{_id}", "Running", null) is 1;
    internal bool AlreadyRunning { get; }

    private SteamGame(uint id, string client)
    {
        _id = id;
        _client = client;
        _log = Path.Combine(Path.GetDirectoryName(client)!, "logs", "console_log.txt");
        try { _position = new FileInfo(_log).Length; }
        catch (Exception e) when (FileError(e)) { }
        AlreadyRunning = Running;
    }

    private static bool FileError(Exception e) => e is IOException or UnauthorizedAccessException or SecurityException;

    internal sealed record Installation(uint Id, string Client);

    internal static SteamGame? Find(string file) =>
        Locate(file) is { } game ? new SteamGame(game.Id, game.Client) : null;

    internal static Installation? Locate(string file)
    {
        if (!Path.IsPathFullyQualified(file) || !string.Equals(Path.GetExtension(file), ".exe", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(file)) return null;
        try
        {
            for (var dir = Directory.GetParent(file); dir?.Parent?.Parent is { } apps; dir = dir.Parent)
            {
                if (!dir.Parent.Name.Equals("common", StringComparison.OrdinalIgnoreCase) ||
                    !apps.Name.Equals("steamapps", StringComparison.OrdinalIgnoreCase)) continue;
                if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamExe", null) is not string client ||
                    !File.Exists(client)) return null;
                foreach (string manifest in Directory.EnumerateFiles(apps.FullName, "appmanifest_*.acf"))
                {
                    if (!uint.TryParse(Path.GetFileNameWithoutExtension(manifest).AsSpan("appmanifest_".Length), out uint id) || id == 0) continue;
                    try
                    {
                        foreach (string line in File.ReadLines(manifest))
                        {
                            var value = line.AsSpan().Trim();
                            const string key = "\"installdir\"";
                            if (!value.StartsWith(key, StringComparison.OrdinalIgnoreCase)) continue;
                            if (value[key.Length..].Trim().Trim('"').Equals(dir.Name, StringComparison.OrdinalIgnoreCase))
                                return new(id, Path.GetFullPath(client));
                            break;
                        }
                    }
                    catch (Exception e) when (FileError(e)) { }
                }
                break;
            }
        }
        catch (Exception e) when (FileError(e)) { }
        return null;
    }

    internal void Launch(string? arguments, CancellationToken cancellation = default)
    {
        if (AlreadyRunning) throw new RestUnavailableException("SteamAlreadyRunning");
        var start = new ProcessStartInfo(_client) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(_client)!,
            Arguments = $"-applaunch {_id}" + (string.IsNullOrEmpty(arguments) ? "" : " " + arguments) };
        using var request = Process.Start(start) ?? throw new Win32Exception();
        WaitForStart(cancellation);
    }

    // The console log provides evidence of a relaunch request before Steam marks the app
    // running (shader preparation, cloud sync and the launch-options dialog can take time).
    // Only read new complete lines for this launch. Never copy the Steam log into PC Rest.
    private void ReadLaunchEvents()
    {
        try
        {
            using var log = new FileStream(_log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long end = log.Length;
            if (end < _position) _position = 0;
            if (end == _position) return;
            log.Position = Math.Max(_position, end - 131072);
            byte[] data = new byte[end - log.Position];
            int length = log.ReadAtLeast(data, data.Length, throwOnEndOfStream: false);
            if (length == 0) return;
            int newline = Array.LastIndexOf(data, (byte)'\n', length - 1, length);
            if (newline < 0) return;
            _position = log.Position - (length - newline - 1);
            foreach (string line in Encoding.UTF8.GetString(data, 0, newline + 1).Split('\n'))
            {
                if (line.Contains($"steam://run/{_id}\"", StringComparison.OrdinalIgnoreCase)) _requested = true;
                if (line.Contains($"Game process added : AppID {_id} ", StringComparison.Ordinal)) { _added = true; _removed = false; }
                if (_added && line.Contains($"Game process removed: AppID {_id} ", StringComparison.Ordinal)) _removed = true;
            }
        }
        catch (Exception e) when (FileError(e)) { }
    }

    internal bool FollowDirectLaunch(bool observedRunning, bool earlyFailure, CancellationToken cancellation = default)
    {
        if (AlreadyRunning) return false;
        ReadLaunchEvents();
        // SteamAPI_RestartAppIfNecessary callers commonly exit with EXIT_FAILURE.
        // This also covers a cold client that hasn't written its relaunch request yet.
        bool handedOff = _requested || (!observedRunning && earlyFailure);
        if (!handedOff && !observedRunning && !Running) return false;
        if (!observedRunning && handedOff) WaitForStart(cancellation);
        WaitForExit(cancellation);
        return handedOff;
    }

    private bool StartedOrFinished()
    {
        if (Running) return true;
        ReadLaunchEvents();
        return _removed;
    }

    private void WaitForStart(CancellationToken cancellation)
    {
        var timer = Stopwatch.StartNew();
        while (!StartedOrFinished())
        {
            cancellation.ThrowIfCancellationRequested();
            if (timer.Elapsed >= TimeSpan.FromSeconds(30))
            {
                if (!SteamWaitDialog.Wait(() => cancellation.IsCancellationRequested || StartedOrFinished())) throw new RestUnavailableException("SteamWaitCancelled");
                cancellation.ThrowIfCancellationRequested();
                return;
            }
            Thread.Sleep(200);
        }
    }

    internal void WaitForExit(CancellationToken cancellation = default)
    {
        while (Running)
        {
            cancellation.ThrowIfCancellationRequested();
            Thread.Sleep(300);
        }
    }
}
