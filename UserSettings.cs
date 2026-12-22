using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace DisplayRest;

[Flags]
internal enum Modifiers
{
    None = 0,
    Ctrl = 1,
    Shift = 2,
    Alt = 4,
    Win = 8
}

internal sealed record Shortcut(int Key, Modifiers Modifiers,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] GamepadButtons Gamepad = GamepadButtons.None)
{
    internal const int Pause = 0x13;
    internal const int ScrollLock = 0x91;
    internal const int ControlBreak = 0x03;

    internal bool IsGamepad => Gamepad != GamepadButtons.None;

    internal bool IsValid => IsGamepad
        ? Key == 0 && Modifiers == Modifiers.None && (Gamepad & ~GamepadButtons.Supported) == 0
        : Key is >= 0 and <= 254 &&
        (Key != 0 || Modifiers != Modifiers.None) &&
        (Modifiers & ~(Modifiers.Ctrl | Modifiers.Shift | Modifiers.Alt | Modifiers.Win)) == 0;

    internal static ReadOnlySpan<int> ModifierKeys => [0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C];

    internal static Modifiers ModifierFor(int key) => key switch
    {
        0x11 or 0xA2 or 0xA3 => Modifiers.Ctrl,
        0x10 or 0xA0 or 0xA1 => Modifiers.Shift,
        0x12 or 0xA4 or 0xA5 => Modifiers.Alt,
        0x5B or 0x5C => Modifiers.Win,
        _ => Modifiers.None
    };

    public override string ToString()
    {
        if (IsGamepad)
            return GamepadLabels.Format(Gamepad);

        var keys = new List<string>();
        if (Modifiers.HasFlag(Modifiers.Ctrl)) keys.Add("Ctrl");
        if (Modifiers.HasFlag(Modifiers.Shift)) keys.Add("Shift");
        if (Modifiers.HasFlag(Modifiers.Alt)) keys.Add("Alt");
        if (Modifiers.HasFlag(Modifiers.Win)) keys.Add("Win");
        if (Key != 0) keys.Add(KeyName(Key));
        return string.Join(" + ", keys);
    }

    private static string KeyName(int key)
    {
        if (key is >= 0x70 and <= 0x87)
            return $"F{key - 0x6F}";
        if (key is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A)
            return ((char)key).ToString();
        if (key is >= 0x60 and <= 0x69)
            return $"Num {key - 0x60}";

        return key switch
        {
            Pause => "Pause",
            ScrollLock => "Scroll Lock",
            ControlBreak => "Break",
            0x1B => "Esc",
            0x20 => "Space",
            0x2C => "Print Screen",
            0x90 => "Num Lock",
            _ => WindowsKeyName(key)
        };
    }

    private static string WindowsKeyName(int key)
    {
        uint scan = WindowsNative.MapVirtualKey((uint)key, 4); // MAPVK_VK_TO_VSC_EX
        int parameter = (int)((scan & 0xFF) << 16);
        if ((scan & 0xFF00) == 0xE000)
            parameter |= 1 << 24;

        var label = new StringBuilder(80);
        return WindowsNative.GetKeyNameText(parameter, label, label.Capacity) > 0 ? label.ToString() : $"VK {key:X2}";
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<LanguagePreference>))]
internal enum LanguagePreference { System, Russian, English }

internal sealed record ScreenBinding(string Key, string Name, Shortcut Shortcut);

internal sealed record KeyMap(Guid Id, string Name, Shortcut Input, Shortcut Output, bool Enabled)
{
    internal const int Limit = 10;
    internal bool IsValid => Id != Guid.Empty && !string.IsNullOrWhiteSpace(Name) && Name.Length <= RestPreset.MaxName &&
        Input is { IsValid: true } && Output is { IsValid: true, IsGamepad: false };
}

internal sealed record UserSettings(Shortcut? Shortcut = null, bool WakeByMouse = true, bool WakeByKeyboard = true,
    LanguagePreference Language = LanguagePreference.System, bool CloseToTray = true, bool StartInTray = false,
    bool AutoUpdate = false, Shortcut? SleepShortcut = null, Shortcut? HdrShortcut = null,
    Shortcut? GamepadShortcut = null, string? HdrTarget = null, ulong GamepadTarget = 0,
    RestPreset[]? Presets = null, Shortcut? BlackScreenShortcut = null, int UpdateIntervalHours = 24,
    ScreenBinding[]? ScreenBindings = null, Shortcut? CycleOutputShortcut = null, Shortcut? GamepadMouseShortcut = null,
    CpuProfile? Cpu = null, Shortcut? CpuShortcut = null, KeyMap[]? KeyMaps = null,
    Shortcut? IdlePauseShortcut = null, int IdleRepeatSeconds = UserSettings.DefaultIdleRepeat, LaunchProfile[]? LaunchProfiles = null,
    FormatToggle[]? FormatToggles = null, Dictionary<string, SavedMonitorModes>? MonitorModes = null,
    CpuWatch? CpuApplications = null, bool IdlePauseEnabled = false, UpdateReminder? Reminder = null,
    BatteryOptions? TrayBattery = null, GuideFormat HelpFormat = GuideFormat.Pdf)
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "DisplayRest";
    internal const int DefaultIdleRepeat = 60, MaxIdleRepeat = 86400;
    internal static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DisplayRest");
    internal static UserSettings Load() => ProfileStore.Read().Settings;

    internal static UserSettings Validate(UserSettings settings)
    {
        if (settings.TrayBattery is { Valid: false }) settings = settings with { TrayBattery = null };
        if (!Enum.IsDefined(settings.HelpFormat)) settings = settings with { HelpFormat = GuideFormat.Pdf };
        if (settings.Launches.Any(p => p is not { Valid: true }) || settings.Launches.Select(p => p.Id).Distinct().Count() != settings.Launches.Length)
            throw new InvalidDataException("Invalid display launch profile.");
        if (settings.Toggles.Any(t => t is not { Valid: true }) ||
            settings.Toggles.Select(t => t.Monitor).Distinct(DisplayOutput.Keys).Count() != settings.Toggles.Length)
            throw new InvalidDataException("Invalid monitor format toggle.");
        if (settings.IdleRepeatSeconds is < 1 or > MaxIdleRepeat)
            settings = settings with { IdleRepeatSeconds = DefaultIdleRepeat };
        if (settings.Maps.Length > KeyMap.Limit || settings.Maps.Any(m => m is not { IsValid: true }) ||
            settings.Maps.Select(m => m.Id).Distinct().Count() != settings.Maps.Length)
            throw new InvalidDataException("Invalid keyboard mapping.");
        if (settings.Screens.Any(s => s is null || string.IsNullOrWhiteSpace(s.Key) ||
            string.IsNullOrWhiteSpace(s.Name) || s.Shortcut is not { IsValid: true }) ||
            settings.Screens.Select(s => s.Key).Distinct(DisplayOutput.Keys).Count() != settings.Screens.Length ||
            settings.Bindings().Any(binding => !binding.Key.IsValid) ||
            (settings.Shortcut is null && !settings.WakeByMouse && !settings.WakeByKeyboard))
            throw new InvalidDataException("В файле параметров указана недопустимая комбинация пробуждения.");
        if (settings.PresetList.Length > RestPreset.Limit ||
            settings.PresetList.Any(preset => preset is null || !preset.IsValid()) ||
            settings.PresetList.Select(preset => preset.Id).Distinct().Count() != settings.PresetList.Length ||
            settings.Bindings().GroupBy(binding => binding.Key).Any(group => group.Count() > 1))
            throw new InvalidDataException("Файл параметров содержит недопустимый пресет или повторяющуюся горячую клавишу.");
        if (settings.UpdateIntervalHours is not (1 or 12 or 24))
            settings = settings with { UpdateIntervalHours = 24 };
        if (settings.CpuApplications is { Valid: false }) throw new InvalidDataException("Invalid CPU application rule.");
        if (settings.Cpu is { Valid: false })
            settings = settings with { Cpu = null };
        return Enum.IsDefined(settings.Language) ? settings : settings with { Language = LanguagePreference.System };
    }

    [JsonIgnore]
    internal RestPreset[] PresetList => Presets ?? [];

    internal RestPreset? FindPreset(Guid id) => Array.Find(PresetList, preset => preset.Id == id);

    [JsonIgnore]
    internal KeyMap[] Maps => KeyMaps ?? [];

    internal KeyMap? FindMap(Guid id) => Array.Find(Maps, m => m.Id == id);

    [JsonIgnore]
    internal ScreenBinding[] Screens => ScreenBindings ?? [];

    internal ScreenBinding? FindScreen(string? key) => Array.Find(Screens, s => DisplayOutput.Keys.Equals(s.Key, key));

    internal UserSettings SetScreenShortcut(string key, string name, Shortcut? shortcut)
    {
        var saved = Screens.Where(s => !DisplayOutput.Keys.Equals(s.Key, key)).ToList();
        if (shortcut != null)
            saved.Add(new(key, name, shortcut));
        return this with { ScreenBindings = saved.ToArray() };
    }

    internal Shortcut? ShortcutFor(CommandTarget target) => target switch
    {
        CommandTarget.Displays => Shortcut,
        CommandTarget.Sleep => SleepShortcut,
        CommandTarget.Hdr => HdrShortcut,
        CommandTarget.Gamepads => GamepadShortcut,
        CommandTarget.BlackScreen => BlackScreenShortcut,
        CommandTarget.CycleOutput => CycleOutputShortcut,
        CommandTarget.GamepadMouse => GamepadMouseShortcut,
        CommandTarget.CpuLimit => CpuShortcut,
        CommandTarget.PauseIdleSleep => IdlePauseShortcut,
        _ => null
    };

    internal UserSettings SetShortcut(CommandTarget target, Shortcut? key) => target switch
    {
        CommandTarget.Displays => this with { Shortcut = key },
        CommandTarget.Sleep => this with { SleepShortcut = key },
        CommandTarget.Hdr => this with { HdrShortcut = key },
        CommandTarget.Gamepads => this with { GamepadShortcut = key },
        CommandTarget.BlackScreen => this with { BlackScreenShortcut = key },
        CommandTarget.CycleOutput => this with { CycleOutputShortcut = key },
        CommandTarget.GamepadMouse => this with { GamepadMouseShortcut = key },
        CommandTarget.CpuLimit => this with { CpuShortcut = key },
        CommandTarget.PauseIdleSleep => this with { IdlePauseShortcut = key },
        _ => throw new ArgumentOutOfRangeException(nameof(target))
    };

    internal IEnumerable<(Shortcut Key, CommandId Command)> Bindings()
    {
        if (Shortcut is { } displays) yield return (displays, new(CommandTarget.Displays));
        if (SleepShortcut is { } sleep) yield return (sleep, new(CommandTarget.Sleep));
        if (HdrShortcut is { } hdr) yield return (hdr, new(CommandTarget.Hdr));
        if (GamepadShortcut is { } gamepad) yield return (gamepad, new(CommandTarget.Gamepads));
        if (BlackScreenShortcut is { } black) yield return (black, new(CommandTarget.BlackScreen));
        foreach (var screen in Screens)
            yield return (screen.Shortcut, new(CommandTarget.SingleOutput, Screen: screen.Key));
        if (CycleOutputShortcut is { } cycle) yield return (cycle, new(CommandTarget.CycleOutput));
        if (GamepadMouseShortcut is { } mouse) yield return (mouse, new(CommandTarget.GamepadMouse));
        if (CpuShortcut is { } cpu) yield return (cpu, new(CommandTarget.CpuLimit));
        if (IdlePauseShortcut is { } idle) yield return (idle, new(CommandTarget.PauseIdleSleep));
        foreach (var profile in Launches)
            if (profile.Shortcut is { } key) yield return (key, new(CommandTarget.Launch, profile.Id));
        foreach (var toggle in Toggles)
            if (toggle.Shortcut is { } key) yield return (key, new(CommandTarget.ToggleFormat, Screen: toggle.Monitor));
        foreach (var map in Maps)
            if (map.Enabled) yield return (map.Input, new(CommandTarget.KeyMap, map.Id));
        foreach (var preset in PresetList)
            if (preset?.Shortcut is { } key)
                yield return (key, new(CommandTarget.Preset, preset.Id));
    }

    internal CommandId? Conflict(Shortcut key, CommandId owner)
    {
        foreach (var (bound, command) in Bindings())
            if (bound == key && command != owner)
                return command;
        return null;
    }

    internal void Save() => ProfileStore.Change(p => p.Settings = this with { MonitorModes = p.Settings.MonitorModes });
    internal LaunchProfile[] Launches => LaunchProfiles ?? [];
    internal LaunchProfile? FindLaunch(Guid id) => Array.Find(Launches, profile => profile.Id == id);
    internal FormatToggle[] Toggles => FormatToggles ?? [];
    internal FormatToggle? FindToggle(string? key) => Array.Find(Toggles, t => DisplayOutput.Keys.Equals(t.Monitor, key));

    internal static string StartupCommand => $"\"{Environment.ProcessPath}\" --tray";

    internal static string? RegisteredStartup()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(RunValue) as string;
    }

    internal static void SetStartup(bool enable)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enable)
            key.SetValue(RunValue, StartupCommand, RegistryValueKind.String);
        else
            key.DeleteValue(RunValue, throwOnMissingValue: false);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(UserSettings))]
[JsonSerializable(typeof(DriverMode))]
[JsonSerializable(typeof(CpuSession))]
[JsonSerializable(typeof(CoreRuleState))]
[JsonSerializable(typeof(ProfileDocument))]
internal partial class SettingsJson : JsonSerializerContext;
