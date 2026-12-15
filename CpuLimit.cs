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
    CpuValue[] Original, bool Pending, bool Temporary = false, CpuProfile? Manual = null);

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

    internal CpuSession? Current { get; private set; }
    private bool _loaded;
    private CpuProfile? _watched, _preset;
    internal CpuProfile? Manual => Current is { Temporary: true } s ? s.Manual : Current?.Profile;
    internal bool InPreset => _preset != null;
    internal bool Watching => _watched != null;
    internal bool Combined => InPreset && Watching || Manual != null && (InPreset || Watching);

    // Percent and MHz are independent ceilings. Only compare values in the same unit.
    internal IEnumerable<CpuProfile> EffectiveLimits =>
        new[] { Manual, _watched, _preset }.OfType<CpuProfile>()
            .GroupBy(p => p.MHz).OrderBy(g => g.Key).Select(g => g.MinBy(p => p.Value)!);

    internal void Load()
    {
        if (_loaded) return;
        Current = ProfileStore.Read().LocalRecovery.Cpu;
        Validate(Current);
        _loaded = true;
    }

    internal static void Validate(CpuSession? state)
    {
        if (state != null && (state is not { Profile.Valid: true, Original.Length: > 0 and <= 6 } || state.Scheme == Guid.Empty ||
                state.Original.Any(v => v == null || (!PercentSettings.Contains(v.Setting) && !FrequencySettings.Contains(v.Setting))) ||
                state.Original.DistinctBy(v => v.Setting).Count() != state.Original.Length ||
                state.Manual is { Valid: false } ||
                ((state.Temporary ? state.Manual?.Minutes ?? 0 : state.Profile.Minutes) == 0) != (state.Until == null)))
                throw new InvalidDataException();
    }

    internal void Apply(CpuProfile profile)
    {
        if (!profile.Valid) throw new RestUnavailableException("CpuInvalid");
        DateTimeOffset? until = profile.Minutes == 0 ? null : DateTimeOffset.UtcNow.AddMinutes(profile.Minutes);
        Update(profile, until, _watched, _preset);
    }

    internal void Restore() => Update(null, null, _watched, _preset);

    internal void RestoreManual(CpuProfile? profile, DateTimeOffset? until)
    {
        if (until <= DateTimeOffset.UtcNow) Restore();
        else Update(profile, until, _watched, _preset);
    }

    internal void SetWatched(CpuProfile? profile) => SetTemporary(profile, _preset);
    internal void SetPreset(CpuProfile? profile) => SetTemporary(_watched, profile);

    private void SetTemporary(CpuProfile? watched, CpuProfile? preset)
    {
        Load();
        if (watched == _watched && preset == _preset && Current?.Pending != true &&
            (Current?.Temporary == true) == (watched != null || preset != null) &&
            (Current is not { Temporary: true, Manual: null } || Current.Scheme == PowerPlan.ActiveId())) return;
        Update(Manual, Current?.Until, watched, preset);
        _watched = watched;
        _preset = preset;
    }

    // Recompute overlapping limits from the same AC/DC baseline. A manual timer keeps
    // its original expiry even when a watched app and a preset are both running.
    private void Update(CpuProfile? manual, DateTimeOffset? until, CpuProfile? watched, CpuProfile? preset)
    {
        Load();
        if (Current?.Pending == true) RestoreBaseline();
        var previous = Current;
        if ((preset ?? watched ?? manual) is not { } profile)
        {
            RestoreBaseline();
            return;
        }
        var scheme = PowerPlan.ActiveId();
        if (previous != null && previous.Scheme != scheme)
        {
            if (manual == null)
            {
                // A running app can outlive a power-plan switch. Restore the old AC/DC
                // values before taking a separate snapshot of the newly active plan.
                RestoreBaseline();
                previous = null;
            }
            else
            {
                // A manual limit belongs to the plan it was applied to. Allow removing
                // overlays, but never silently add new ones to an inactive plan.
                if (manual != Manual || watched != null && watched != _watched || preset != null && preset != _preset)
                    throw new RestUnavailableException("CpuPlanChanged");
                scheme = previous.Scheme;
            }
        }
        var limits = new[] { manual, watched, preset }.OfType<CpuProfile>().ToArray();
        var desiredKeys = limits.SelectMany(p => p.MHz ? FrequencySettings : PercentSettings).Distinct().ToArray();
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
            var target = original;
            foreach (var limit in limits)
                if (limit.MHz == FrequencySettings.Contains(key))
                    target = target with { Ac = Ceiling(target.Ac, limit), Dc = Ceiling(target.Dc, limit) };
            targets.Add(target);
        }

        bool temporary = watched != null || preset != null;
        var pending = new CpuSession(scheme, profile, until, originals.Values.ToArray(), true, temporary, temporary ? manual : null);
        bool requireActive = previous == null || manual != Manual;
        Persist(pending); // A crash from here on must still leave a recoverable baseline.
        try
        {
            WriteValues(scheme, targets, requireActive);
            Persist(pending with { Original = pending.Original.Where(v => desiredKeys.Contains(v.Setting)).ToArray(), Pending = false });
        }
        catch
        {
            WriteValues(scheme, before, requireActive: false);
            Persist(previous);
            throw;
        }
    }

    private void RestoreBaseline()
    {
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
        ProfileStore.Change(p => p.LocalRecovery = p.LocalRecovery with { Cpu = state });
        Current = state;
    }

    internal static bool IsError(Exception e) => ProfileStore.IsError(e) || e is Win32Exception or RestUnavailableException;

    internal static string ErrorText(Exception error) => error is RestUnavailableException unavailable
        ? UiText.Get(unavailable.Key) : UiText.Get("CpuError", error is Win32Exception native ? native.NativeErrorCode : error.HResult);
}
