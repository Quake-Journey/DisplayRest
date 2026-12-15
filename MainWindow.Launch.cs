using System;
using System.IO;
using System.Linq;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class MainWindow
{
    private Guid _launchId;
    private string? _launchMonitor, _launchMonitorName;
    private int _launchGeneration;
    private Shortcut? _launchShortcut;
    private string? _launchSteamPath;
    private bool _launchSteamAvailable;
    private static readonly bool?[] ProfileHdrChoices = [null, false, true];
    private bool? _launchGameHdr, _launchHomeHdr;
    private readonly record struct LaunchModes(string? Monitor, DisplayFormat Home, DisplayFormat Game);
    private LaunchModes _loadedLaunchModes;
    private LaunchModes CurrentLaunchModes => new(_launchMonitor, _launchFormats.First, _launchFormats.Second);
    private bool LaunchEdited
    {
        get
        {
            var profile = _settings.FindLaunch(_launchId);
            return CurrentLaunchModes != _loadedLaunchModes || _launchShortcut != profile?.Shortcut ||
                _launchGameHdr != profile?.GameHdr || _launchHomeHdr != profile?.HomeHdr ||
                Read(Control.LaunchName) != (profile?.Name ?? "") || Read(Control.LaunchPath) != (profile?.Executable ?? "") ||
                Read(Control.LaunchGameArguments) != (profile?.GameArguments ?? "") ||
                (_launchSteamAvailable && IsChecked(Control.LaunchViaSteam) != (profile?.ViaSteam ?? true));
        }
    }
    private DualDisplay.Device[] _launchDevices = [];
    private readonly FormatChoices _launchFormats = new();
    private string? _launchError;
    private bool? _launchHdrSupported;

    private void CreateLaunchControls()
    {
        _buildingPage = Page.Launch;
        Label(Control.LaunchHeading, 22, 101, 398, 39, Ink, _heading);
        Button(Control.ToggleOpen, 424, 102, 206);
        CreateModeHeader(Control.LaunchMonitorLabel, Control.LaunchMonitor, Control.LaunchSourceLabel, Control.LaunchSource,
            Control.LaunchRefresh, Control.LaunchState);
        AddCombo(Control.LaunchPick, 40, 273, 335);
        Button(Control.LaunchNew, 386, 267, 105);
        Button(Control.LaunchDelete, 502, 267, 108);
        Label(Control.LaunchNameLabel, 40, 305, 176, 19, Ink, _normal, Panel);
        EditAt(Control.LaunchName, 40, 326, 176, 26, 90);
        Label(Control.LaunchPathLabel, 228, 305, 260, 19, Ink, _normal, Panel);
        EditAt(Control.LaunchPath, 228, 326, 260, 26, 32767);
        Button(Control.LaunchBrowse, 498, 322, 112);
        Label(Control.LaunchGameArgumentsLabel, 40, 356, 350, 20, Ink, _normal, Panel);
        CheckBox(Control.LaunchViaSteam, 407, 354, 203, Panel);
        EnableWindow(_controls[Control.LaunchViaSteam], false);
        EditAt(Control.LaunchGameArguments, 40, 378, 570, 26, 32766);
        Label(Control.LaunchGameLabel, 40, 412, 276, 20, Ink, _normal, Panel);
        Label(Control.LaunchHomeLabel, 332, 412, 278, 20, Ink, _normal, Panel);
        AddModePicker(LaunchGamePicker, 40, 434);
        AddModePicker(LaunchHomePicker, 332, 434);
        Label(Control.LaunchGameHdrLabel, 40, 470, 39, 20, Ink, _normal, Panel);
        AddCombo(Control.LaunchGameHdr, 82, 466, 236);
        Label(Control.LaunchHomeHdrLabel, 332, 470, 39, 20, Ink, _normal, Panel);
        AddCombo(Control.LaunchHomeHdr, 374, 466, 236);
        Label(Control.LaunchKeyLabel, 40, 497, 570, 22, Ink, _normal, Panel);
        AddShortcutRow(Control.LaunchKey, Control.LaunchCapture, Control.LaunchClear, 524);
        Label(Control.LaunchArgsLabel, 40, 570, 92, 22, Ink, _normal, Panel);
        EditAt(Control.LaunchArgs, 134, 566, 363, 27, 32767);
        SendMessage(_controls[Control.LaunchArgs], 0x00CF, 1); // EM_SETREADONLY
        Button(Control.LaunchCopy, 505, 562, 105);
        Button(Control.LaunchSave, 40, 602, 165);
        Button(Control.LaunchRun, 216, 602, 165);
        Button(Control.LaunchLink, 392, 602, 218);
    }

    private void RenderLaunchLanguage()
    {
        SetLabels((Control.LaunchHeading, "LaunchHeading"), (Control.LaunchMonitorLabel, "LaunchMonitor"), (Control.LaunchRefresh, "Refresh"),
            (Control.LaunchNew, "PresetNew"), (Control.LaunchDelete, "PresetDelete"), (Control.LaunchNameLabel, "PresetName"),
            (Control.LaunchPathLabel, "LaunchPath"), (Control.LaunchBrowse, "LaunchBrowse"), (Control.LaunchGameLabel, "LaunchGameMode"),
            (Control.LaunchHomeLabel, "LaunchHomeMode"), (Control.LaunchKeyLabel, "IdleKeyLabel"),
            (Control.LaunchSave, "LaunchSave"), (Control.LaunchRun, "PresetRun"), (Control.LaunchLink, "LaunchLink"),
            (Control.LaunchArgsLabel, "LaunchArgs"), (Control.LaunchCopy, "LaunchCopy"), (Control.LaunchSourceLabel, "ModeSource"));
        SetTips((Control.TabLaunch, "LaunchTip"), (Control.LaunchMonitor, "LaunchMonitorTip"), (Control.LaunchRefresh, "ModeRefreshTip"),
            (Control.LaunchPick, "LaunchPickTip"), (Control.LaunchNew, "LaunchNewTip"), (Control.LaunchDelete, "LaunchDeleteTip"),
            (Control.LaunchName, "LaunchNameTip"), (Control.LaunchPath, "LaunchPathTip"), (Control.LaunchBrowse, "LaunchPathTip"),
            (Control.LaunchGame, "LaunchGameTip"), (Control.LaunchHome, "LaunchHomeTip"), (Control.LaunchSave, "LaunchSaveTip"),
            (Control.LaunchRun, "LaunchTip"), (Control.LaunchArgs, "LaunchArgsTip"), (Control.LaunchCopy, "LaunchCopyTip"),
            (Control.LaunchSource, "ModeSourceTip"));
        SetModePickerTips(LaunchGamePicker, LaunchHomePicker);
        SetLabels((Control.LaunchGameArgumentsLabel, "GameArguments"), (Control.LaunchViaSteam, "ViaSteam"));
        SetTips((Control.LaunchGameArguments, "GameArgumentsTip"), (Control.LaunchViaSteam, "ViaSteamTip"));
        Text(Control.LaunchGameHdrLabel, "HDR");
        Text(Control.LaunchHomeHdrLabel, "HDR");
        SetTips((Control.LaunchGameHdr, "LaunchGameHdrTip"), (Control.LaunchHomeHdr, "LaunchHomeHdrTip"));
        string[] hdrOptions = [UiText.Get("LaunchHdrKeep"), UiText.Get("LaunchHdrOff"), UiText.Get("LaunchHdrOn")];
        FillCombo(Control.LaunchGameHdr, hdrOptions, Array.IndexOf(ProfileHdrChoices, _launchGameHdr));
        FillCombo(Control.LaunchHomeHdr, hdrOptions, Array.IndexOf(ProfileHdrChoices, _launchHomeHdr));
        RenderLaunchList();
        RenderLaunchDevices();
    }

    private void RenderLaunchList()
    {
        FillCombo(Control.LaunchPick, _settings.Launches.Select(p => p.Name).Prepend(UiText.Get("LaunchNewEntry")),
            Array.FindIndex(_settings.Launches, p => p.Id == _launchId) + 1);
        EnableWindow(_controls[Control.LaunchDelete], _launchId != Guid.Empty);
        RenderLaunchCommand();
    }

    private string LaunchName()
    {
        string name = Read(Control.LaunchName).Trim();
        return name.Length > 0 ? name : Path.GetFileNameWithoutExtension(LaunchFile());
    }

    private string LaunchFile() => Environment.ExpandEnvironmentVariables(Read(Control.LaunchPath).Trim().Trim('"'));

    private void UpdateLaunchSteam(LaunchProfile? saved)
    {
        string file = LaunchFile();
        if (string.Equals(file, _launchSteamPath, StringComparison.OrdinalIgnoreCase)) return;
        _launchSteamPath = file;
        _launchSteamAvailable = SteamGame.Locate(file) != null;
        bool sameGame = string.Equals(file, saved?.Executable, StringComparison.OrdinalIgnoreCase);
        Check(Control.LaunchViaSteam, _launchSteamAvailable && (!sameGame || saved?.ViaSteam != false));
        EnableWindow(_controls[Control.LaunchViaSteam], _launchSteamAvailable);
    }

    private void RenderLaunchCommand()
    {
        string name = LaunchName();
        string arguments = LaunchProfile.CommandArguments(name.Length == 0 ? UiText.Get("LaunchNamePlaceholder") : name);
        if (Read(Control.LaunchArgs) != arguments) Text(Control.LaunchArgs, arguments);
        SetTip(Control.LaunchLink, UiText.Get("LaunchLinkTip", "PCRest.exe " + arguments));
    }

    private DualDisplay.Device? LaunchDevice => Array.Find(_launchDevices, d => DisplayOutput.Keys.Equals(d.Key, _launchMonitor));

    private void RenderLaunchDevices()
    {
        FillMonitorChoices(Control.LaunchMonitor, _launchDevices, _launchMonitor, _launchMonitorName);
        RenderModeChoices(_launchFormats, LaunchDevice, Control.LaunchSource, LaunchHomePicker, LaunchGamePicker,
            Control.LaunchState, _launchError, UiText.Get(_launchHdrSupported switch
            {
                true => "LaunchHdrAvailable", false => "LaunchHdrUnavailableHere", null => "LaunchHdrUnknown"
            }));
        foreach (var id in new[] { Control.LaunchHome, Control.LaunchGame, Control.LaunchSave, Control.LaunchRun })
            EnableWindow(_controls[id], _launchFormats.Selected != null);
        EnableLaunchLink();
    }

    private void ReadLaunchDevices(bool refresh = false)
    {
        int generation = ++_launchGeneration;
        ReadMonitorFormats(_launchMonitor, refresh, () =>
        {
            _launchFormats.Update([]);
            _launchError = UiText.Get("LaunchReading");
            RenderLaunchDevices();
        }, (devices, device, catalogs, error) =>
        {
            if (generation != _launchGeneration) return;
            bool modesUnedited = CurrentLaunchModes == _loadedLaunchModes;
            _launchDevices = devices;
            if (device != null) { _launchMonitor = device.Key; _launchMonitorName = device.Name; }
            _launchHdrSupported = device?.Active == true ? HdrDisplays.ProfileSupport(device) : null;
            _launchFormats.Update(catalogs);
            // The initially selected display and its default modes can arrive after the draft opens.
            if (modesUnedited) _loadedLaunchModes = CurrentLaunchModes;
            _launchError = error;
            RenderLaunchDevices();
        });
    }

    private void LoadLaunch(LaunchProfile? profile)
    {
        StopCapture();
        bool updating = _updating;
        _updating = true;
        _launchId = profile?.Id ?? Guid.Empty;
        _launchMonitor = profile?.Monitor;
        _launchMonitorName = profile?.MonitorName;
        _launchFormats.Load(profile?.Home ?? default, profile?.Game ?? default);
        _launchShortcut = profile?.Shortcut;
        _launchGameHdr = profile?.GameHdr;
        _launchHomeHdr = profile?.HomeHdr;
        SendMessage(_controls[Control.LaunchGameHdr], ComboSelect, Array.IndexOf(ProfileHdrChoices, _launchGameHdr));
        SendMessage(_controls[Control.LaunchHomeHdr], ComboSelect, Array.IndexOf(ProfileHdrChoices, _launchHomeHdr));
        Text(Control.LaunchName, profile?.Name ?? "");
        Text(Control.LaunchPath, profile?.Executable ?? "");
        Text(Control.LaunchGameArguments, profile?.GameArguments ?? "");
        _launchSteamPath = null;
        UpdateLaunchSteam(profile);
        _loadedLaunchModes = CurrentLaunchModes;
        _updating = updating;
        RenderLaunchList();
        RenderActionShortcuts();
        ReadLaunchDevices();
    }

    private bool ConfirmLaunchDiscard() => !LaunchEdited || MessageBox(Handle, UiText.Get("LaunchDiscard"), App.Name, 0x124) == 6;

    private bool LaunchKeyAvailable(Shortcut key) => FormatKeyAvailable(key, new(CommandTarget.Launch, _launchId));

    private bool FormatKeyAvailable(Shortcut key, CommandId owner)
    {
        if (ReportConflict(key, owner, false)) return false;
        if (HotkeyRegistration.Check(Handle, key) != HotkeyCheck.InUse) return true;
        ReportAction(UiText.Get("HotkeyBusy", key), true);
        return false;
    }

    private LaunchProfile? SaveLaunch()
    {
        if (_launchFormats.Selected is not { } catalog || LaunchDevice is not { } device ||
            !catalog.Modes.Contains(_launchFormats.First) || !catalog.Modes.Contains(_launchFormats.Second))
        { SetStatus("LaunchUnavailable", true); return null; }
        string file = LaunchFile();
        if (!Path.IsPathFullyQualified(file) || !string.Equals(Path.GetExtension(file), ".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
        { ReportAction(UiText.Get("LaunchFileMissing", file), true); return null; }
        string name = LaunchName();
        if (!UniqueLaunchName(name)) return null;
        if (_launchShortcut != null && !LaunchKeyAvailable(_launchShortcut)) return null;
        string arguments = Read(Control.LaunchGameArguments);
        bool? viaSteam = _launchSteamAvailable ? IsChecked(Control.LaunchViaSteam) : null;
        var profile = new LaunchProfile(_launchId == Guid.Empty ? Guid.NewGuid() : _launchId, name, device.Key,
            device.Name, _launchFormats.First, _launchFormats.Second, file, _launchShortcut, _launchGameHdr, _launchHomeHdr,
            arguments.Length == 0 ? null : arguments, viaSteam);
        if (_settings.FindLaunch(profile.Id) != profile)
        {
            var all = _settings.Launches;
            if (!Save(_settings with { LaunchProfiles = _launchId == Guid.Empty ? [.. all, profile] : all.Select(p => p.Id == _launchId ? profile : p).ToArray() }))
                return null;
        }
        _launchId = profile.Id;
        Text(Control.LaunchName, name);
        Text(Control.LaunchPath, file);
        _loadedLaunchModes = CurrentLaunchModes;
        RenderLaunchList();
        return profile;
    }

    private bool UniqueLaunchName(string name)
    {
        if (!_settings.Launches.Any(p => p.Id != _launchId && p.MatchesName(name))) return true;
        ReportAction(UiText.Get("LaunchNameAmbiguous", name), true);
        return false;
    }

    private void EnableLaunchLink() => EnableWindow(_controls[Control.LaunchLink],
        _launchFormats.Selected != null || (!LaunchEdited && _launchId != Guid.Empty));

    private void CreateLaunchLink()
    {
        var profile = _settings.FindLaunch(_launchId);
        if (LaunchEdited || profile == null) profile = SaveLaunch();
        else if (!UniqueLaunchName(profile.Name)) return;
        if (profile == null) return;
        string path = TaskbarMenu.CreateProfileShortcut(profile, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        ReportAction(UiText.Get("LaunchLinkCreated", path), false);
    }

    private bool LaunchCommand(Control id, uint notification)
    {
        if (id == Control.LaunchGameArguments && notification == 0x300 || id == Control.LaunchViaSteam && notification == 0)
        {
            EnableLaunchLink();
            return true;
        }
        if (notification == 0x300 && id is Control.LaunchName or Control.LaunchPath)
        {
            if (id == Control.LaunchPath) UpdateLaunchSteam(_settings.FindLaunch(_launchId));
            RenderLaunchCommand();
            EnableLaunchLink();
            return true;
        }
        if (notification == 1)
        {
            int index = ComboIndex(id);
            if (id is Control.LaunchGameHdr or Control.LaunchHomeHdr)
            {
                if ((uint)index >= ProfileHdrChoices.Length) return true;
                if (id == Control.LaunchGameHdr) _launchGameHdr = ProfileHdrChoices[index];
                else _launchHomeHdr = ProfileHdrChoices[index];
                EnableLaunchLink();
            }
            else if (id == Control.LaunchPick)
            {
                var next = _settings.Launches.ElementAtOrDefault(index - 1);
                if (index < 0 || (next?.Id ?? Guid.Empty) == _launchId) return true;
                if (ConfirmLaunchDiscard()) LoadLaunch(next);
                else RenderLaunchList();
            }
            else if (id == Control.LaunchMonitor && _launchDevices.ElementAtOrDefault(index) is { } device && !DisplayOutput.Keys.Equals(_launchMonitor, device.Key))
            {
                _launchMonitor = device.Key; _launchMonitorName = device.Name;
                _launchFormats.Load();
                ReadLaunchDevices();
            }
            else if ((id == Control.LaunchSource && _launchFormats.SelectSource(index)) ||
                ChooseFormat(id, index, LaunchHomePicker, _launchFormats, true) ||
                ChooseFormat(id, index, LaunchGamePicker, _launchFormats, false))
            {
                RenderLaunchDevices();
            }
            return true;
        }
        if (notification != 0) return false;
        try
        {
            switch (id)
            {
                case Control.LaunchRefresh: ReadLaunchDevices(refresh: true); break;
                case Control.LaunchNew: if (ConfirmLaunchDiscard()) LoadLaunch(null); break;
                case Control.LaunchDelete:
                    if (_settings.PresetList.FirstOrDefault(p => p.Sequence.Any(s => s.Action == RestAction.Game && s.Profile == _launchId)) is { } owner)
                    {
                        ReportAction(UiText.Get("GameStepInUse", owner.Name), true);
                        break;
                    }
                    if (_settings.FindLaunch(_launchId) is { } saved && MessageBox(Handle, UiText.Get("LaunchDeleteConfirm", saved.Name), App.Name, 0x124) == 6 &&
                        Save(_settings with { LaunchProfiles = _settings.Launches.Where(p => p.Id != _launchId).ToArray() })) LoadLaunch(null);
                    break;
                case Control.LaunchBrowse:
                    if (PickFile() is { } path) Text(Control.LaunchPath, path);
                    break;
                case Control.LaunchCapture: BeginCapture(CommandTarget.Launch); break;
                case Control.LaunchClear: StopCapture(); _launchShortcut = null; RenderActionShortcuts(); EnableLaunchLink(); break;
                case Control.LaunchSave: if (SaveLaunch() != null) SetStatus("SettingsSaved"); break;
                case Control.LaunchRun: if (SaveLaunch() is { } p) _execute(new(CommandTarget.Launch, p.Id), true); break;
                case Control.LaunchLink: CreateLaunchLink(); break;
                case Control.LaunchCopy:
                    nint edit = _controls[Control.LaunchArgs];
                    SendMessage(edit, 0x00B1, 0, -1); // EM_SETSEL
                    SendMessage(edit, 0x0301); // WM_COPY
                    break;
                default: return false;
            }
        }
        catch (Exception e) { ReportAction(LaunchProfile.Error(e), true); }
        return true;
    }
}
