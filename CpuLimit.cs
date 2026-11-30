using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DisplayRest;

internal sealed record CpuProfile(bool MHz = false, uint Value = 75, uint Minutes = 0)
{
    [JsonIgnore]
    internal bool Valid => (MHz ? Value is >= 100 and <= 64000 : Value is >= 1 and <= 100) &&
        Minutes <= int.MaxValue;
}

internal sealed record CpuValue(Guid Setting, uint Ac, uint Dc);
internal sealed record CpuSession(Guid Scheme, CpuProfile Profile, DateTimeOffset? Until,
    CpuValue[] Original, bool Pending);

internal sealed class CpuLimit
{
    private static readonly Guid Group = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid Min = new("893dee8e-2bef-41e0-89c6-b55d0929964c");
    private static readonly Guid Min1 = new("893dee8e-2bef-41e0-89c6-b55d0929964d");
    private static readonly Guid Max = new("bc5038f7-23e0-4960-96da-33abaf5935ec");
    private static readonly Guid Max1 = new("bc5038f7-23e0-4960-96da-33abaf5935ed");
    private static readonly Guid Frequency = new("75b0ae3f-bce0-45a7-8c89-c9611c25e100");
    private static readonly Guid Frequency1 = new("75b0ae3f-bce0-45a7-8c89-c9611c25e101");
    private static readonly Guid[] PercentSettings = [Min, Min1, Max, Max1];
    private static readonly Guid[] FrequencySettings = [Frequency, Frequency1];
    private static readonly string FileName = Path.Combine(UserSettings.Folder, "cpu-limit.json");

    internal CpuSession? Current { get; private set; }
    private bool _loaded;

    internal void Load()
    {
        if (_loaded) return;
        try
        {
            var state = JsonSerializer.Deserialize(File.ReadAllBytes(FileName), SettingsJson.Default.CpuSession);
            if (state is not { Profile.Valid: true, Original.Length: > 0 and <= 6 } || state.Scheme == Guid.Empty ||
                state.Original.Any(v => v == null || (!PercentSettings.Contains(v.Setting) && !FrequencySettings.Contains(v.Setting))) ||
                state.Original.DistinctBy(v => v.Setting).Count() != state.Original.Length ||
                (state.Profile.Minutes == 0) != (state.Until == null))
                throw new InvalidDataException();
            Current = state;
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        _loaded = true;
    }

    internal void Apply(CpuProfile profile)
    {
        if (!profile.Valid) throw new RestUnavailableException("CpuInvalid");
        Load();
        if (Current?.Pending == true) Restore();
        var previous = Current;
        var scheme = PowerPlan.ActiveId();
        if (previous != null && previous.Scheme != scheme)
            throw new RestUnavailableException("CpuPlanChanged");

        var desiredKeys = profile.MHz ? FrequencySettings : PercentSettings;
        var originals = previous?.Original.ToDictionary(v => v.Setting) ?? new Dictionary<Guid, CpuValue>();
        var targets = new List<CpuValue>();
        var before = new List<CpuValue>();
        foreach (var key in originals.Keys.Union(desiredKeys).ToArray())
        {
            var live = ReadValue(scheme, key);
            if (live == null)
            {
                if (originals.ContainsKey(key) || key == Max || key == Frequency)
                    throw new RestUnavailableException("CpuUnsupported");
                continue;
            }
            before.Add(live);
            originals.TryAdd(key, live);
            var original = originals[key];
            targets.Add(desiredKeys.Contains(key)
                ? original with { Ac = Ceiling(original.Ac, profile), Dc = Ceiling(original.Dc, profile) }
                : original);
        }

        DateTimeOffset? until = profile.Minutes == 0 ? null : DateTimeOffset.UtcNow.AddMinutes(profile.Minutes);
        var pending = new CpuSession(scheme, profile, until, originals.Values.ToArray(), true);
        Persist(pending); // A crash from here on must still leave a recoverable baseline.
        try
        {
            WriteValues(scheme, targets, requireActive: true);
            Persist(pending with { Original = pending.Original.Where(v => desiredKeys.Contains(v.Setting)).ToArray(), Pending = false });
        }
        catch
        {
            WriteValues(scheme, before, requireActive: false);
            Persist(previous);
            throw;
        }
    }

    internal void Restore()
    {
        Load();
        if (Current is not { } state) return;
        if (!state.Pending) Persist(state with { Pending = true });
        if (PowerPlan.ActiveId() == state.Scheme || PowerPlan.Exists(state.Scheme))
            WriteValues(state.Scheme, state.Original, requireActive: false);
        Persist(null);
    }

    private static uint Ceiling(uint original, CpuProfile p) =>
        p.MHz && original == 0 ? p.Value : Math.Min(original, p.Value);

    private static CpuValue? ReadValue(Guid scheme, Guid key)
    {
        uint result = PowerPlan.PowerReadACValueIndex(0, in scheme, in Group, in key, out var ac);
        if (result is 2 or 50 or 1168) return null;
        PowerPlan.Check(result);
        PowerPlan.Check(PowerPlan.PowerReadDCValueIndex(0, in scheme, in Group, in key, out var dc));
        return new(key, ac, dc);
    }

    private static void WriteValues(Guid scheme, IReadOnlyList<CpuValue> values, bool requireActive)
    {
        if (requireActive && PowerPlan.ActiveId() != scheme)
            throw new RestUnavailableException("CpuPlanChanged");
        foreach (var value in values)
        {
            var key = value.Setting;
            var current = ReadValue(scheme, key) ?? throw new RestUnavailableException("CpuUnsupported");
            if (current.Ac != value.Ac)
                PowerPlan.Check(PowerPlan.PowerWriteACValueIndex(0, in scheme, in Group, in key, value.Ac));
            if (current.Dc != value.Dc)
                PowerPlan.Check(PowerPlan.PowerWriteDCValueIndex(0, in scheme, in Group, in key, value.Dc));
        }
        if (PowerPlan.ActiveId() == scheme)
            PowerPlan.Check(PowerPlan.PowerSetActiveScheme(0, in scheme));
        else if (requireActive)
            throw new RestUnavailableException("CpuPlanChanged");
        foreach (var value in values)
            if (ReadValue(scheme, value.Setting) != value)
                throw new RestUnavailableException("CpuReadbackFailed");
    }

    private void Persist(CpuSession? state)
    {
        if (state == null)
            File.Delete(FileName);
        else
        {
            Directory.CreateDirectory(UserSettings.Folder);
            string temp = FileName + ".tmp";
            try
            {
                using (var file = File.Create(temp))
                {
                    JsonSerializer.Serialize(file, state, SettingsJson.Default.CpuSession);
                    file.Flush(flushToDisk: true);
                }
                File.Move(temp, FileName, overwrite: true);
            }
            finally { File.Delete(temp); }
        }
        Current = state;
    }

    internal static bool IsError(Exception e) => e is Win32Exception or IOException or InvalidDataException or
        UnauthorizedAccessException or RestUnavailableException or JsonException or SecurityException;

    internal static string ErrorText(Exception error) => error is RestUnavailableException unavailable
        ? UiText.Get(unavailable.Key) : UiText.Get("CpuError", error is Win32Exception native ? native.NativeErrorCode : error.HResult);
}
