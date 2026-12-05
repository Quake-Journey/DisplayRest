using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DisplayRest;

// The timer only reveals the Cancel button. A slow Steam launch still owns the
// profile until Steam confirms it or the user explicitly cancels the wait.
internal static unsafe class SteamWaitDialog
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Config
    {
        internal uint Size;
        internal nint Parent, Instance;
        internal uint Flags, CommonButtons;
        internal char* Title;
        internal nint Icon;
        internal char* Instruction, Content;
        internal uint ButtonCount;
        internal nint Buttons;
        internal int DefaultButton;
        internal uint RadioCount;
        internal nint Radios;
        internal int DefaultRadio;
        internal nint Verification, Expanded, ExpandedText, CollapsedText, FooterIcon, Footer;
        internal delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint, int> Callback;
        internal nint Data;
        internal uint Width;
    }

    private sealed class State(Func<bool> ready)
    {
        internal readonly Func<bool> Ready = ready;
        internal bool Done;
        internal Exception? Error;
    }

    internal static bool Wait(Func<bool> ready)
    {
        var state = new State(ready);
        var handle = GCHandle.Alloc(state);
        try
        {
            fixed (char* title = App.Name, instruction = UiText.Get("SteamWaitTitle"), content = UiText.Get("SteamWaitBody"))
            {
                var config = new Config { Size = (uint)sizeof(Config), Flags = 0x0808, CommonButtons = 8, Title = title,
                    Instruction = instruction, Content = content, Callback = &OnNotification, Data = GCHandle.ToIntPtr(handle) };
                Marshal.ThrowExceptionForHR(TaskDialogIndirect(&config, 0, 0, 0));
            }
            if (state.Error != null) throw state.Error;
            return state.Done || ready();
        }
        finally { handle.Free(); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnNotification(nint window, uint message, nuint w, nint l, nint data)
    {
        if (message != 4) return 0; // TDN_TIMER
        var state = (State)GCHandle.FromIntPtr(data).Target!;
        try { state.Done = state.Ready(); }
        catch (Exception e) { state.Error = e; }
        if (state.Done || state.Error != null) WindowsNative.PostMessage(window, 0x0466, 2); // TDM_CLICK_BUTTON / IDCANCEL
        return 0;
    }

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern int TaskDialogIndirect(Config* config, nint button, nint radio, nint verification);
}
