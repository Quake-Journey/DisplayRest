using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class MainWindow
{
    private readonly CoreRule _coreRule;
    private readonly Action _scheduleCoreRule;
    private readonly Action<Action> _post;
    private readonly List<string> _coreApps = new();
    private CoreTopology? _layout;
    private ProcessorCore[] _coreRows = [];
    private ulong _excluded;
    private bool _coreDraftReady;
    private CoreEvidence? _evidence;
    private CancellationTokenSource? _coreScan;
    private bool _pickingApp, _exitAfterPicker;
    private string? _coreLoadError;
    private bool CoresEdited => _coreDraftReady && (!_coreApps.SequenceEqual(_coreRule.State.Apps, CoreRule.Paths) ||
        _excluded != (_coreRule.State.Layout == _layout?.Signature ? _coreRule.State.Excluded : 0));

    private string? PickFile(bool saveReport = false)
    {
        string? path;
        _pickingApp = true;
        try { path = ExecutablePicker.Select(Handle, saveReport); }
        finally
        {
            _pickingApp = false;
            if (_exitAfterPicker) _exit();
        }
        return _exitAfterPicker ? null : path;
    }

    private void CreateCoreControls()
    {
        _buildingPage = Page.Cores;
        Label(Control.CoresTitle, 22, 101, 390, 39, Ink, _heading);
        Button(Control.CoresBack, 432, 102, 198);
        Label(Control.CoresAppsLabel, 40, 158, 565, 24, Ink, _medium, Panel);
        Add(Control.CoresApps, "LISTBOX", 40, 190, 424, 92, TabStop | 0x00B00101, Ink, Field);
        Button(Control.CoresAdd, 475, 190, 135);
        Button(Control.CoresRemove, 475, 235, 135);
        Label(Control.CoresLabel, 40, 323, 565, 24, Ink, _medium, Panel);
        Add(Control.CoresList, "LISTBOX", 40, 354, 570, 112, TabStop | 0x00A00109, Ink, Field);
        Button(Control.CoresScan, 40, 476, 249);
        Button(Control.CoresProposal, 300, 476, 310);
        Label(Control.CoresEvidence, 40, 519, 570, 31, Muted, _small, Panel, wrap: true);
        Button(Control.CoresApply, 40, 573, 249);
        Button(Control.CoresRestore, 300, 573, 310);
        Label(Control.CoresState, 40, 616, 570, 25, Ink, _small, Panel, wrap: true);
        SetWindowTheme(_controls[Control.CoresList], "DarkMode_Explorer", null);
        SetWindowTheme(_controls[Control.CoresApps], "DarkMode_Explorer", null);
    }

    private void RenderCoreLanguage()
    {
        SetLabels((Control.CoresOpen, "CoreTitle"), (Control.CoresTitle, "CoreTitle"), (Control.CoresBack, "CpuBack"),
            (Control.CoresAppsLabel, "CoreApps"), (Control.CoresAdd, "CoreAdd"), (Control.CoresRemove, "CoreRemove"),
            (Control.CoresLabel, "CorePick"), (Control.CoresScan, "CoreScan"), (Control.CoresProposal, "CoreProposal"),
            (Control.CoresApply, "Apply"), (Control.CoresRestore, "CpuRestore"));
        SetTips((Control.CoresOpen, "CoreRuleTip"), (Control.CoresAdd, "CoreAppTip"), (Control.CoresRemove, "CoreRemoveTip"),
            (Control.CoresApps, "CoreAppTip"), (Control.CoresList, "CoreSelectTip"), (Control.CoresScan, "CoreScanTip"),
            (Control.CoresProposal, "CoreProposalTip"), (Control.CoresApply, "CoreRuleTip"),
            (Control.CoresRestore, "CoreRestoreTip"), (Control.CoresBack, "CpuBack"));
        if (_coreDraftReady) RenderCoreList();
    }

    private void RefreshCorePage()
    {
        if (!_coreDraftReady)
        {
            try
            {
                _coreRule.Load();
                _layout = _coreRule.Topology;
                _coreApps.AddRange(_coreRule.State.Apps);
                _excluded = _coreRule.State.Layout == _layout.Signature ? _coreRule.State.Excluded : 0;
                _coreDraftReady = true;
                _coreLoadError = null;
                RenderCoreApps(0);
                RenderCoreList();
            }
            catch (Exception e) when (CoreRule.IsError(e)) { _coreLoadError = CoreRule.ErrorText(e); }
        }
        RenderCoreStatus();
    }

    private void RenderCoreApps(int selection)
    {
        nint list = _controls[Control.CoresApps];
        SendMessage(list, 0x0184);
        int width = 0;
        foreach (string path in _coreApps)
        {
            string label = $"{System.IO.Path.GetFileName(path)}   ·   {path}";
            SendText(list, 0x0180, 0, label);
            width = Math.Max(width, label.Length * 9);
        }
        SendMessage(list, 0x0194, Px(width)); // horizontal extent
        SendMessage(list, 0x0186, Math.Min(selection, _coreApps.Count - 1));
    }

    private void RenderCoreList()
    {
        if (_layout == null) return;
        _coreRows = _layout.Cores.OrderByDescending(c => _evidence?.ByCore.GetValueOrDefault(c.Index)?.Recent ?? 0)
            .ThenByDescending(c => _evidence?.ByCore.GetValueOrDefault(c.Index)?.Total ?? 0).ThenBy(c => c.Index).ToArray();
        nint list = _controls[Control.CoresList];
        SendMessage(list, 0x0184);
        for (int i = 0; i < _coreRows.Length; i++)
        {
            var core = _coreRows[i];
            string label = $"{UiText.Get("CoreIndex", core.Index)}   ·   CPU {string.Join(", ", core.Threads)}";
            if (_evidence?.ByCore.GetValueOrDefault(core.Index) is { } history)
                label += $"   ·   WHEA {history.Total} ({UiText.Get("CoreRecent", history.Recent)})   ·   {history.Latest.LocalDateTime:d}";
            SendText(list, 0x0180, 0, label);
            if ((core.Mask & _excluded) != 0) SendMessage(list, 0x0185, 1, i);
        }
        RenderCoreStatus();
    }

    internal void RenderCoreStatus()
    {
        if (_page != Page.Cores) return;
        EnableWindow(_controls[Control.CoresAdd], _coreDraftReady);
        EnableWindow(_controls[Control.CoresRemove], (int)SendMessage(_controls[Control.CoresApps], 0x0188) >= 0);
        EnableWindow(_controls[Control.CoresApply], _coreApps.Count > 0 && _layout?.ValidSelection(_excluded) == true);
        EnableWindow(_controls[Control.CoresRestore], _coreRule.Monitoring);
        EnableWindow(_controls[Control.CoresScan], _layout != null && _coreScan == null);
        bool candidates = _evidence?.ByCore.Values.Any(h => h.Recent > 0) == true;
        EnableWindow(_controls[Control.CoresProposal], candidates && _coreScan == null);
        string scan = UiText.Get(_coreScan != null ? "CoreScanning" : _evidence == null ? "CoreSelectTip" :
            candidates ? "CoreFound" : "CoreNoRecent");
        if (_evidence?.Unmapped > 0) scan += " " + UiText.Get("CoreUnmapped", _evidence.Unmapped);
        Text(Control.CoresEvidence, scan);
        var state = _coreRule.State;
        string status = state.Enabled ? UiText.Get("CoreRunning", _coreRule.Running) :
            UiText.Get(state.Originals.Length > 0 ? "CoreRestoring" : "CoreOff");
        if (!state.Enabled && state.Layout.Length > 0 && _layout != null && state.Layout != _layout.Signature)
            status = UiText.Get("CoreChanged");
        if (_coreRule.Skipped > 0) status += " · " + UiText.Get("CoreSkipped", _coreRule.Skipped);
        Text(Control.CoresState, _coreLoadError ?? status);
    }

    private bool CoreCommand(Control id, uint notification)
    {
        if (notification == 1 && id is Control.CoresList or Control.CoresApps)
        {
            if (id == Control.CoresList)
            {
                _excluded = 0;
                for (int i = 0; i < _coreRows.Length; i++)
                    if (SendMessage(_controls[id], 0x0187, i) > 0) _excluded |= _coreRows[i].Mask;
            }
            RenderCoreStatus();
            return true;
        }
        if (notification != 0) return false;
        try
        {
            switch (id)
            {
                case Control.CoresOpen: ShowPage(Page.Cores); return true;
                case Control.CoresBack: ShowPage(Page.Pc); return true;
                case Control.CoresAdd:
                    if (PickFile() is { } path)
                    {
                        if (CoreRule.Paths.Equals(path, Environment.ProcessPath)) throw new RestUnavailableException("CoreNeedApp");
                        if (!_coreApps.Contains(path, CoreRule.Paths)) _coreApps.Add(path);
                        RenderCoreApps(_coreApps.FindIndex(p => CoreRule.Paths.Equals(p, path)));
                    }
                    break;
                case Control.CoresRemove:
                    int index = (int)SendMessage(_controls[Control.CoresApps], 0x0188);
                    if ((uint)index < _coreApps.Count) { _coreApps.RemoveAt(index); RenderCoreApps(index); }
                    break;
                case Control.CoresScan: BeginCoreScan(); break;
                case Control.CoresProposal:
                    foreach (var core in _coreRows)
                        if (_evidence?.ByCore.GetValueOrDefault(core.Index)?.Recent > 0) _excluded |= core.Mask;
                    RenderCoreList();
                    break;
                case Control.CoresApply:
                    _coreRule.Enable(_coreApps, _excluded);
                    SetStatus("CoreSaved");
                    break;
                case Control.CoresRestore:
                    _coreRule.Disable();
                    SetStatus(_coreRule.Monitoring ? "CoreRestoring" : "CoreRestored");
                    break;
                default: return false;
            }
        }
        catch (Exception e) when (CoreRule.IsError(e)) { ReportAction(CoreRule.ErrorText(e), true); }
        RenderCoreStatus();
        if (id is Control.CoresApply or Control.CoresRestore) _scheduleCoreRule();
        return true;
    }

    internal bool CloseCorePickerForExit()
    {
        if (!_pickingApp) return false;
        _exitAfterPicker = true;
        var dialog = ExecutablePicker.GetLastActivePopup(Handle);
        if (dialog != 0 && dialog != Handle) PostMessage(dialog, CloseMessage);
        else SetTimer(Handle, 6, 50);
        return true;
    }

    private void BeginCoreScan()
    {
        if (_coreScan != null || _layout == null) return;
        var layout = _layout;
        var cancel = _coreScan = new CancellationTokenSource();
        _ = Task.Run(() =>
        {
            CoreEvidence? result = null;
            Exception? error = null;
            try { result = CoreEvidence.Read(layout, cancel.Token); }
            catch (OperationCanceledException) { }
            catch (Exception e) { error = e; }
            _post(() =>
            {
                bool show = !cancel.IsCancellationRequested && _initialized;
                cancel.Dispose();
                _coreScan = null;
                if (!show) return;
                _evidence = result;
                RenderCoreList();
                if (error != null && _page == Page.Cores) ReportAction(CoreRule.ErrorText(error), true);
            });
        });
    }
}
