using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class MainWindow
{
    private sealed record Choice(string Token, string Label, string Hint);
    private readonly List<Choice> _commandSteps = new();
    private Choice[] _commandChoices = [];
    private Page _commandBack;
    private int CommandKind => Math.Max(0, ComboIndex(Control.CmdKind));
    private int CommandIndex => (int)SendMessage(_controls[Control.CmdList], 0x0188);
    private Choice? SelectedCommand => _commandChoices.ElementAtOrDefault(ComboIndex(Control.CmdChoice));
    private string? _generatedArgs;

    private void CreateCommandControls()
    {
        _buildingPage = Page.Commands;
        Label(Control.CmdHeading, 22, 101, 447, 39, Ink, _heading);
        Button(Control.CmdBack, 490, 102, 140);
        AddCombo(Control.CmdKind, 40, 162, 570);
        AddCombo(Control.CmdChoice, 40, 203, 350);
        EditAt(Control.CmdDelay, 399, 201, 88, 30, 8);
        Text(Control.CmdDelay, "2000");
        Button(Control.CmdAdd, 494, 198, 116);
        Label(Control.CmdHint, 40, 240, 570, 46, Muted, _small, Panel, wrap: true);
        Add(Control.CmdList, "LISTBOX", 40, 290, 375, 118, TabStop | 0x00A00101, Ink, Field);
        SetWindowTheme(_controls[Control.CmdList], "DarkMode_Explorer", null);
        Button(Control.CmdUp, 425, 290, 89);
        Button(Control.CmdDown, 521, 290, 89);
        Button(Control.CmdRemove, 425, 332, 185);
        Button(Control.CmdClear, 425, 374, 185);
        Label(Control.CmdExplain, 40, 301, 570, 108, Ink, _normal, Panel, wrap: true);
        Label(Control.CmdFullTitle, 40, 444, 570, 24, Ink, _medium, Panel);
        EditAt(Control.CmdFull, 40, 471, 396, 65, 32767, multiline: true);
        Button(Control.CmdCopy, 446, 486, 164);
        EditAt(Control.CmdArgs, 40, 542, 396, 29, 32767);
        Button(Control.CmdArgsCopy, 446, 539, 164);
        foreach (var id in new[] { Control.CmdFull, Control.CmdArgs }) SendMessage(_controls[id], 0x00CF, 1);
        Label(Control.CmdTitle, 40, 575, 350, 20, Muted, _small, Panel);
        EditAt(Control.CmdName, 40, 598, 339, 30, 70);
        Button(Control.CmdLink, 389, 595, 221);
    }

    private void RenderCommandLanguage()
    {
        SetLabels((Control.CommandsOpen, "Commands"), (Control.HelpOpen, "Help"));
        SetTips((Control.CommandsOpen, "CommandsTip"), (Control.HelpOpen, "HelpTip"));
        if (!_controls.ContainsKey(Control.CmdKind)) return;
        SetLabels((Control.CmdHeading, "CommandTitle"), (Control.CmdBack, "CmdBack"),
            (Control.CmdAdd, "CmdAdd"), (Control.CmdUp, "StepUp"), (Control.CmdDown, "StepDown"),
            (Control.CmdRemove, "CoreRemove"), (Control.CmdClear, "CmdClear"),
            (Control.CmdFullTitle, "CmdResult"), (Control.CmdTitle, "CmdName"),
            (Control.CmdLink, "LaunchLink"), (Control.CmdCopy, "CmdCopy"), (Control.CmdArgsCopy, "CmdArgsCopy"));
        SetTips((Control.CmdKind, "CommandsTip"), (Control.CmdFull, "CmdFullTip"), (Control.CmdCopy, "CmdFullTip"),
            (Control.CmdArgs, "LaunchArgsTip"), (Control.CmdArgsCopy, "LaunchArgsTip"),
            (Control.CmdDelay, "DelayTip"), (Control.CmdAdd, "StepAddTip"), (Control.CmdUp, "StepUp"),
            (Control.CmdDown, "StepDown"), (Control.CmdRemove, "CmdRemoveTip"), (Control.CmdList, "CmdListTip"),
            (Control.CmdClear, "CmdClearTip"), (Control.CmdName, "CmdNameTip"), (Control.CmdLink, "CmdLinkTip"),
            (Control.CmdBack, "CmdBack"));
        FillCombo(Control.CmdKind, [UiText.Get("CmdActions"), UiText.Get("CmdPreset"), UiText.Get("CmdGame")], CommandKind);
        if (_page == Page.Commands) LoadCommandChoices();
    }

    private void LoadCommandChoices()
    {
        string? selected = SelectedCommand?.Token;
        if (CommandKind == 0)
        {
            var choices = new List<Choice>();
            void AddVerb(string verb, string label, string tip) => choices.Add(new(verb, UiText.Get(label), UiText.Get(tip)));
            AddVerb("next-display", "CycleOutput", "CycleOutputTip");
            AddVerb("mouse-on", "MouseOnStep", "MouseModeHint");
            AddVerb("mouse-off", "MouseOffStep", "MouseStepTip");
            AddVerb("delay", "DelayStep", "DelayTip");
            try
            {
                foreach (var m in DisplayOutput.Read())
                    choices.Add(new(m.Selector, UiText.Get("CmdOnly", m.Name), UiText.Get("SingleOutputTip")));
            }
            catch (Exception e) { ReportAction(LaunchProfile.Error(e), true); }
            AddVerb("cpu-on", "CpuStep", "CmdCpuTip");
            AddVerb("cpu-off", "CpuStopStep", "CpuStopTip");
            AddVerb("hdr-toggle", "PresetHdrToggle", "HdrPickTip");
            AddVerb("hdr-on", "PresetHdrOn", "HdrPickTip");
            AddVerb("hdr-off", "PresetHdrOff", "HdrPickTip");
            AddVerb("black-screen", "BlackScreen", "PresetBlackTip");
            AddVerb("displays-off", "PresetDisplays", "PresetDisplaysTip");
            AddVerb("disconnect-gamepads", "GamepadDisconnect", "GamepadPickTip");
            AddVerb("lock", "PresetLock", "PresetLockTip");
            AddVerb("sleep", "PcSleep", "CmdSleepTip");
            _commandChoices = choices.ToArray();
            for (int i = 0; i < _commandSteps.Count; i++)
            {
                var old = _commandSteps[i];
                _commandSteps[i] = choices.Find(c => c.Token == old.Token) ??
                    (old.Token.StartsWith("delay=", StringComparison.Ordinal) ? DelayChoice(old.Token[6..]) : old);
            }
        }
        else
            _commandChoices = CommandKind == 1
                ? _settings.PresetList.Select(p => new Choice(p.Arguments, p.Name, UiText.Get("CmdPresetTip"))).ToArray()
                : _settings.Launches.Select(p => new Choice(LaunchProfile.CommandArguments(p.Name), p.Name, UiText.Get("CmdGameTip"))).ToArray();

        FillCombo(Control.CmdChoice, _commandChoices.Select(c => c.Label),
            Math.Max(0, Array.FindIndex(_commandChoices, c => c.Token == selected)));
        foreach (var id in new[] { Control.CmdList, Control.CmdAdd, Control.CmdUp, Control.CmdDown, Control.CmdClear, Control.CmdRemove })
            ShowWindow(_controls[id], CommandKind == 0 ? 4 : 0);
        ShowWindow(_controls[Control.CmdExplain], CommandKind != 0 ? 4 : 0);
        EnableWindow(_controls[Control.CmdChoice], _commandChoices.Length != 0);
        RenderCommandChoice();
        RefreshCommandList(CommandIndex);
    }

    private static Choice DelayChoice(string ms) =>
        new("delay=" + ms, UiText.Get("DelayStep") + " · " + ms, UiText.Get("DelayTip"));

    private void RenderCommandChoice()
    {
        var item = SelectedCommand;
        ShowWindow(_controls[Control.CmdDelay], item?.Token == "delay" ? 4 : 0);
        string hint = item?.Hint ?? UiText.Get(CommandKind == 1 ? "CmdNoPresets" : "NeedGameStep");
        Text(Control.CmdHint, hint);
        SetTip(Control.CmdChoice, hint);
        Text(Control.CmdExplain, UiText.Get("CmdExplain"));
        RenderCommandLine();
    }

    private void RefreshCommandList(int index)
    {
        nint list = _controls[Control.CmdList];
        SendMessage(list, 0x0184);
        for (int i = 0; i < _commandSteps.Count; i++) SendText(list, 0x0180, 0, $"{i + 1}.  {_commandSteps[i].Label}");
        SendMessage(list, 0x0186, Math.Min(Math.Max(0, index), _commandSteps.Count - 1));
        RenderCommandLine();
    }

    private void RenderCommandLine()
    {
        int i = CommandIndex;
        EnableWindow(_controls[Control.CmdUp], i > 0);
        EnableWindow(_controls[Control.CmdDown], i >= 0 && i < _commandSteps.Count - 1);
        EnableWindow(_controls[Control.CmdRemove], i >= 0);
        EnableWindow(_controls[Control.CmdClear], _commandSteps.Count > 0);
        _generatedArgs = CommandKind != 0 ? SelectedCommand?.Token : _commandSteps.Count == 0 ? null :
            "-execute action " + string.Join(' ', _commandSteps.Select(s => s.Token));
        string full = _generatedArgs == null ? "" : $"\"{Environment.ProcessPath}\" {_generatedArgs}";
        Text(Control.CmdFull, full);
        Text(Control.CmdArgs, _generatedArgs ?? "");
        bool valid = full.Length is > 0 and < 32767 && _generatedArgs!.Length <= 16384;
        foreach (var id in new[] { Control.CmdCopy, Control.CmdArgsCopy, Control.CmdLink }) EnableWindow(_controls[id], valid);
        Text(Control.Status, UiText.Get(valid ? "CmdReady" : full.Length > 0 ? "GameArgumentsInvalid" : "CmdStart"));
    }

    private void CopyField(Control id)
    {
        SendMessage(_controls[id], 0x00B1, 0, -1);
        SendMessage(_controls[id], 0x0301);
        SetStatus("CmdCopied");
    }

    private bool CommandBuilder(Control id, uint notification)
    {
        if (notification == 1)
        {
            if (id == Control.CmdKind) LoadCommandChoices();
            else if (id == Control.CmdChoice) RenderCommandChoice();
            else if (id == Control.CmdList) RenderCommandLine();
            return true;
        }
        if (notification != 0) return false;
        int i = _controls.ContainsKey(Control.CmdList) ? CommandIndex : -1;
        switch (id)
        {
            case Control.HelpOpen: OpenGuide(); return true;
            case Control.CommandsOpen:
                if (_page != Page.Commands) { _commandBack = _page; ShowPage(Page.Commands); }
                return true;
            case Control.CmdBack: ShowPage(_commandBack); return true;
            case Control.CmdAdd when SelectedCommand is { } choice:
                if (choice.Token == "delay")
                {
                    if (!uint.TryParse(Read(Control.CmdDelay), out uint ms) || ms is 0 or > 86400000)
                    { SetStatus("DelayTip", true); return true; }
                    choice = DelayChoice(ms.ToString());
                }
                _commandSteps.Add(choice); i = _commandSteps.Count - 1; break;
            case Control.CmdUp when i > 0:
                (_commandSteps[i], _commandSteps[i - 1]) = (_commandSteps[i - 1], _commandSteps[i]); i--; break;
            case Control.CmdDown when i >= 0 && i + 1 < _commandSteps.Count:
                (_commandSteps[i], _commandSteps[i + 1]) = (_commandSteps[i + 1], _commandSteps[i]); i++; break;
            case Control.CmdClear: _commandSteps.Clear(); break;
            case Control.CmdRemove when i >= 0: _commandSteps.RemoveAt(i); break;
            case Control.CmdCopy: CopyField(Control.CmdFull); return true;
            case Control.CmdArgsCopy: CopyField(Control.CmdArgs); return true;
            case Control.CmdLink when _generatedArgs != null:
                try
                {
                    string title = Read(Control.CmdName).Trim();
                    if (title.Length == 0) title = CommandKind == 0 ? _commandSteps[0].Label : SelectedCommand!.Label;
                    string path = TaskbarMenu.CreateShortcut(title, _generatedArgs, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
                    ReportAction(UiText.Get("LaunchLinkCreated", path), false);
                }
                catch (Exception e) { ReportAction(LaunchProfile.Error(e), true); }
                return true;
            default: return false;
        }
        RefreshCommandList(i);
        return true;
    }

    private async void OpenGuide()
    {
        string locale = UiText.Locale;
        var format = UserGuide.Format;
        try
        {
            if (UserGuide.Find(locale, format) == null)
            {
                SetStatus("HelpLoading");
                EnableWindow(_controls[Control.HelpOpen], false);
                using var process = UserGuide.Fetch(locale);
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            string? path = UserGuide.Find(locale, format);
            if (path == null) throw new FileNotFoundException();
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            _post(() => { if (_initialized) Text(Control.Status, ""); });
        }
        catch (Exception)
        {
            _post(() =>
            {
                if (_initialized) ReportAction(UiText.Get("HelpFailed", UserGuide.Find(locale, format) ?? UserGuide.Name(locale, format)), true);
            });
        }
        finally { _post(() => { if (_initialized) EnableWindow(_controls[Control.HelpOpen], true); }); }
    }
}
