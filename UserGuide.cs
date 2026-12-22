using System;
using System.Diagnostics;
using System.IO;

namespace DisplayRest;

internal enum GuideFormat { Pdf, Docx }

internal static class UserGuide
{
    internal static readonly Version Version = typeof(App).Assembly.GetName().Version!;
    internal static readonly string Release = Version.ToString(3);
    internal static GuideFormat Format { get; set; }
    internal static string Extension(GuideFormat format) => format == GuideFormat.Docx ? "docx" : "pdf";
    internal static string Name(string locale, GuideFormat? format = null) => $"PCRest-{Release}.{locale}.{Extension(format ?? Format)}";
    internal static string Local(string locale, GuideFormat? format = null) => Path.Combine(AppContext.BaseDirectory, Name(locale, format));
    internal static string Cache(string locale, GuideFormat? format = null) => Path.Combine(UserSettings.Folder, "Help", Name(locale, format));
    internal static string? Find(string locale, GuideFormat? format = null)
    {
        string local = Local(locale, format);
        if (File.Exists(local)) return local;
        string cache = Cache(locale, format);
        return File.Exists(cache) ? cache : null;
    }

    internal static void AfterUpdate()
    {
        if (Find("ru") != null && Find("en") != null) return;
        try { Fetch("all").Dispose(); }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        { } // The Help button can retry without affecting the installed application.
    }

    internal static Process Fetch(string locale) =>
        Process.Start(AutomaticUpdate.StartInfo(Environment.ProcessPath!, "--fetch-help", locale, Extension(Format))) ?? throw new IOException();
}
