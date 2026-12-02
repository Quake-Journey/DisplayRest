using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace DisplayRest;

internal sealed record CoreOriginal(int Pid, long Start, string Path, ulong Original, ulong Applied, ulong? Before = null);
internal sealed record CoreRuleState(bool Enabled, string Layout, ulong Excluded, string[] Apps, CoreOriginal[] Originals);

internal sealed class CoreRule
{
    internal static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private readonly string _file = Path.Combine(UserSettings.Folder, "core-rule.json");
    private bool _loaded;
    private string[] _names = [];
    private CoreTopology? _topology;
    internal CoreTopology Topology => _topology ??= CoreTopology.Read();
    internal CoreRuleState State { get; private set; } = new(false, "", 0, [], []);
    internal bool Monitoring => State.Enabled || State.Originals.Length != 0;
    internal int Running { get; private set; }
    internal int Skipped { get; private set; }

    internal void Load()
    {
        if (_loaded) return;
        ReadState();
    }

    private void ReadState()
    {
        try
        {
            var state = JsonSerializer.Deserialize(File.ReadAllBytes(_file), SettingsJson.Default.CoreRuleState);
            if (state is not { Apps: not null, Originals: not null, Layout: not null } ||
                state.Apps.Any(p => !ValidPath(p)) || state.Originals.Any(o => o == null || !ValidPath(o.Path) ||
                o.Pid <= 0 || o.Start <= 0 || o.Original == 0 || o.Applied == 0) ||
                state.Originals.DistinctBy(o => o.Pid).Count() != state.Originals.Length) throw new InvalidDataException();
            SetState(state);
        }
        catch (FileNotFoundException) { SetState(new(false, "", 0, [], [])); }
        catch (DirectoryNotFoundException) { SetState(new(false, "", 0, [], [])); }
        _loaded = true;
    }

    // One instance per Windows session, but the same user's recovery file can be shared.
    private void WithJournal(Action change)
    {
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_file.ToUpperInvariant())));
        using var mutex = new Mutex(false, @"Global\PCRest.CoreRule." + key);
        bool owned;
        try { owned = mutex.WaitOne(750); }
        catch (AbandonedMutexException) { owned = true; }
        if (!owned) throw new RestUnavailableException("CoreBusy");
        try { ReadState(); change(); }
        finally { mutex.ReleaseMutex(); }
    }

    private static bool ValidPath(string? path) => !string.IsNullOrEmpty(path) && Path.IsPathFullyQualified(path) &&
        path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    internal void Enable(IEnumerable<string> paths, ulong excluded)
    {
        Load();
        var apps = paths.Distinct(Paths).ToArray();
        if (apps.Length == 0 || apps.Any(p => !ValidPath(p) || Paths.Equals(p, Environment.ProcessPath)))
            throw new RestUnavailableException("CoreNeedApp");
        if (!Topology.ValidSelection(excluded)) throw new RestUnavailableException("CoreNeedSelection");
        WithJournal(() =>
        {
            Persist(State with { Enabled = true, Layout = Topology.Signature, Apps = apps, Excluded = excluded });
            SyncLoaded();
        });
    }

    internal void Disable()
    {
        Load();
        WithJournal(() =>
        {
            Persist(State with { Enabled = false });
            SyncLoaded();
        });
    }

    internal void Sync()
    {
        Load();
        if (Monitoring) WithJournal(SyncLoaded);
    }

    private void SyncLoaded()
    {
        Running = Skipped = 0;
        if (!Monitoring) return;
        if (State.Enabled)
        {
            bool compatible;
            try { compatible = Topology.Signature == State.Layout && Topology.ValidSelection(State.Excluded); }
            catch (RestUnavailableException) { compatible = false; }
            if (!compatible) Persist(State with { Enabled = false });
        }
        if (!ProcessAffinity.ProcessIdToSessionId(Environment.ProcessId, out uint session))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        var unseen = State.Originals.Select(o => o.Pid).ToHashSet();
        ProcessAffinity.Enumerate((pid, name) =>
        {
            bool tracked = unseen.Remove(pid);
            if (pid == Environment.ProcessId || (!tracked && (!State.Enabled || !MatchesName(name)))) return;
            if (!ProcessAffinity.ProcessIdToSessionId(pid, out uint targetSession) || session != targetSession) return;
            try { Reconcile(pid, tracked ? Array.Find(State.Originals, o => o.Pid == pid) : null); }
            catch (Win32Exception error) when (error.NativeErrorCode != 0)
            {
                if (error.NativeErrorCode != 87) Skipped++; // The process may already have exited.
            }
        });
        if (unseen.Count != 0) Persist(State with { Originals = State.Originals.Where(o => !unseen.Contains(o.Pid)).ToArray() });
    }

    private bool MatchesName(ReadOnlySpan<char> name)
    {
        foreach (var n in _names)
            if (name.Equals(n, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private void Reconcile(int pid, CoreOriginal? saved)
    {
        using var query = ProcessAffinity.Open(pid, writable: false);
        Check(!query.IsInvalid);
        Check(ProcessAffinity.GetProcessTimes(query, out long start, out _, out _, out _));
        string path = ProcessAffinity.ImagePath(query);
        if (saved != null && (saved.Start != start || !Paths.Equals(saved.Path, path)))
        {
            Record(pid, null);
            saved = null;
        }
        bool targeted = State.Enabled && State.Apps.Contains(path, Paths);
        if (!targeted && saved == null) return;
        Check(ProcessAffinity.IsProcessCritical(query, out bool critical));
        if (critical) { Skipped++; return; }
        Check(ProcessAffinity.GetProcessAffinityMask(query, out nuint current, out nuint system));
        // Keep external changes to other CPUs while returning the bits this rule removed.
        ulong original = (saved != null && saved.Before == (ulong)current ? saved.Original :
            (ulong)current | ((saved?.Original ?? 0) & ~(saved?.Applied ?? 0))) & (ulong)system;
        if (original == 0) { Skipped++; return; }
        ulong desired = targeted ? original & ~State.Excluded : original;
        bool compatible = desired != 0;
        if (!compatible) desired = original;
        if (desired != (ulong)current)
        {
            // The query handle pins the process object, and the second identity check covers PID reuse.
            using SafeProcessHandle writable = ProcessAffinity.Open(pid, writable: true);
            Check(!writable.IsInvalid);
            Check(ProcessAffinity.GetProcessTimes(writable, out long opened, out _, out _, out _));
            if (opened != start) return;
            if (desired != original) Record(pid, new(pid, start, path, original, desired, (ulong)current));
            Check(ProcessAffinity.SetProcessAffinityMask(writable, (nuint)desired));
        }
        if (desired == original && saved != null) Record(pid, null);
        else if (desired != original)
            Record(pid, new(pid, start, path, original, desired));
        if (targeted && compatible) Running++;
        if (!compatible) Skipped++;
    }

    private void Record(int pid, CoreOriginal? next)
    {
        if (Array.Find(State.Originals, o => o.Pid == pid) == next) return;
        var entries = State.Originals.Where(o => o.Pid != pid).ToList();
        if (next != null) entries.Add(next);
        Persist(State with { Originals = entries.ToArray() });
    }

    private void SetState(CoreRuleState state)
    {
        if (!State.Apps.SequenceEqual(state.Apps, Paths))
            _names = state.Apps.Select(p => Path.GetFileName(p)).Distinct(Paths).ToArray();
        State = state;
    }

    private void Persist(CoreRuleState state)
    {
        Directory.CreateDirectory(UserSettings.Folder);
        string temp = _file + ".tmp";
        try
        {
            using (var stream = File.Create(temp))
            {
                JsonSerializer.Serialize(stream, state, SettingsJson.Default.CoreRuleState);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, _file, overwrite: true);
            SetState(state);
        }
        finally { File.Delete(temp); }
    }

    private static void Check(bool success)
    {
        if (!success) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    internal static bool IsError(Exception e) => e is Win32Exception or IOException or UnauthorizedAccessException or
        InvalidDataException or JsonException or SecurityException or RestUnavailableException;
    internal static string ErrorText(Exception e) => e is RestUnavailableException u ? UiText.Get(u.Key) :
        UiText.Get("CoreError", e is Win32Exception w ? w.NativeErrorCode : e.HResult);
}
