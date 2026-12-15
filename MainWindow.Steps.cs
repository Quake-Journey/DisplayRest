using System;
using System.IO;
using System.Linq;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class MainWindow
{
    private static readonly (RestAction Action, string Key)[] StepTypes =
    [
        (RestAction.SingleOutput, "SingleOutput"), (RestAction.CycleOutput, "CycleOutput"),
        (RestAction.Delay, "DelayStep"), (RestAction.Game, "GameStep"), (RestAction.Application, "AppStep"),
        (RestAction.CpuOn, "CpuStep"), (RestAction.CpuOff, "CpuStopStep"),
        (RestAction.MouseOn, "MouseOnStep"), (RestAction.MouseOff, "MouseOffStep"),
        (RestAction.Hdr, "PresetHdr"), (RestAction.BlackScreen, "BlackScreen"),
        (RestAction.Displays, "PresetDisplays"), (RestAction.Gamepads, "GamepadDisconnect"),
        (RestAction.Lock, "PresetLock"), (RestAction.Sleep, "PcSleep")
    ];
    private DisplayOutput.Monitor[] _stepOutputs = [];
    private LaunchProfile[] _stepGames = [];
    private int SelectedStep => (int)SendMessage(_controls[Control.StepList], 0x0188);
    private RestAction StepType => StepTypes[Math.Max(0, ComboIndex(Control.StepType))].Action;

    private void CreateStepControls()
    {
        _buildingPage = Page.Steps;
        Label(Control.StepHeading, 22, 101, 390, 39, Ink, _heading);
        Button(Control.StepBack, 429, 102, 201);
        Add(Control.StepList, "LISTBOX", 40, 162, 429, 137, TabStop | 0x00A00101, Ink, Field);
        SetWindowTheme(_controls[Control.StepList], "DarkMode_Explorer", null);
        Button(Control.StepUp, 480, 162, 130);
        Button(Control.StepDown, 480, 206, 130);
        Button(Control.StepRemove, 480, 262, 130);
        Label(Control.StepHint, 40, 307, 570, 43, Muted, _small, Panel, wrap: true);
        AddCombo(Control.StepType, 40, 379, 570);
        AddCombo(Control.StepOptions, 40, 426, 570);
        EditAt(Control.StepPath, 40, 422, 450, 29, 32766);
        Button(Control.StepBrowse, 500, 419, 110);
        Label(Control.StepArgLabel, 40, 457, 570, 21, Ink, _normal, Panel);
        EditAt(Control.StepArguments, 40, 481, 570, 30, 32766);
        EditAt(Control.StepValue, 40, 424, 150, 30, 8);
        AddCombo(Control.StepUnits, 204, 425, 406);
        Label(Control.StepInfo, 40, 522, 570, 54, Muted, _normal, Panel, wrap: true);
        Button(Control.StepAdd, 40, 590, 274);
        Button(Control.StepReplace, 325, 590, 285);
    }

    private void RenderStepLanguage()
    {
        SetLabels((Control.StepHeading, "StepsTitle"), (Control.StepBack, "StepsBack"), (Control.StepUp, "StepUp"),
            (Control.StepDown, "StepDown"), (Control.StepRemove, "CoreRemove"), (Control.StepBrowse, "LaunchBrowse"),
            (Control.StepArgLabel, "StepArguments"), (Control.StepHint, "StepsHint"), (Control.StepAdd, "StepAdd"),
            (Control.StepReplace, "StepReplace"));
        SetTips((Control.StepList, "StepSelectTip"), (Control.StepUp, "StepUp"), (Control.StepDown, "StepDown"),
            (Control.StepRemove, "StepRemoveTip"), (Control.StepBack, "StepBackTip"), (Control.StepAdd, "StepAddTip"),
            (Control.StepReplace, "StepReplaceTip"), (Control.StepPath, "LaunchPathTip"), (Control.StepBrowse, "LaunchPathTip"),
            (Control.StepArguments, "StepArgumentsTip"), (Control.StepType, "StepsHint"), (Control.StepUnits, "CpuValueTip"));
        int choice = ComboIndex(Control.StepType);
        FillCombo(Control.StepType, StepTypes.Select(t => UiText.Get(t.Key)), Math.Max(0, choice));
        if (choice < 0 || !(_page == Page.Steps || (_page == Page.Commands && _commandBack == Page.Steps))) return;

        // Only translate labels. Re-selecting a saved step here would discard the editor draft.
        FillStepList(SelectedStep);
        if (StepType == RestAction.Hdr)
            FillCombo(Control.StepOptions, Enum.GetValues<HdrMode>().Select(HdrChoice), ComboIndex(Control.StepOptions));
        if (StepType == RestAction.CpuOn)
            FillCombo(Control.StepUnits, [UiText.Get("CpuPercent"), UiText.Get("CpuMHz")], ComboIndex(Control.StepUnits));
        RenderStepInfo(StepType);
    }

    private static string HdrChoice(HdrMode mode) => UiText.Get(mode switch
    {
        HdrMode.On => "PresetHdrOn", HdrMode.Off => "PresetHdrOff", _ => "PresetHdrToggle"
    });

    private string DescribeStep(PresetStep step)
    {
        string title = UiText.Get(StepTypes.First(t => t.Action == step.Action).Key);
        return step.Action switch
        {
            RestAction.SingleOutput => $"{title} · {step.Arguments ?? step.Target}",
            RestAction.Game => $"{title} · {_settings.FindLaunch(step.Profile)?.Name ?? UiText.Get("NoGameStep")}",
            RestAction.Application => $"{title} · {Path.GetFileName(step.Target)} {step.Arguments}",
            RestAction.Hdr => HdrChoice(step.Hdr),
            RestAction.CpuOn => $"{title} · {step.Value}{(step.MHz ? " " + UiText.Get("CpuMHz") : "%")}",
            RestAction.Delay => $"{title} · {step.Value} {UiText.Get("Milliseconds")}",
            _ => title
        };
    }

    private void FillSteps(nint list)
    {
        for (int i = 0; i < _steps.Count; i++)
            SendText(list, 0x0180, 0, $"{i + 1}.  {DescribeStep(_steps[i])}");
    }

    private void RefreshSteps(int index)
    {
        FillStepList(index);
        SelectStep();
    }

    private void FillStepList(int index)
    {
        nint list = _controls[Control.StepList];
        SendMessage(list, 0x0184);
        FillSteps(list);
        SendMessage(list, 0x0186, Math.Clamp(index, 0, Math.Max(0, _steps.Count - 1)));
    }

    private void SelectStep()
    {
        int i = SelectedStep;
        EnableWindow(_controls[Control.StepUp], i > 0);
        EnableWindow(_controls[Control.StepDown], i >= 0 && i < _steps.Count - 1);
        EnableWindow(_controls[Control.StepRemove], i >= 0);
        EnableWindow(_controls[Control.StepReplace], i >= 0);
        PresetStep? step = i < 0 ? null : _steps[i];
        SendMessage(_controls[Control.StepType], ComboSelect, step == null ? 0 : Array.FindIndex(StepTypes, t => t.Action == step.Action));
        ShowStepFields(step);
    }

    private void ShowStepInputs(RestAction type)
    {
        void Show(Control id, bool visible) => ShowWindow(_controls[id], visible && _page == Page.Steps ? 4 : 0);
        Show(Control.StepOptions, type is RestAction.Hdr or RestAction.SingleOutput or RestAction.Game);
        Show(Control.StepValue, type is RestAction.CpuOn or RestAction.Delay);
        Show(Control.StepUnits, type == RestAction.CpuOn);
        foreach (var id in new[] { Control.StepPath, Control.StepBrowse, Control.StepArgLabel, Control.StepArguments })
            Show(id, type == RestAction.Application);
    }

    private void ShowStepFields(PresetStep? step)
    {
        var type = StepType;
        ShowStepInputs(type);
        switch (type)
        {
            case RestAction.SingleOutput:
                _stepOutputs = [];
                try { _stepOutputs = DisplayOutput.Read(); }
                catch (Exception e) { ReportAction(LaunchProfile.Error(e), true); }
                int monitor = step == null ? 0 : Array.FindIndex(_stepOutputs, m => DisplayOutput.Keys.Equals(m.Key, step.Target));
                FillCombo(Control.StepOptions, _stepOutputs.Select(m => m.Name), monitor);
                break;
            case RestAction.Game:
                _stepGames = _settings.Launches;
                int profile = step == null ? 0 : Array.FindIndex(_stepGames, p => p.Id == step.Profile);
                FillCombo(Control.StepOptions, _stepGames.Select(p => p.Name), profile);
                break;
            case RestAction.Hdr:
                FillCombo(Control.StepOptions, Enum.GetValues<HdrMode>().Select(HdrChoice), (int)(step?.Hdr ?? HdrMode.Toggle));
                break;
            case RestAction.CpuOn:
                var limit = _settings.Cpu ?? new CpuProfile();
                Text(Control.StepValue, (step?.Value ?? limit.Value).ToString());
                FillCombo(Control.StepUnits, [UiText.Get("CpuPercent"), UiText.Get("CpuMHz")], (step?.MHz ?? limit.MHz) ? 1 : 0);
                break;
            case RestAction.Delay:
                Text(Control.StepValue, (step?.Value ?? 2000).ToString());
                break;
            case RestAction.Application:
                Text(Control.StepPath, step?.Target ?? "");
                Text(Control.StepArguments, step?.Arguments ?? "");
                break;
        }
        RenderStepInfo(type);
    }

    private void RenderStepInfo(RestAction type)
    {
        string info = type switch
        {
            RestAction.SingleOutput when ComboIndex(Control.StepOptions) < 0 => "OutputDisconnected",
            RestAction.Game when ComboIndex(Control.StepOptions) < 0 => "NeedGameStep",
            RestAction.SingleOutput => "SingleOutputTip", RestAction.Game => "GameStepTip",
            RestAction.Application => "AppStepTip", RestAction.Delay => "DelayTip",
            RestAction.CpuOn => "CpuStepTip", RestAction.CpuOff => "CpuStopTip",
            RestAction.Hdr => "PresetHdrModeTip", RestAction.Gamepads => "GamepadPickTip",
            RestAction.BlackScreen => "PresetBlackTip", RestAction.Displays => "PresetDisplaysTip",
            RestAction.Sleep => "PcRunTip", RestAction.Lock => "PresetLockTip",
            RestAction.CycleOutput => "CycleOutputTip", _ => "MouseStepTip"
        };
        Text(Control.StepInfo, UiText.Get(info));
        SetTip(Control.StepOptions, UiText.Get(info));
        SetTip(Control.StepValue, UiText.Get(info));
    }

    private PresetStep? ReadStep()
    {
        int i = ComboIndex(Control.StepOptions);
        uint.TryParse(Read(Control.StepValue).Trim(), out var value);
        switch (StepType)
        {
            case RestAction.SingleOutput:
                if ((uint)i >= _stepOutputs.Length) { SetStatus("OutputDisconnected", true); return null; }
                return new(StepType, _stepOutputs[i].Key, _stepOutputs[i].Name);
            case RestAction.Game:
                if ((uint)i >= _stepGames.Length || _settings.FindLaunch(_stepGames[i].Id) == null)
                { SetStatus("NeedGameStep", true); return null; }
                return new(StepType, Profile: _stepGames[i].Id);
            case RestAction.Application:
                string path = Read(Control.StepPath).Trim().Trim('"');
                if (!PresetStep.IsExecutable(path) || !File.Exists(path)) { SetStatus("StepNeedFile", true); return null; }
                return new(StepType, path, Read(Control.StepArguments));
            case RestAction.Delay:
                if (value is 0 or > 86400000) { SetStatus("DelayTip", true); return null; }
                return new(StepType, Value: value);
            case RestAction.CpuOn:
                bool mhz = ComboIndex(Control.StepUnits) == 1;
                if (!new CpuProfile(mhz, value).Valid) { SetStatus("CpuLimitInvalid", true); return null; }
                return new(StepType, Value: value, MHz: mhz);
            case RestAction.Hdr: return new(StepType, Hdr: (HdrMode)Math.Max(0, i));
            default: return new(StepType);
        }
    }

    private void AdjustUnits(Control units, Control value)
    {
        bool mhz = ComboIndex(units) == 1;
        if (!uint.TryParse(Read(value), out uint entered) || !new CpuProfile(mhz, entered).Valid)
            Text(value, mhz ? "3000" : "75");
    }

    private bool StepCommand(Control id, uint notification)
    {
        if (id == Control.StepList && notification == 1) { SelectStep(); return true; }
        if (id == Control.StepType && notification == 1) { ShowStepFields(null); return true; }
        if (id == Control.StepUnits && notification == 1) { AdjustUnits(id, Control.StepValue); return true; }
        if (notification != 0) return false;
        int i = SelectedStep;
        switch (id)
        {
            case Control.StepBack: ShowPage(Page.Presets); return true;
            case Control.StepBrowse:
                try { if (PickFile() is { } path) Text(Control.StepPath, path); }
                catch (Exception e) { ReportAction(LaunchProfile.Error(e), true); }
                return true;
            case Control.StepUp when i > 0:
                (_steps[i], _steps[i - 1]) = (_steps[i - 1], _steps[i]); i--; break;
            case Control.StepDown when i >= 0 && i + 1 < _steps.Count:
                (_steps[i], _steps[i + 1]) = (_steps[i + 1], _steps[i]); i++; break;
            case Control.StepRemove when i >= 0: _steps.RemoveAt(i); break;
            case Control.StepAdd:
            case Control.StepReplace when i >= 0:
                if (ReadStep() is not { } step) return true;
                if (id == Control.StepAdd) { i = _steps.Count; _steps.Add(step); }
                else _steps[i] = step;
                break;
            default: return false;
        }
        RenderPresetButtons();
        RefreshSteps(i);
        Text(Control.Status, "");
        return true;
    }
}
