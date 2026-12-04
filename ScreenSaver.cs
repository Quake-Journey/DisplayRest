using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DisplayRest;

internal sealed record ScreenSaver(bool Enabled, uint Seconds, bool EnableManaged, bool TimeoutManaged)
{
    private const string Desktop = @"Control Panel\Desktop";
    private const string Policy = @"Software\Policies\Microsoft\Windows\Control Panel\Desktop";
    private const string SaverFile = "SCRNSAVE.EXE";
    // A session marker survives a forced process exit without writing portable preferences to disk.
    private const string PauseMarker = "PCRest.ScreenSaver.95074BE2-844E-4359-850C-30364069ECC9";
    internal static bool RestorePending => GlobalFindAtom(PauseMarker) != 0;

    // Only the session value is changed. Leave the user's saved choice, timer and security settings intact.
    internal static string PauseForSession()
    {
        if (PauseRestriction() is { } reason) return reason;
        if (!Read().Enabled) return "IdleSaverOff";
        ushort marker = GlobalAddAtom(PauseMarker);
        if (marker == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        try { WriteParameter(0x11, 0, persist: false); }
        catch { GlobalDeleteAtom(marker); throw; }
        return "IdleSaverPaused";
    }

    internal static string? PauseRestriction()
    {
        using var policy = Registry.CurrentUser.OpenSubKey(Policy);
        using var personalization = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\System");
        using var system = Registry.LocalMachine.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\System");
        if (system?.GetValue("InactivityTimeoutSecs") is int limit && limit > 0) return "IdleLockManaged";
        if (policy?.GetValue("ScreenSaveActive") != null || policy?.GetValue("ScreenSaveTimeOut") != null ||
            policy?.GetValue("ScreenSaverIsSecure") != null || policy?.GetValue(SaverFile) != null ||
            personalization?.GetValue("NoDispScrSavPage") is 1)
            return "IdleSaverManaged";
        if (ReadParameter(0x76) != 0) return "IdleSaverSecure"; // SPI_GETSCREENSAVESECURE
        return null;
    }

    internal static void ResumeAfterPause()
    {
        ushort marker = GlobalFindAtom(PauseMarker);
        if (marker == 0) return;
        using var policy = Registry.CurrentUser.OpenSubKey(Policy);
        using var desktop = Registry.CurrentUser.OpenSubKey(Desktop);
        // A later explicit disable by the user or a policy takes precedence.
        if ((policy?.GetValue("ScreenSaveActive") ?? desktop?.GetValue("ScreenSaveActive"))?.ToString() != "0"
            && ReadParameter(0x10) == 0)
            WriteParameter(0x11, 1, persist: false);
        GlobalDeleteAtom(marker);
    }

    [DllImport("kernel32.dll", EntryPoint = "GlobalFindAtomW", CharSet = CharSet.Unicode)]
    private static extern ushort GlobalFindAtom(string name);
    [DllImport("kernel32.dll", EntryPoint = "GlobalAddAtomW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort GlobalAddAtom(string name);
    [DllImport("kernel32.dll")] private static extern ushort GlobalDeleteAtom(ushort atom);

    internal static ScreenSaver Read()
    {
        using var policy = Registry.CurrentUser.OpenSubKey(Policy);
        using var desktop = Registry.CurrentUser.OpenSubKey(Desktop);
        bool selected = !string.IsNullOrWhiteSpace((policy?.GetValue(SaverFile) ?? desktop?.GetValue(SaverFile)) as string);
        return new(ReadParameter(0x10) != 0 && selected, ReadParameter(0x0E),
            policy?.GetValue("ScreenSaveActive") is not null, policy?.GetValue("ScreenSaveTimeOut") is not null);
    }

    internal static void SetEnabled(bool enabled)
    {
        var current = Read();
        if (current.EnableManaged)
            throw new RestUnavailableException("SaverManaged");
        if (enabled && current.Seconds == 0)
            throw new RestUnavailableException("SaverInvalid");
        using var policy = Registry.CurrentUser.OpenSubKey(Policy);
        using var desktop = Registry.CurrentUser.OpenSubKey(Desktop, writable: enabled);
        object? previous = desktop?.GetValue(SaverFile, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        bool chooseBlank = enabled && policy?.GetValue(SaverFile) is null && string.IsNullOrWhiteSpace(previous as string);
        var blank = Path.Combine(Environment.SystemDirectory, "scrnsave.scr");
        if (chooseBlank)
        {
            if (desktop is null || !File.Exists(blank))
                throw new RestUnavailableException("SaverSelect");
            desktop.SetValue(SaverFile, blank, RegistryValueKind.String);
        }
        try
        {
            WriteParameter(0x11, enabled ? 1u : 0u);
        }
        catch (Win32Exception)
        {
            if (chooseBlank && Equals(desktop!.GetValue(SaverFile), blank))
            {
                if (previous is null) desktop.DeleteValue(SaverFile, false);
                else desktop.SetValue(SaverFile, previous);
            }
            throw;
        }
    }

    internal static void SetTimeout(uint seconds)
    {
        if (seconds is 0 or > int.MaxValue)
            throw new RestUnavailableException("SaverInvalid");
        if (Read().TimeoutManaged)
            throw new RestUnavailableException("SaverManaged");
        WriteParameter(0x0F, seconds);
    }

    private static uint ReadParameter(uint action) =>
        GetParameter(action, 0, out uint value, 0) ? value : throw new Win32Exception(Marshal.GetLastWin32Error());

    private static void WriteParameter(uint action, uint value, bool persist = true)
    {
        if (!SetParameter(action, value, 0, persist ? 3u : 0u))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    private static extern bool GetParameter(uint action, uint param, out uint data, uint flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    private static extern bool SetParameter(uint action, uint param, nint data, uint flags);
}
