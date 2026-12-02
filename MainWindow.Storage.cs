using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class MainWindow
{
    private const string ProjectUrl = "https://github.com/Quake-Journey/DisplayRest";
    private void OpenProject()
    {
        try { Process.Start(new ProcessStartInfo(ProjectUrl) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or SecurityException)
        { ReportAction(UiText.Get("ProjectOpenError", ProjectUrl), true); }
    }

    private void RenderStorage()
    {
        SetLabels((Control.StorageLabel, "StorageTitle"), (Control.ProjectLink, "ProjectLink"));
        SetTips((Control.StoragePick, "StorageTip"), (Control.StoragePath, "StorageTip"), (Control.ProjectLink, "ProjectTip"));
        try
        {
            var mode = ProfileStore.Location;
            FillCombo(Control.StoragePick, [UiText.Get("StorageRegistry"), UiText.Get("StoragePortable")], (int)mode);
            Text(Control.StoragePath, mode == ProfileLocation.Portable ? ProfileStore.IniPath : @"HKEY_CURRENT_USER\" + ProfileStore.RegistryPath);
        }
        catch (Exception e) when (ProfileStore.IsError(e)) { Text(Control.StoragePath, UiText.Get("StorageError", e.Message)); }
    }

    internal void ShowStorageSettings()
    {
        ShowPage(Page.Settings);
        SetStatus("StorageChanged");
    }

    private void SelectStorage()
    {
        int index = ComboIndex(Control.StoragePick);
        if (index is not (0 or 1)) return;
        try
        {
            var to = (ProfileLocation)index;
            if (to == ProfileStore.Location) return;
            RenderStorage();
            string target = UiText.Get(to == ProfileLocation.Portable ? "StoragePortable" : "StorageRegistry");
            string prompt = UiText.Get("StoragePrompt", target);
            if (HasPendingEdits) prompt += "\n\n" + UiText.Get("StorageDrafts");
            int choice = MessageBox(Handle, prompt, App.Name, 0x223); // Yes / No / Cancel, default Cancel
            if (choice is not (6 or 7)) return;
            bool migrate = choice == 6;
            var settings = ProfileStore.Switch(to, migrate);
            _settings = settings;
            _switchProfile(settings, migrate);
            RenderStorage();
            SetStatus("StorageChanged");
        }
        catch (Exception e) when (ProfileStore.IsError(e))
        {
            RenderStorage();
            ReportAction(UiText.Get("StorageError", e.Message), true);
        }
    }
}
