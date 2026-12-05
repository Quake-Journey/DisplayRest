using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DisplayRest;

internal static unsafe class ExecutablePicker
{
    internal static string? Select(nint owner, bool saveReport = false)
    {
        var buffer = new char[32768];
        if (saveReport) $"PCRest-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.txt".CopyTo(buffer);
        fixed (char* file = buffer)
        fixed (char* filter = saveReport ? "Text (*.txt)\0*.txt\0\0" : "EXE (*.exe)\0*.exe\0\0")
        fixed (char* extension = "txt")
        {
            var dialog = new OpenFile { Size = (uint)sizeof(OpenFile), Owner = owner, File = file,
                FileChars = (uint)buffer.Length, Filter = filter, FilterIndex = 1,
                Extension = saveReport ? (nint)extension : 0, Flags = saveReport ? 0x8080Eu : 0x8180Cu };
            if (saveReport ? GetSaveFileNameW(&dialog) : GetOpenFileNameW(&dialog)) return new string(file);
            int error = CommDlgExtendedError();
            if (error != 0) throw new Win32Exception(error);
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OpenFile
    {
        internal uint Size;
        internal nint Owner, Instance;
        internal char* Filter;
        internal nint CustomFilter;
        internal uint CustomChars, FilterIndex;
        internal char* File;
        internal uint FileChars;
        internal nint FileTitle;
        internal uint TitleChars;
        internal nint Directory, Title;
        internal uint Flags;
        internal ushort FileOffset, ExtensionOffset;
        internal nint Extension, Data, Hook, Template, Reserved;
        internal uint ReservedValue, ExtraFlags;
    }
    [DllImport("comdlg32.dll")] private static extern bool GetOpenFileNameW(OpenFile* dialog);
    [DllImport("comdlg32.dll")] private static extern bool GetSaveFileNameW(OpenFile* dialog);
    [DllImport("comdlg32.dll")] private static extern int CommDlgExtendedError();
    [DllImport("user32.dll")] internal static extern nint GetLastActivePopup(nint owner);
}
