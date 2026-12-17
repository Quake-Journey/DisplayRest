using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

// A tray notification must not create the settings window or hold a modal message loop.
internal sealed partial class MainWindow
{
    internal sealed class UpdateWindow : IDisposable
    {
        private const int Install = 101, Later = 102;
        private readonly NativeWindow _dialog;
        private readonly Action<bool> _answer;
        private readonly double _scale;
        private readonly nint _normal, _heading, _medium, _background, _panel, _accent, _outline, _button;
        private readonly nint _notes, _version, _install, _later;
        private bool _answered;
        internal nint Handle => _dialog.Handle;

        internal UpdateWindow(AvailableUpdate release, Action<bool> answer)
        {
            _answer = answer;
            const int width = 560, height = 438;
            GetWorkArea(48, 0, out var area, 0);
            int workWidth = area.Right - area.Left, workHeight = area.Bottom - area.Top;
            _scale = Math.Min(Math.Max(GetDpiForSystem(), 96) / 96.0,
                Math.Min((workWidth - 20) / (width + 20.0), (workHeight - 20) / (height + 40.0)));
            if (_scale <= 0) _scale = 1;
            const uint style = 0x00CA0000, extended = 0x00040000;
            var bounds = new Rect { Right = Px(width), Bottom = Px(height) };
            AdjustWindowRectEx(ref bounds, style, false, extended);
            int w = bounds.Right - bounds.Left, h = bounds.Bottom - bounds.Top;
            _dialog = new NativeWindow("PCRest.Update", OnMessage, App.Name, style, area.Left + (workWidth - w) / 2,
                area.Top + (workHeight - h) / 2, w, h, extended);
            try
            {
                int dark = 1;
                DwmSetWindowAttribute(Handle, 20, in dark, sizeof(int));
                _background = CreateSolidBrush(Background);
                _panel = CreateSolidBrush(Panel);
                _accent = CreateSolidBrush(Accent);
                _outline = CreateSolidBrush(Outline);
                _button = CreateSolidBrush(0x3B281B);
                _normal = Font(15, 400);
                _medium = Font(16, 600);
                _heading = Font(24, 600);

                Add("STATIC", UiText.Get("UpdateTitle"), 24, 18, 512, 34, 0x80, _heading);
                _version = Add("STATIC", $"PC Rest  {UserGuide.Release}  →  {release.Version}",
                    24, 56, 512, 26, 0x80, _medium);
                Add("STATIC", UiText.Get("UpdateChanges"), 24, 96, 512, 25, 0x80, _medium);
                _notes = Add("EDIT", ReleaseText(release.Notes, UiText.Locale), 24, 125, 512, 192,
                    TabStop | 0x00200844, _normal); // multiline, read-only, vertical scrollbar
                SendMessage(_notes, 0x00D3, 3, Px(10) | Px(10) << 16);
                SetWindowTheme(_notes, "DarkMode_Explorer", null);
                Add("STATIC", UiText.Get("UpdateRestart"), 24, 329, 512, 47, 0x80, _normal);
                _later = Add("BUTTON", UiText.Get("UpdateLater"), 162, 379, 222, 38, TabStop | 11, _normal, Later);
                _install = Add("BUTTON", UiText.Get("UpdateNow"), 394, 379, 142, 38, TabStop | 11, _normal, Install);
            }
            catch { Dispose(); throw; }
        }

        // Treat GitHub notes as plain text, never as HTML or executable links.
        internal static string ReleaseText(string markdown, string locale)
        {
            var all = new StringBuilder();
            var selected = new StringBuilder();
            bool include = false;
            using var lines = new StringReader(markdown);
            while (lines.ReadLine() is { } line)
            {
                string text = line.Trim().Replace("\0", "");
                if (text.StartsWith('#'))
                {
                    text = text.TrimStart('#', ' ');
                    if (text is "Русский" or "English" or "RU" or "EN")
                    {
                        include = (text is "Русский" or "RU") == (locale == "ru");
                        continue;
                    }
                }
                if (text.Length == 0) continue;
                if (text.StartsWith("- ") || text.StartsWith("* ")) text = "• " + text[2..];
                text = text.Replace("**", "").Replace("`", "");
                all.AppendLine(text).AppendLine();
                if (include) selected.AppendLine(text).AppendLine();
            }
            return all.Length == 0 ? UiText.Get("UpdateNoNotes") :
                (selected.Length > 0 ? selected : all).ToString().Trim();
        }

        private int Px(int units) => (int)Math.Round(units * _scale);
        private nint Font(int size, int weight) =>
            CreateFont(-Px(size), 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");

        private nint Add(string type, string text, int x, int y, int w, int h, uint style, nint font, int id = 0)
        {
            nint child = CreateWindow(0, type, text, Child | Visible | style, Px(x), Px(y), Px(w), Px(h),
                Handle, id, NativeWindow.Module, 0);
            if (child == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            SendMessage(child, 0x0030, font, 1);
            return child;
        }

        internal void Show()
        {
            ShowWindow(Handle, 9); // SW_RESTORE
            SetForegroundWindow(Handle);
        }

        internal bool FilterMessage(Message message)
        {
            if (message.Window != Handle && message.Window != _install && message.Window != _later && message.Window != _notes)
                return false;
            if (message.Id == KeyDown && (message.WParam == 27 || message.WParam == 13))
            {
                Respond(message.WParam == 13 && message.Window == _install);
                return true;
            }
            return IsDialogMessage(Handle, ref message);
        }

        private void Respond(bool install)
        {
            if (_answered) return;
            _answered = true;
            ShowWindow(Handle, 0);
            _answer(install);
        }

        private nint? OnMessage(nint hwnd, int message, nint w, nint l)
        {
            switch (message)
            {
                case CloseMessage: Respond(false); return 0;
                case CommandMessage when w == Install || w == Later || w == 2:
                    Respond(w == Install);
                    return 0;
                case 0x0014 when _background != 0:
                    GetClientRect(hwnd, out var client);
                    FillRect(w, in client, _background);
                    return 1;
                case ColorStaticMessage or ColorEditMessage:
                    SetTextColor(w, l == _version ? Accent : Ink);
                    SetBkColor(w, l == _notes ? Panel : Background);
                    return l == _notes ? _panel : _background;
                case DrawItemMessage:
                    var item = Marshal.PtrToStructure<DrawItem>(l);
                    bool primary = item.Id == Install, pressed = (item.State & 1) != 0;
                    var area = item.Area;
                    int saved = SaveDC(item.Dc);
                    FillRect(item.Dc, in area, _background);
                    DrawRounded(item.Dc, area, (item.State & 16) != 0 ? _accent : _outline,
                        pressed ? _panel : primary ? _accent : _button, Px(8));
                    SelectObject(item.Dc, _normal);
                    SetTextColor(item.Dc, primary && !pressed ? 0x1E2408 : Ink);
                    SetBkMode(item.Dc, 1);
                    DrawText(item.Dc, ReadText(item.Window), -1, ref area, 0x825);
                    RestoreDC(item.Dc, saved);
                    return 1;
            }
            return null;
        }

        public void Dispose()
        {
            _dialog.Dispose();
            foreach (var gdi in new[] { _normal, _medium, _heading, _background, _panel, _outline, _accent, _button })
                if (gdi != 0) DeleteObject(gdi);
        }
    }
}
