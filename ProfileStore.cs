using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using Microsoft.Win32;

namespace DisplayRest;

internal enum ProfileLocation { Registry, Portable }
internal sealed record CorePreferences(bool Enabled, string Layout, ulong Excluded, string[] Apps);
internal sealed record MachineRecovery(CpuSession? Cpu, CoreOriginal[] Originals);

internal sealed class ProfileDocument
{
    public int Format { get; set; } = 1;
    public UserSettings Settings { get; set; } = new();
    public CorePreferences Cores { get; set; } = new(false, "", 0, []);
    public Dictionary<string, MachineRecovery> Recovery { get; set; } = new();

    [JsonIgnore]
    internal MachineRecovery LocalRecovery
    {
        get => Recovery.GetValueOrDefault(ProfileStore.MachineKey) ?? new(null, []);
        set
        {
            if (value.Cpu == null && value.Originals.Length == 0) Recovery.Remove(ProfileStore.MachineKey);
            else Recovery[ProfileStore.MachineKey] = value;
        }
    }

    [JsonIgnore]
    internal CoreRuleState CoreState
    {
        get => new(Cores.Enabled, Cores.Layout, Cores.Excluded, Cores.Apps, LocalRecovery.Originals);
        set
        {
            Cores = new(value.Enabled, value.Layout, value.Excluded, value.Apps);
            LocalRecovery = LocalRecovery with { Originals = value.Originals };
        }
    }

    internal ProfileDocument Validate()
    {
        if (Format != 1 || Settings == null || Cores == null || Recovery == null)
            throw new InvalidDataException("Invalid PC Rest profile.");
        Settings = UserSettings.Validate(Settings);
        foreach (var state in Recovery.Values)
        {
            if (state?.Originals == null) throw new InvalidDataException("Invalid recovery data.");
            CpuLimit.Validate(state.Cpu);
            CoreRule.Validate(new(Cores.Enabled, Cores.Layout, Cores.Excluded, Cores.Apps, state.Originals));
        }
        CoreRule.Validate(CoreState);
        return this;
    }
}

internal static class ProfileStore
{
    internal const string RegistryPath = @"Software\PCRest";
    private const string ValueName = "Profile";
    internal static readonly string IniPath = Path.Combine(AppContext.BaseDirectory, "PCRest.ini");
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Lazy<string> Account = new(() =>
    {
        using var id = WindowsIdentity.GetCurrent();
        return id.User?.Value ?? Environment.UserName;
    });
    private static readonly Lazy<string> Machine = new(() =>
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
        return Hash((key?.GetValue("MachineGuid") as string ?? Environment.MachineName) + "|" + Account.Value);
    });
    internal static string MachineKey => Machine.Value;
    private static readonly Lazy<string> UserLock = new(() => Hash(RegistryPath + "|" + Account.Value));
    private static readonly string FileLock = Hash(IniPath.ToUpperInvariant());
    [ThreadStatic] private static bool _locked;
    private static ProfileLocation? _location;
    internal static ProfileLocation Location => _location ??= Detect();

    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    private static ProfileLocation Detect()
    {
        try { File.GetAttributes(IniPath); return ProfileLocation.Portable; }
        catch (FileNotFoundException) { return ProfileLocation.Registry; }
        catch (DirectoryNotFoundException) { return ProfileLocation.Registry; }
    }

    // Both resources participate in a switch. Use the same lock order across sessions
    // and installations, including read/modify/write of a shared portable file.
    internal static T Locked<T>(Func<T> action)
    {
        if (_locked) return action();
        return WithMutex(UserLock.Value, () => WithMutex(FileLock, () =>
        {
            _locked = true;
            try { return action(); }
            finally { _locked = false; }
        }));
    }

    private static T WithMutex<T>(string name, Func<T> action)
    {
        using var mutex = new Mutex(false, @"Global\PCRest.Profile." + name);
        try { if (!mutex.WaitOne(1500)) throw new IOException("PC Rest profile is busy."); }
        catch (AbandonedMutexException) { }
        try { return action(); }
        finally { mutex.ReleaseMutex(); }
    }

    internal static ProfileDocument Read() => Locked(ReadActive);

    private static ProfileDocument ReadActive()
    {
        var detected = Detect();
        if (_location.HasValue && _location != detected)
            throw new IOException("Profile location changed. Reopen PC Rest.");
        _location = detected;
        if (detected == ProfileLocation.Portable) return ReadIni(IniPath);
        if (ReadRegistry() is { } stored) return stored;
        var doc = Legacy(out bool exists);
        if (exists) WriteRegistry(doc);
        return doc;
    }

    internal static void Change(Action<ProfileDocument> edit) => Locked(() =>
    {
        var document = ReadActive();
        edit(document);
        if (Location == ProfileLocation.Portable) WriteIni(document);
        else WriteRegistry(document);
        return true;
    });

    internal static UserSettings Switch(ProfileLocation target, bool copy) => Locked(() =>
    {
        var source = ReadActive();
        if (Location == target) return source.Settings;
        string backup = IniPath + ".bak";
        ProfileDocument? previous = target == ProfileLocation.Registry ? ReadRegistry() : null;
        var saved = target == ProfileLocation.Registry ? previous ?? Legacy(out _) :
            ReadOptionalIni(backup) ?? new ProfileDocument();
        var next = new ProfileDocument
        {
            Settings = copy ? source.Settings : saved.Settings,
            Cores = copy ? source.Cores : saved.Cores,
            Recovery = new(saved.Recovery)
        };
        // The current machine still needs its live undo data even when the user
        // elects to load the destination's preferences.
        next.LocalRecovery = source.LocalRecovery;
        next.Validate();
        if (target == ProfileLocation.Portable)
            WriteIni(next);
        else
        {
            // Commit the selector (presence of PCRest.ini) last. Keep the original
            // portable profile available for a later switch without migration.
            WriteRegistry(next);
            try { File.Move(IniPath, backup, overwrite: true); }
            catch
            {
                if (previous != null) WriteRegistry(previous);
                else
                {
                    using var key = Registry.CurrentUser.OpenSubKey(RegistryPath, writable: true);
                    key?.DeleteValue(ValueName, throwOnMissingValue: false);
                }
                throw;
            }
        }
        _location = target;
        MonitorModeCache.StorageChanged();
        return next.Settings;
    });

    private static ProfileDocument? ReadRegistry()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RegistryPath);
        object? value = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value == null) return null;
        if (value is not string text) throw new InvalidDataException("Invalid registry profile.");
        return Parse(text, SettingsJson.Default.ProfileDocument).Validate();
    }

    private static void WriteRegistry(ProfileDocument doc)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RegistryPath);
        key.SetValue(ValueName, JsonSerializer.Serialize(doc, SettingsJson.Default.ProfileDocument), RegistryValueKind.String);
        key.Flush();
    }

    private static ProfileDocument? ReadOptionalIni(string path)
    {
        try { return ReadIni(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private static ProfileDocument ReadIni(string path) => ProfileIni.Decode(File.ReadAllText(path, Utf8));

    private static void WriteIni(ProfileDocument doc)
    {
        string temp = IniPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(Utf8.GetBytes(ProfileIni.Encode(doc)));
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, IniPath, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    private static T Parse<T>(string text, JsonTypeInfo<T> type) where T : class =>
        JsonSerializer.Deserialize(text, type) ?? throw new InvalidDataException("Empty profile data.");

    private static T? LegacyFile<T>(string name, JsonTypeInfo<T> type) where T : class
    {
        try { return Parse(File.ReadAllText(Path.Combine(UserSettings.Folder, name), Utf8), type); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private static ProfileDocument Legacy(out bool exists)
    {
        var settings = LegacyFile("settings.json", SettingsJson.Default.UserSettings);
        var cores = LegacyFile("core-rule.json", SettingsJson.Default.CoreRuleState);
        var cpu = LegacyFile("cpu-limit.json", SettingsJson.Default.CpuSession);
        var doc = new ProfileDocument { Settings = settings ?? new() };
        if (cores != null) { CoreRule.Validate(cores); doc.CoreState = cores; }
        if (cpu != null) doc.LocalRecovery = doc.LocalRecovery with { Cpu = cpu };
        exists = settings != null || cores != null || cpu != null;
        return doc.Validate();
    }

    internal static bool IsError(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException
        or SecurityException or JsonException or DecoderFallbackException;
}
