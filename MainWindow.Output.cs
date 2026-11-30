using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class MainWindow
{
    private sealed record ScreenRow(string Key, string Name, bool Connected, bool Active);
    private List<ScreenRow> _screenRows = [];
    private ScreenRow? SelectedScreen
    {
        get
        {
            int index = (int)SendMessage(_controls[Control.OutputList], 0x0188); // LB_GETCURSEL
            return (uint)index < _screenRows.Count ? _screenRows[index] : null;
        }
    }

    private void CreateOutputControls()
    {
        _buildingPage = Page.Output;
        Label(Control.OutputHeading, 22, 101, 385, 39, Ink, _heading);
        Button(Control.BackToDisplays, 426, 102, 204);
        Label(Control.OutputCount, 40, 166, 397, 24, Ink, _medium, Panel);
        Button(Control.OutputRefresh, 447, 158, 163);
        Add(Control.OutputList, "LISTBOX", 40, 200, 570, 139, TabStop | 0x00A00101, Ink, Field);
        SetWindowTheme(_controls[Control.OutputList], "DarkMode_Explorer", null);
        Label(Control.SingleOutputTitle, 40, 395, 390, 24, Ink, _medium, Panel);
        Button(Control.SingleOutputRun, 447, 388, 163);
        AddShortcutRow(Control.SingleOutputKey, Control.SingleOutputCapture, Control.SingleOutputClear, 440);
        Label(Control.CycleOutputTitle, 40, 543, 390, 24, Ink, _medium, Panel);
        Button(Control.CycleOutputRun, 447, 536, 163);
        AddShortcutRow(Control.CycleOutputKey, Control.CycleOutputCapture, Control.CycleOutputClear, 590);
    }

    private void RefreshOutputs()
    {
        string? previous = SelectedScreen?.Key;
        DisplayOutput.Monitor[] connected;
        string heading;
        try
        {
            connected = DisplayOutput.Read();
            heading = UiText.Get("OutputCount", connected.Length);
        }
        catch (Win32Exception error)
        {
            connected = [];
            heading = UiText.Get("DeviceReadError", error.NativeErrorCode);
        }
        var rows = connected.Select(m => new ScreenRow(_settings.FindScreen(m.Key)?.Key ?? m.Key,
            m.Name, true, m.Active)).ToList();
        foreach (var binding in _settings.Screens)
            if (!rows.Exists(s => DisplayOutput.Keys.Equals(s.Key, binding.Key)))
                rows.Add(new(binding.Key, binding.Name, false, false));

        int selected = rows.FindIndex(s => DisplayOutput.Keys.Equals(s.Key, previous));
        if (selected < 0 && rows.Count != 0)
            selected = 0;
        if (_capturing && _captureTarget == CommandTarget.SingleOutput &&
            (selected < 0 || !DisplayOutput.Keys.Equals(rows[selected].Key, previous)))
            StopCapture();
        _screenRows = rows;
        nint list = _controls[Control.OutputList];
        SendMessage(list, 0x0184); // LB_RESETCONTENT
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            string state = UiText.Get(!row.Connected ? "OutputOffline" : row.Active ? "OutputActive" : "OutputStandby");
            SendText(list, 0x0180, 0, $"{i + 1}.  {row.Name}   ·   {state}");
        }
        SendMessage(list, 0x0186, selected); // LB_SETCURSEL
        Text(Control.OutputCount, heading);
        EnableWindow(_controls[Control.CycleOutputRun], connected.Length > 1);
        RenderOutputRow();
    }

    private void RenderOutputRow()
    {
        var row = SelectedScreen;
        RenderRow(CommandTarget.SingleOutput, _settings.FindScreen(row?.Key)?.Shortcut,
            Control.SingleOutputKey, Control.SingleOutputCapture, Control.SingleOutputClear);
        EnableWindow(_controls[Control.SingleOutputRun], row?.Connected == true);
        bool stable = row != null && !row.Key.StartsWith("session:", StringComparison.Ordinal);
        EnableWindow(_controls[Control.SingleOutputCapture], stable);
        if (row != null && !stable)
            SetTips((Control.SingleOutputKey, "OutputNoIdentity"));
    }

    private bool SaveScreenShortcut(Shortcut? key) => SelectedScreen is { } row &&
        Save(_settings.SetScreenShortcut(row.Key, row.Name, key));
}
