using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace DisplayRest;

internal sealed record LaunchProfile(Guid Id, string Name, string Monitor, string MonitorName, DisplayFormat Home, DisplayFormat Game,
    string Executable, Shortcut? Shortcut, bool? GameHdr = null, bool? HomeHdr = null,
    string? GameArguments = null, bool? ViaSteam = null)
{
    internal const string ExecuteOption = "-execute";
    private const string ProfileCommand = "game-profile";
    internal bool MatchesName(string name) => string.Equals(Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase);

    internal static string CommandArguments(string name, string command = ProfileCommand)
    {
        var result = new StringBuilder(ExecuteOption).Append(' ').Append(command).Append(" \"");
        int slashes = 0;
        // Windows preserves ordinary backslashes, but consumes escapes before a quote (including the closing quote).
        foreach (char ch in name)
        {
            if (ch == '\\') { slashes++; continue; }
            result.Append('\\', ch == '"' ? slashes * 2 + 1 : slashes).Append(ch);
            slashes = 0;
        }
        return result.Append('\\', slashes * 2).Append('"').ToString();
    }

    internal static bool ModeValid(int value) => (value >> 8) is 0x21 or 0x22;
    internal bool Valid => Id != Guid.Empty && !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Monitor) &&
        !string.IsNullOrWhiteSpace(MonitorName) && Home.Valid && Game.Valid && Home.Source == Game.Source &&
        !string.IsNullOrWhiteSpace(Executable) && Path.IsPathFullyQualified(Executable) &&
        string.Equals(Path.GetExtension(Executable), ".exe", StringComparison.OrdinalIgnoreCase) && Shortcut is not { IsValid: false };

    internal static string Describe(int mode, bool gx39)
    {
        bool on = (mode >> 8) == 0x21;
        int index = mode & 255;
        string format = (on, index) switch
        {
            (_, 0) => UiText.Get("LaunchFull"),
            (true, 1) => "21:9 · 39″",
            (true, 2) => "21:9 · 34″",
            (true, 3) or (false, 1) => "16:9 · 37″",
            (true, 4) => "16:9 · 27″",
            (true, 5) => "16:9 · 24″",
            (true, 6) or (false, 3) => "16:9",
            (true, 7) or (false, 2) => "16:9 · 24.5″",
            (true, 8) or (false, 4) => "24.5″",
            _ => UiText.Get("LaunchFormat", index)
        };
        string group = gx39 ? UiText.Get("LaunchHz", on ? 330 : 165) : UiText.Get(on ? "LaunchFast" : "LaunchNative");
        return $"{group} · {format}";
    }

    internal static Mutex MutexFor(string kind, string monitor)
    {
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(monitor.ToUpperInvariant())));
        return new Mutex(false, @"Local\PCRest.Dual." + kind + "." + key);
    }
    internal static bool Acquire(Mutex mutex, int timeout)
    {
        try { return mutex.WaitOne(timeout); }
        catch (AbandonedMutexException) { return true; }
    }

    internal static void Start(CommandId command)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        bool toggle = command.Target == CommandTarget.ToggleFormat;
        start.ArgumentList.Add(toggle ? "--toggle-monitor" : "--launch-profile");
        start.ArgumentList.Add(toggle ? command.Screen! : command.Preset.ToString("D"));
        Process.Start(start)?.Dispose();
    }
    internal static int Run(string[] args)
    {
        bool byName = args[0].Equals(ExecuteOption, StringComparison.OrdinalIgnoreCase);
        try
        {
            var settings = UserSettings.Load();
            UiText.Use(settings.Language);
            if (byName)
            {
                if (args.Length != 3 || !args[1].Equals(ProfileCommand, StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(args[2]))
                    return ReportCommandError(UiText.Get("LaunchCommandUsage", "PCRest.exe " + CommandArguments("Q2PRO-X")), 2);

                var matches = settings.Launches.Where(profile => profile.MatchesName(args[2])).Take(2).ToArray();
                if (matches.Length != 1)
                    return ReportCommandError(UiText.Get(matches.Length == 0 ? "LaunchNameMissing" : "LaunchNameAmbiguous", args[2]), 1);
                matches[0].Run();
            }
            else if (args[0] == "--toggle-monitor")
                (settings.FindToggle(args[1]) ?? throw new RestUnavailableException("LaunchMissing")).Run();
            else if (Guid.TryParseExact(args[1], "D", out var guid) && settings.FindLaunch(guid) is { } profile)
                profile.Run();
            else throw new RestUnavailableException("LaunchMissing");
            return 0;
        }
        catch (Exception e)
        {
            if (byName) return ReportCommandError(Error(e), 1);
            WindowsNative.MessageBox(0, Error(e), App.Name, 0x10);
            return 1;
        }
    }

    internal static int ReportCommandError(string message, int exitCode)
    {
        using var stderr = Console.OpenStandardError();
        if (stderr == Stream.Null)
            WindowsNative.MessageBox(0, message, App.Name, 0x10);
        else
        {
            using var writer = new StreamWriter(stderr, new UTF8Encoding(false));
            writer.WriteLine(message);
        }
        return exitCode;
    }
    internal static string Error(Exception e) => e is RestUnavailableException r ? UiText.Get(r.Key) : e.Message;

    internal void Run(bool returnToInitial = false, CancellationToken cancellation = default)
    {
        if (!File.Exists(Executable)) throw new FileNotFoundException(UiText.Get("LaunchFileMissing", Executable));
        using var owner = MutexFor("profile", Monitor);
        if (!Acquire(owner, 0)) throw new RestUnavailableException("LaunchInUse");
        try
        {
            using var transition = MutexFor("transition", Monitor);
            if (!Acquire(transition, 0)) throw new RestUnavailableException("LaunchTransitionBusy");
            ProfileProcess process;
            bool initialHdr;
            DisplayFormat initialMode;
            try
            {
                var device = DualDisplay.Find(Monitor);
                var initial = MonitorModeCache.ForAction(device, Game.Source);
                initialMode = initial.Current;
                if ((!returnToInitial && !initial.Modes.Contains(Home)) || !initial.Modes.Contains(Game)) throw new RestUnavailableException("LaunchUnavailable");
                initialHdr = HdrDisplays.ProfileEnabled(device);
                bool changed = false;
                try
                {
                    EnsureMode(Monitor, Game, ref changed);
                    HdrDisplays.ApplyProfile(Monitor, GameHdr ?? initialHdr, ref changed);
                    cancellation.ThrowIfCancellationRequested();
                    process = new ProfileProcess(Executable, GameArguments, ViaSteam, cancellation);
                }
                catch (Exception failure)
                {
                    if (changed) Rollback(Monitor, initial.Current, failure, initialHdr);
                    throw;
                }
            }
            finally { transition.ReleaseMutex(); }
            try { using (process) process.Wait(cancellation); }
            finally
            {
                // Manual switching remains available while the application is open.
                if (!Acquire(transition, 60000)) throw new RestUnavailableException("LaunchTransitionBusy");
                try { RestoreMode(Monitor, returnToInitial ? initialMode : Home, returnToInitial ? initialHdr : HomeHdr ?? initialHdr, cancellation); }
                finally { transition.ReleaseMutex(); }
            }
        }
        finally { owner.ReleaseMutex(); }
    }

    internal static void Rollback(string key, DisplayFormat initial, Exception failure, bool? initialHdr = null)
    {
        try { RestoreMode(key, initial, initialHdr); }
        catch (Exception undo)
        {
            throw new InvalidOperationException(Error(failure) + "\n\n" + UiText.Get("LaunchRestoreFailed", Error(undo)), failure);
        }
    }

    private static void RestoreMode(string key, DisplayFormat mode, bool? hdr, CancellationToken cancellation = default)
    {
        bool restoring = false;
        while (true)
        {
            try
            {
                EnsureMode(key, mode, ref restoring);
                if (hdr.HasValue) HdrDisplays.ApplyProfile(key, hdr.Value, ref restoring);
                return;
            }
            catch (RestUnavailableException e) when (e.Key == "ModeDesktopInactive")
            {
                // Windows blocks driver changes while the screen saver or lock screen owns input.
                // Wait for the user's desktop without dismissing or altering either one.
                do { if (cancellation.WaitHandle.WaitOne(1000)) throw; } while (!WindowsNative.IsInputDesktop());
            }
        }
    }

    internal static void EnsureMode(string key, DisplayFormat format, ref bool changeAttempted)
    {
        if (format.Driver is { } driver)
        {
            DisplayTiming.Apply(key, driver, ref changeAttempted);
            return;
        }
        int wanted = format.PanelCode;
        // The EDID and even the Windows display path can change during a Dual Mode transition.
        // Read a fresh handle each time. Never issue the mode change again while the panel reconnects.
        var timer = Stopwatch.StartNew();
        bool submitted = false;
        DisplayTiming.DesktopState? beforeSwitch = null, lastDesktop = null;
        long switchedAt = 0, stableSince = 0;
        while (timer.Elapsed < TimeSpan.FromSeconds(25))
        {
            try
            {
                var display = DualDisplay.Find(key);
                bool selected;
                if (display.Gx45Bank != 0 && (submitted || display.Gx45Bank == wanted))
                    selected = display.Gx45Bank == wanted;
                else selected = DualDisplay.WithChannel(display, ch =>
                {
                    int value = ch.Current();
                    if (value != wanted && !submitted)
                    {
                        beforeSwitch = DisplayTiming.ReadDesktop(display);
                        switchedAt = timer.ElapsedMilliseconds;
                        submitted = true;
                        ch.Write(wanted);
                    }
                    return value == wanted;
                });
                // The monitor confirms the hardware format. Windows restores its own desktop
                // configuration for that format, which can use any resolution or refresh rate.
                var desktop = selected ? DisplayTiming.ReadDesktop(display) : null;
                long now = timer.ElapsedMilliseconds;
                if (desktop != lastDesktop)
                {
                    lastDesktop = desktop;
                    stableSince = now;
                }
                else if (desktop.HasValue && (!submitted ||
                    (now - stableSince >= 1000 && (desktop != beforeSwitch || now - switchedAt >= 3500))))
                    return;
            }
            catch (Exception e) when (e is Win32Exception or RestUnavailableException) { lastDesktop = null; }
            finally { changeAttempted |= submitted; }
            Thread.Sleep(400);
        }
        throw new RestUnavailableException("LaunchTimeout");
    }
}
