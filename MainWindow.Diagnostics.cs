using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class MainWindow
{
    private string? _diagnosticsText;
    private bool _readingDiagnostics;
    private DualDisplay.Device[] _diagnosticDevices = [];

    private void CreateDiagnosticsControls()
    {
        _buildingPage = Page.Diagnostics;
        Label(Control.DiagnosticsHeading, 22, 101, 390, 39, Ink, _heading);
        Button(Control.DiagnosticsBack, 432, 102, 198);
        Label(Control.DiagnosticsHint, 40, 161, 570, 53, Muted, _normal, Panel, wrap: true);
        AddCombo(Control.DiagnosticsMonitor, 40, 216, 340);
        Button(Control.DiagnosticsProbe, 390, 210, 220);
        EditAt(Control.DiagnosticsText, 40, 253, 570, 321, int.MaxValue, multiline: true);
        SendMessage(_controls[Control.DiagnosticsText], 0x00CF, 1); // EM_SETREADONLY
        Button(Control.DiagnosticsRefresh, 40, 590, 145);
        Button(Control.DiagnosticsCopy, 194, 590, 199);
        Button(Control.DiagnosticsSave, 402, 590, 208);
    }

    private void RenderDiagnosticsLanguage()
    {
        SetLabels((Control.DiagnosticsOpen, "Diagnostics"), (Control.DiagnosticsHeading, "Diagnostics"),
            (Control.DiagnosticsBack, "DiagnosticsBack"), (Control.DiagnosticsHint, "DiagnosticsHint"),
            (Control.DiagnosticsRefresh, "Refresh"), (Control.DiagnosticsCopy, "DiagnosticsCopy"),
            (Control.DiagnosticsSave, "DiagnosticsSave"), (Control.DiagnosticsProbe, "DiagnosticsProbe"));
        SetTips((Control.DiagnosticsOpen, "DiagnosticsHint"), (Control.DiagnosticsRefresh, "DiagnosticsRefreshTip"),
            (Control.DiagnosticsCopy, "DiagnosticsCopyTip"), (Control.DiagnosticsSave, "DiagnosticsSaveTip"),
            (Control.DiagnosticsProbe, "DiagnosticsProbeTip"), (Control.DiagnosticsMonitor, "DiagnosticsProbeTip"));
    }

    private async void RefreshDiagnostics(bool queryMonitor = false)
    {
        if (_readingDiagnostics) return;
        _readingDiagnostics = true;
        var selected = _diagnosticDevices.ElementAtOrDefault(ComboIndex(Control.DiagnosticsMonitor));
        EnableWindow(_controls[Control.DiagnosticsProbe], false);
        EnableWindow(_controls[Control.DiagnosticsMonitor], false);
        EnableWindow(_controls[Control.DiagnosticsRefresh], false);
        EnableWindow(_controls[Control.DiagnosticsCopy], false);
        EnableWindow(_controls[Control.DiagnosticsSave], false);
        Text(Control.DiagnosticsText, UiText.Get("DiagnosticsReading"));
        MonitorDiagnostics.Snapshot? snapshot = null;
        Exception? error = null;
        try { snapshot = await Task.Run(() => MonitorDiagnostics.Collect(_version, queryMonitor ? selected : null)).ConfigureAwait(false); }
        catch (Exception e) { error = e; }
        _post(() =>
        {
            if (!_initialized) return;
            _readingDiagnostics = false;
            string? report = _diagnosticsText = snapshot?.Text;
            _diagnosticDevices = snapshot?.Devices.Where(d => d.Active).ToArray() ?? [];
            int index = Array.FindIndex(_diagnosticDevices, d => DisplayOutput.Keys.Equals(d.Key, selected?.Key));
            FillCombo(Control.DiagnosticsMonitor, _diagnosticDevices.Select(d => $"{MonitorLabel(d)} ({d.Source})"),
                index >= 0 ? index : _diagnosticDevices.Length > 0 ? 0 : -1);
            EnableWindow(_controls[Control.DiagnosticsMonitor], _diagnosticDevices.Length > 0);
            EnableWindow(_controls[Control.DiagnosticsProbe], _diagnosticDevices.Length > 0);
            Text(Control.DiagnosticsText, report ?? UiText.Get("DiagnosticsError", error?.Message));
            EnableWindow(_controls[Control.DiagnosticsRefresh], true);
            EnableWindow(_controls[Control.DiagnosticsCopy], report != null);
            EnableWindow(_controls[Control.DiagnosticsSave], report != null);
        });
    }

    private bool DiagnosticsCommand(Control id)
    {
        switch (id)
        {
            case Control.DiagnosticsOpen: ShowPage(Page.Diagnostics); break;
            case Control.DiagnosticsBack: ShowPage(Page.Settings); break;
            case Control.DiagnosticsRefresh: RefreshDiagnostics(); break;
            case Control.DiagnosticsProbe: RefreshDiagnostics(queryMonitor: true); break;
            case Control.DiagnosticsCopy when _diagnosticsText != null:
                nint edit = _controls[Control.DiagnosticsText];
                SendMessage(edit, 0x00B1, 0, -1); // EM_SETSEL
                SendMessage(edit, 0x0301); // WM_COPY
                break;
            case Control.DiagnosticsSave when _diagnosticsText is { } report:
                try
                {
                    if (PickFile(saveReport: true) is { } path)
                    {
                        File.WriteAllText(path, report, Encoding.UTF8);
                        SetStatus("DiagnosticsSaved");
                    }
                }
                catch (Exception e) { ReportAction(UiText.Get("DiagnosticsError", e.Message), true); }
                break;
        }
        return true;
    }
}
