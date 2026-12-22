using System;
using System.Linq;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class MainWindow
{
    private static readonly int[] BatterySeconds = [5, 15, 30, 60];
    private string _batteryStatus = "";

    private void CreateBatteryControls()
    {
        _buildingPage = Page.Battery;
        Label(Control.BatteryHeading, 22, 101, 390, 39, Ink, _heading);
        Button(Control.BatteryBack, 432, 102, 198);
        Label(Control.BatteryTitle, 40, 161, 570, 25, Ink, _medium, Panel);
        void Row(Control title, Control picker, int y)
        {
            Label(title, 40, y + 6, 236, 24, Ink, _normal, Panel);
            AddCombo(picker, 280, y, 330);
        }
        Row(Control.BatteryStyleLabel, Control.BatteryStylePick, 196);
        Row(Control.BatterySourceLabel, Control.BatterySourcePick, 238);
        Row(Control.BatteryIntervalLabel, Control.BatteryInterval, 280);
        Row(Control.BatteryWarningLabel, Control.BatteryWarning, 322);
        CheckBox(Control.BatteryEnhanced, 40, 363, 570, Panel);
        Label(Control.BatteryHint, 40, 397, 570, 53, Muted, _small, Panel, wrap: true);
        Label(Control.BatteryReadings, 40, 489, 570, 27, Ink, _medium, Panel);
        Label(Control.BatteryState, 40, 526, 570, 104, Accent, _normal, Panel, wrap: true);
    }

    private void RenderBatteryPage()
    {
        var o = _settings.TrayBattery ?? new();
        SetLabels((Control.BatteryHeading, "BatteryOpen"), (Control.BatteryBack, "BackGamepads"),
            (Control.BatteryTitle, "BatteryTitle"), (Control.BatteryStyleLabel, "BatteryStyle"),
            (Control.BatterySourceLabel, "BatterySource"), (Control.BatteryIntervalLabel, "BatteryInterval"),
            (Control.BatteryWarningLabel, o.Sony ? "BatteryWarning" : "BatteryWarningXbox"), (Control.BatteryEnhanced, "BatteryEnhanced"),
            (Control.BatteryHint, "BatteryHint"), (Control.BatteryReadings, "BatteryReadings"));
        SetTips((Control.BatteryBack, "BackGamepads"),
            (Control.BatteryStylePick, "BatteryStyleTip"), (Control.BatterySourcePick, "BatterySourceTip"),
            (Control.BatteryInterval, "BatteryIntervalTip"), (Control.BatteryWarning, "BatteryWarningTip"),
            (Control.BatteryEnhanced, "BatteryEnhancedTip"));
        FillCombo(Control.BatteryStylePick, new[] { "BatteryOff", "BatteryNumber", "BatteryBars", "BatteryTooltip" }
            .Select(key => UiText.Get(key)), (int)o.Style);
        FillCombo(Control.BatterySourcePick, [UiText.Get("BatteryLowest"), UiText.Get("BatteryCycle"), "PlayStation",
            "Xbox / XInput", "Xbox 1", "Xbox 2", "Xbox 3", "Xbox 4"], (int)o.Source);
        FillCombo(Control.BatteryInterval, BatterySeconds.Select(n => UiText.Get("BatterySeconds", n)), Array.IndexOf(BatterySeconds, o.Seconds));
        if (o.Sony)
            FillCombo(Control.BatteryWarning, [UiText.Get("BatteryNoColor"), "10%", "20%", "30%", "40%"], o.Warning / 10);
        else
            FillCombo(Control.BatteryWarning, [UiText.Get("BatteryNoColor"), UiText.Get("BatteryXboxLow")], o.Warning == 0 ? 0 : 1);
        Check(Control.BatteryEnhanced, o.EnhancedBluetooth);
        bool enabled = o.Style != BatteryStyle.Off;
        EnableWindow(_controls[Control.BatterySourcePick], enabled);
        EnableWindow(_controls[Control.BatteryInterval], enabled);
        EnableWindow(_controls[Control.BatteryWarning], enabled && o.Style != BatteryStyle.Tooltip);
        EnableWindow(_controls[Control.BatteryEnhanced], enabled && o.Sony);
        SetBatteryStatus(_batteryStatus);
    }

    internal void SetBatteryStatus(string value)
    {
        _batteryStatus = value;
        if (_page != Page.Battery) return;
        string status = _settings.TrayBattery is not { Style: not BatteryStyle.Off } ? UiText.Get("BatteryDisabled") :
            value.Length == 0 ? UiText.Get("BatteryMissing") : value;
        Text(Control.BatteryState, status);
        SetTip(Control.BatteryState, status);
    }

    private bool BatteryCommand(Control id, uint notification)
    {
        if (id == Control.BatteryOpen && notification == 0) { ShowPage(Page.Battery); return true; }
        if (id == Control.BatteryBack && notification == 0) { ShowPage(Page.Gamepads); return true; }
        var options = _settings.TrayBattery ?? new();
        if (id == Control.BatteryEnhanced && notification == 0)
            Save(_settings with { TrayBattery = options with { EnhancedBluetooth = IsChecked(id) } });
        else if (notification == 1 && ComboIndex(id) is int i && i >= 0)
        {
            options = id switch
            {
                Control.BatteryStylePick => options with { Style = (BatteryStyle)i },
                Control.BatterySourcePick => options with { Source = (BatterySource)i },
                Control.BatteryInterval when i < BatterySeconds.Length => options with { Seconds = BatterySeconds[i] },
                Control.BatteryWarning => options with { Warning = options.Sony || i == 0 ? i * 10 : 20 },
                _ => options
            };
            if (options.Valid) Save(_settings with { TrayBattery = options });
        }
        else return true;
        RenderBatteryPage();
        return true;
    }
}
