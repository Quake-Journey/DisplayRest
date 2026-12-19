using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace DisplayRest;

internal sealed record SavedMonitorModes(FormatCatalog[] Catalogs, bool Complete, string? WindowsId = null,
    string? MonitorKey = null, bool WindowsDdcChecked = false);

internal static class MonitorModeCache
{
    internal sealed record Snapshot(FormatCatalog[] Catalogs, Exception? Error = null);
    internal sealed record Selection(DualDisplay.Device[] Devices, DualDisplay.Device? Device, Snapshot Snapshot);
    private static readonly object Gate = new();
    private static readonly Dictionary<(ProfileLocation, string), Task<Snapshot>> Catalogs = new();
    private static Task<DualDisplay.Device[]>? _devices;

    internal static void TopologyChanged() { lock (Gate) _devices = null; }
    internal static void StorageChanged() { lock (Gate) { Catalogs.Clear(); _devices = null; } }

    internal static void DiscoverConnected() => _ = Task.Run(async () =>
    {
        try { await Inventory(string.Empty, false).ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or Win32Exception or UnauthorizedAccessException or RestUnavailableException)
        {
            // Windows can be between topologies. The next notification or editor open retries.
            TopologyChanged();
        }
    });

    internal static uint? PortMask(string key)
    {
        int segment = key.LastIndexOf("/nv/", StringComparison.OrdinalIgnoreCase);
        return segment >= 0 && uint.TryParse(key.AsSpan(segment + 4), System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out uint mask) ? mask : null;
    }

    private static DualDisplay.Device Restore(DualDisplay.Device device, Dictionary<string, SavedMonitorModes>? stored)
    {
        if (stored == null) return device;
        var windowsId = device.WindowsIdentity;
        foreach (var (id, saved) in stored)
            if (saved?.WindowsId == windowsId && !string.IsNullOrEmpty(saved.MonitorKey))
                return device with { Key = saved.MonitorKey, StoredId = id };
        return device;
    }

    // Older Windows-only profiles can use a different numeric target ID for each EDID bank.
    private static bool IsSavedGx45(SavedMonitorModes? saved, string key)
    {
        if (!DisplayOutput.Keys.Equals(saved?.MonitorKey, key)) return false;
        var model = saved?.WindowsId?.Split('#').ElementAtOrDefault(1);
        return model is { Length: 7 } && model.StartsWith("GSM", StringComparison.OrdinalIgnoreCase) &&
            ushort.TryParse(model.AsSpan(3), System.Globalization.NumberStyles.HexNumber, null, out var product) &&
            DualDisplay.Device.BankFor45Product(product) != 0;
    }

    private static DualDisplay.Device? MatchDevice(DualDisplay.Device[] devices, string key)
    {
        var exact = devices.FirstOrDefault(d => DisplayOutput.Keys.Equals(key, d.Key));
        if (exact != null || !key.Contains("/output/", StringComparison.OrdinalIgnoreCase)) return exact;
        int suffix = key.LastIndexOf('/') + 1;
        bool canonical = key.AsSpan(suffix).Equals("45gx950a", StringComparison.OrdinalIgnoreCase);
        if (!canonical && (!uint.TryParse(key.AsSpan(suffix), out _) ||
            ProfileStore.Read().Settings.MonitorModes?.Values.Any(s => IsSavedGx45(s, key)) != true)) return null;
        var matches = devices.Where(d => d.Gx45Bank != 0 &&
            d.Key.StartsWith(key[..suffix], StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    // Actions must resolve a fresh OS route after a mode change. Restoring its key
    // from settings avoids touching any panel when executing a Windows driver profile.
    internal static DualDisplay.Device? FindConnected(string key)
    {
        var stored = ProfileStore.Read().Settings.MonitorModes;
        var devices = DualDisplay.WindowsDevices().Select(d => Restore(d, stored)).ToArray();
        var match = MatchDevice(devices, key);
        if (match != null) return match;
        return BindMissing(devices, stored).FirstOrDefault(d => DisplayOutput.Keys.Equals(key, d.Key));
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value.ToUpperInvariant())));

    private static string Identity(DualDisplay.Device device) => device.StoredId ?? Hash(device.WindowsIdentity);

    private static string LegacyIdentity(DualDisplay.Device device)
    {
        // The LG exposes different EDID product codes for the same panel in its two banks.
        string model = device.Gx39 ? "LG-39GX950B" : device.DevicePath;
        return Hash($"{ProfileStore.MachineKey}|{device.Key}|{model}|{device.Port?.Serial:X8}");
    }

    private static DualDisplay.Device[] BindMissing(DualDisplay.Device[] devices, Dictionary<string, SavedMonitorModes>? stored)
    {
        var missing = devices.Where(d => d.StoredId == null && d.Active).ToArray();
        if (missing.Length == 0) return missing;
        var knownPorts = devices.Where(d => d.StoredId != null).Select(d => (d.Path.Target.Adapter, PortMask(d.Key))).ToHashSet();
        var adapters = missing.Select(d => d.Path.Target.Adapter).ToHashSet();
        var bound = DualDisplay.BindPorts(missing, (a, mask) => adapters.Contains(a) && !knownPorts.Contains((a, mask)));
        for (int i = 0; i < bound.Length; i++)
        {
            string legacy = LegacyIdentity(bound[i]);
            if (stored != null && stored.TryGetValue(legacy, out var saved) && Valid(saved) && saved.WindowsId == null)
                bound[i] = bound[i] with { StoredId = legacy };
        }
        return bound;
    }

    private static Task<DualDisplay.Device[]> Inventory(string? selectedKey, bool refresh)
    {
        lock (Gate)
            if (_devices != null && (!refresh || !_devices.IsCompleted)) return _devices;

        return ProfileStore.Locked(() =>
        {
            var stored = ProfileStore.Read().Settings.MonitorModes;
            var scope = ProfileStore.Location;
            lock (Gate)
            {
                if (_devices != null && (!refresh || !_devices.IsCompleted)) return _devices;
                var devices = DualDisplay.WindowsDevices().Select(d => Restore(d, stored)).ToArray();
                foreach (var device in devices)
                    if (device.Active && device.StoredId is { } id && stored![id] is { } saved && Valid(saved) && CanReuse(device, saved))
                        Catalogs.TryAdd((scope, id), Task.FromResult(new Snapshot(saved.Catalogs)));
                if (!devices.Any(d => d.StoredId == null && d.Active)) return _devices = Task.FromResult(devices);

                // Only unrecognised endpoints need transport discovery. Exclude all known
                // physical outputs, including other screens connected to the same adapter.
                return _devices = Task.Run(() =>
                {
                    var bound = BindMissing(devices, stored);
                    int next = 0;
                    for (int i = 0; i < devices.Length; i++)
                    {
                        if (devices[i].StoredId != null || !devices[i].Active) continue;
                        var device = devices[i] = bound[next++];
                        if (!(selectedKey == null ? device.Primary : DisplayOutput.Keys.Equals(selectedKey, device.Key)))
                            _ = Request(device, scope, false);
                    }
                    return devices;
                });
            }
        });
    }

    private static Task<Snapshot> Request(DualDisplay.Device device, ProfileLocation scope, bool refresh)
    {
        // A cloned GDI source cannot be probed safely. Do not cache that temporary
        // condition as a finished query after Windows returns to a unique route.
        if (!device.UniqueSource && UsesWindowsDdc(device))
            return Task.FromResult(new Snapshot([], new RestUnavailableException("ModeCloned")));
        string id = Identity(device);
        lock (Gate)
        {
            if (Catalogs.TryGetValue((scope, id), out var prior) && (!refresh || !prior.IsCompleted)) return prior;
            var previous = prior?.IsCompletedSuccessfully == true ? prior.Result.Catalogs : null;
            return Catalogs[(scope, id)] = Task.Run(() => Read(device, scope, id, refresh, previous));
        }
    }

    internal static async Task<Selection> Select(string? key, bool refresh)
    {
        DualDisplay.Device[] devices = [];
        DualDisplay.Device? device = null;
        try
        {
            devices = await Inventory(key, refresh).ConfigureAwait(false);
            device = key == null ? devices.FirstOrDefault(d => d.Primary) : MatchDevice(devices, key);
            if (device == null) throw new RestUnavailableException("LaunchDisconnected");
            if (!device.Active) throw new RestUnavailableException("LaunchInactive");
            // 1.7.2 saved a complete Windows-only catalog for this model. Its two hardware
            // modes come from the EDID product ID and need no DDC read or cache migration.
            if (device.Gx45Bank != 0)
                return new(devices, device, new(FormatCatalog.Discover(device)));
            return new(devices, device, await Request(device, ProfileStore.Location, refresh).ConfigureAwait(false));
        }
        catch (Exception e) { return new(devices, device, new([], e)); }
    }

    private static bool Valid(SavedMonitorModes? saved) => saved?.Catalogs is { Length: 1 or 2 } catalogs &&
        catalogs.All(c => c?.Current.Valid == true && c.Modes is { Length: > 0 } &&
            c.Modes.Contains(c.Current) && c.Modes.All(m => m.Valid && m.Source == c.Source));

    private static bool UsesWindowsDdc(DualDisplay.Device device) =>
        device.Gx39 && device.Port == null && PortMask(device.Key) == null;

    // Up to 1.8.1 a failed Windows handle lookup could be saved as a complete
    // driver-only list. Retry once on selection, even if DDC is still unavailable.
    private static bool CanReuse(DualDisplay.Device device, SavedMonitorModes? saved) =>
        saved is { Complete: true } && (saved.WindowsDdcChecked || !UsesWindowsDdc(device) ||
            saved.Catalogs.Any(c => c.Source == FormatSource.Monitor));

    private static SavedMonitorModes? Saved(string id)
    {
        var stored = ProfileStore.Read().Settings.MonitorModes;
        return stored != null && stored.TryGetValue(id, out var saved) && Valid(saved) ? saved : null;
    }

    private static void Store(ProfileLocation scope, string id, DualDisplay.Device device, SavedMonitorModes saved) =>
        ProfileStore.Change(p =>
        {
            if (ProfileStore.Location != scope) return;
            var entries = p.Settings.MonitorModes ?? new();
            entries[id] = saved with { WindowsId = device.WindowsIdentity, MonitorKey = device.Key };
            p.Settings = p.Settings with { MonitorModes = entries };
        });

    private static Snapshot Read(DualDisplay.Device device, ProfileLocation scope, string id, bool refresh,
        FormatCatalog[]? previous, bool driverOnly = false)
    {
        var known = previous ?? [];
        try
        {
            using var mutex = LaunchProfile.MutexFor("catalog", id);
            if (!LaunchProfile.Acquire(mutex, 20000)) throw new RestUnavailableException("LaunchDdcBusy");
            try
            {
                var stored = Saved(id);
                if (stored != null && known.Length == 0) known = stored.Catalogs;
                var driver = known.FirstOrDefault(c => c.Source == FormatSource.Windows);
                if (!refresh && (CanReuse(device, stored) || (driverOnly && driver != null)))
                {
                    if (stored != null && stored.WindowsId == null) Store(scope, id, device, stored);
                    return new(known);
                }
                var fresh = driverOnly ? new[] { FormatCatalog.Read(device, FormatSource.Windows) } :
                    FormatCatalog.Discover(device, refresh ? null : driver);
                if (known.Any(c => !fresh.Any(f => f.Source == c.Source)))
                    return new(known, new RestUnavailableException("ModeRefreshIncomplete"));
                known = fresh;
                Store(scope, id, device, new(fresh, !driverOnly || !device.Gx39,
                    WindowsDdcChecked: !driverOnly && device.UniqueSource && UsesWindowsDdc(device)));
                return new(fresh);
            }
            finally { mutex.ReleaseMutex(); }
        }
        catch (Exception e) { return new(known, e); }
    }

    // Commands need the live state for toggling and rollback, but do not need to
    // reread the monitor's entire option table when the editor has already saved it.
    internal static FormatCatalog ForAction(DualDisplay.Device device, FormatSource source)
    {
        if (!device.Active) throw new RestUnavailableException("LaunchInactive");
        if (device.Gx45Bank != 0) return FormatCatalog.Read(device, source);
        string id = Identity(device);
        var stored = Saved(id);
        var saved = stored?.Catalogs.FirstOrDefault(c => c.Source == source);
        if (saved == null)
        {
            if (CanReuse(device, stored)) throw new RestUnavailableException("LaunchUnavailable");
            var snapshot = Read(device, ProfileStore.Location, id, false, null, source == FormatSource.Windows);
            saved = snapshot.Catalogs.FirstOrDefault(c => c.Source == source)
                ?? throw snapshot.Error ?? new RestUnavailableException("LaunchUnavailable");
        }
        DisplayFormat current;
        if (source == FormatSource.Windows)
        {
            if (!device.UniqueSource) throw new RestUnavailableException("ModeCloned");
            current = new(0, DisplayTiming.ReadDesktop(device)?.Mode ?? throw new RestUnavailableException("ModeDriverUnavailable"));
        }
        else current = new(DualDisplay.WithChannel(device, ch => ch.Current()));
        return saved with { Current = current };
    }
}
