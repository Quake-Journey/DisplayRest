using System;
using System.Diagnostics;
using System.IO;

namespace DisplayRest;

internal static class UserGuide
{
    internal static readonly Version Version = typeof(App).Assembly.GetName().Version!;
    internal static readonly string Release = Version.ToString(3);
    internal static string Name(string locale) => $"PCRest-{Release}.{locale}.docx";
    internal static string Local(string locale) => Path.Combine(AppContext.BaseDirectory, Name(locale));
    internal static string Cache(string locale) => Path.Combine(UserSettings.Folder, "Help", Name(locale));
    internal static string? Find(string locale) => File.Exists(Local(locale)) ? Local(locale) :
        File.Exists(Cache(locale)) ? Cache(locale) : null;

    internal static void AfterUpdate()
    {
        if (Find("ru") != null && Find("en") != null) return;
        try { Fetch("all").Dispose(); }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        { } // The Help button can retry without affecting the installed application.
    }

    internal static Process Fetch(string locale) =>
        Process.Start(AutomaticUpdate.StartInfo(Environment.ProcessPath!, "--fetch-help", locale)) ?? throw new IOException();
}
