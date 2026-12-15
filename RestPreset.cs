using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DisplayRest;

[Flags]
internal enum RestAction
{
    None = 0, Displays = 1, Sleep = 2, Hdr = 4, Gamepads = 8, Lock = 16, BlackScreen = 32,
    SingleOutput = 64, CycleOutput = 128, MouseOn = 256, MouseOff = 512, CpuOn = 1024,
    CpuOff = 2048, Delay = 4096, Application = 8192, Game = 16384
}
internal enum HdrMode { Toggle, On, Off }
internal enum CommandTarget { Displays, Sleep, Hdr, Gamepads, Preset, BlackScreen, SingleOutput, CycleOutput, GamepadMouse, CpuLimit, KeyMap, PauseIdleSleep, Launch, ToggleFormat }

internal readonly record struct CommandId(CommandTarget Target, Guid Preset = default, string? Screen = null)
{
    internal string Label(UserSettings settings) => Target switch
    {
        CommandTarget.Displays => UiText.Get("DisplayHeading"),
        CommandTarget.Sleep => UiText.Get("PcSleep"),
        CommandTarget.Hdr => "HDR",
        CommandTarget.Gamepads => UiText.Get("GamepadDisconnect"),
        CommandTarget.BlackScreen => UiText.Get("BlackScreen"),
        CommandTarget.SingleOutput => settings.FindScreen(Screen)?.Name ?? UiText.Get("SingleOutput"),
        CommandTarget.CycleOutput => UiText.Get("CycleOutput"),
        CommandTarget.GamepadMouse => UiText.Get("GamepadMouse"),
        CommandTarget.CpuLimit => UiText.Get("CpuTitle"),
        CommandTarget.PauseIdleSleep => UiText.Get("IdlePause"),
        CommandTarget.KeyMap => settings.FindMap(Preset)?.Name ?? UiText.Get("MapHeading"),
        CommandTarget.Launch => settings.FindLaunch(Preset)?.Name ?? UiText.Get("TabLaunch"),
        CommandTarget.ToggleFormat => UiText.Get("FormatBinding", settings.FindToggle(Screen)?.Name),
        _ => settings.FindPreset(Preset)?.Name ?? UiText.Get("TabPresets")
    };
}

internal sealed record PresetStep(RestAction Action, string? Target = null, string? Arguments = null,
    uint Value = 0, bool MHz = false, HdrMode Hdr = HdrMode.Toggle, Guid Profile = default)
{
    internal bool Launch => Action is RestAction.Game or RestAction.Application;
    internal bool Valid => Action switch
    {
        RestAction.Application => IsExecutable(Target) && Arguments?.Contains('\0') != true,
        RestAction.Game => Profile != Guid.Empty,
        RestAction.Delay => Value > 0 && Value <= 86400000,
        RestAction.CpuOn => new CpuProfile(MHz, Value).Valid,
        RestAction.SingleOutput => !string.IsNullOrWhiteSpace(Target),
        RestAction.Hdr => Enum.IsDefined(Hdr),
        _ => Enum.IsDefined(Action) && Action != RestAction.None
    };
    internal static bool IsExecutable(string? path) => !string.IsNullOrWhiteSpace(path) &&
        Path.IsPathFullyQualified(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
}

internal sealed record RestPreset(Guid Id, string Name, string Description, RestAction Actions, HdrMode HdrMode, Shortcut? Shortcut,
    PresetStep[]? Steps = null)
{
    internal const int Limit = 10;
    internal const int MaxName = 48;
    internal const int MaxDescription = 240;
    private const RestAction All = RestAction.Displays | RestAction.Sleep | RestAction.Hdr | RestAction.Gamepads | RestAction.Lock | RestAction.BlackScreen;

    internal PresetStep[] Sequence => Steps ?? new RestRequest(Actions, HdrMode).Steps()
        .Select(action => new PresetStep(action, Hdr: action == RestAction.Hdr ? HdrMode : HdrMode.Toggle)).ToArray();
    internal string Arguments => LaunchProfile.CommandArguments(Name, "preset");

    internal bool IsValid() => Id != Guid.Empty && !string.IsNullOrWhiteSpace(Name) && Name.Length <= MaxName &&
        Description is { Length: <= MaxDescription } && (Steps == null ? Actions != RestAction.None && (Actions & ~All) == 0 :
            Steps.Length > 0 && Steps.All(step => step is { Valid: true })) &&
        Enum.IsDefined(HdrMode) && Shortcut is not { IsValid: false };
}

internal sealed record RestRequest(RestAction Actions, HdrMode HdrMode = HdrMode.Toggle, string? Screen = null)
{
    private static readonly RestAction[] Order = [RestAction.SingleOutput, RestAction.CycleOutput, RestAction.Gamepads, RestAction.Hdr, RestAction.BlackScreen, RestAction.Lock, RestAction.Displays, RestAction.Sleep];

    internal IEnumerable<RestAction> Steps()
    {
        foreach (var action in Order)
            if ((Actions & action) != 0)
                yield return action;
    }
}
