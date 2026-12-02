using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using static DisplayRest.WindowsNative;

namespace DisplayRest;

internal sealed partial class DisplayControl
{
    private const int MapTimer = 8;
    private readonly Queue<(KeyMap Rule, nint Window, long Time)> _mapQueue = new();
    private readonly int[] _sentKeys = new int[5];
    private int _sentCount;
    private long _releaseAt;

    private void QueueMappedKeys(Guid id, nint foreground)
    {
        if (foreground == 0 || _captureWindow != 0 || IsOff || _settings.FindMap(id) is not { Enabled: true } map) return;
        if (_mapQueue.Count >= 16) return;
        _mapQueue.Enqueue((map, foreground, Environment.TickCount64));
        PumpMappedKeys();
    }

    private bool PassedDown(int key) => _forwardedKeys.TryGetValue(key, out bool passed) && passed;

    private void PumpMappedKeys()
    {
        long now = Environment.TickCount64;
        if (_sentCount != 0)
        {
            if (now < _releaseAt) return;
            if (!ReleaseMappedKeys()) { ReportMapFailure(); return; }
        }
        while (_mapQueue.TryPeek(out var job))
        {
            if (GetForegroundWindow() != job.Window || _settings.FindMap(job.Rule.Id) != job.Rule ||
                _captureWindow != 0 || IsOff || now - job.Time > 2500)
            {
                _mapQueue.Dequeue();
                continue;
            }
            if (SetTimer(_window, MapTimer, 25) == 0)
            {
                _mapQueue.Clear();
                ReportMapFailure();
                return;
            }
            // Wait out unrelated physical modifiers rather than changing what the user is holding.
            var held = HeldModifiers();
            var output = job.Rule.Output;
            if ((held & ~output.Modifiers) != 0 || (output.Key != 0 &&
                (_forwardedKeys.ContainsKey(output.Key) || GetAsyncKeyState(output.Key) < 0))) return;
            int count = 0;
            ReadOnlySpan<int> leftModifiers = [0xA2, 0xA0, 0xA4, 0x5B];
            foreach (int key in leftModifiers)
            {
                var modifier = Shortcut.ModifierFor(key);
                if ((output.Modifiers & modifier) != 0 && (held & modifier) == 0) _sentKeys[count++] = key;
            }
            if (output.Key != 0) _sentKeys[count++] = output.Key;
            if (count == 0) return; // A modifiers-only output is already held.
            _mapQueue.Dequeue();
            _sentCount = KeyOutput.Send(_sentKeys.AsSpan(0, count), up: false);
            if (_sentCount != count)
            {
                ReleaseMappedKeys();
                ReportMapFailure();
            }
            else _reportedMapFailure = false;
            // Polling overlay tools need a visible down interval. Keep the low-level hook responsive.
            _releaseAt = now + 160;
            return;
        }
        KillTimer(_window, MapTimer);
    }

    private bool ReleaseMappedKeys()
    {
        Span<int> release = stackalloc int[5];
        int count = 0;
        for (int i = _sentCount - 1; i >= 0; i--)
            if (!PassedDown(_sentKeys[i])) release[count++] = _sentKeys[i];
        int sent = count == 0 ? 0 : KeyOutput.Send(release[..count], up: true);
        _sentCount = count - sent;
        for (int i = 0; i < _sentCount; i++)
            _sentKeys[i] = release[count - 1 - i];
        return _sentCount == 0;
    }

    private bool _reportedMapFailure;
    private void ReportMapFailure()
    {
        if (!_reportedMapFailure) _postToUi(() => MapSendFailed?.Invoke());
        _reportedMapFailure = true;
    }

    private void StopMappedKeys()
    {
        _mapQueue.Clear();
        if (_sentCount != 0) ReleaseMappedKeys();
        if (_window != 0) KillTimer(_window, MapTimer);
    }
}

internal static class KeyOutput
{
    internal const int Marker = 0x5043524B;

    // Win64 INPUT is 40 bytes. KEYBDINPUT begins after the padded type field.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    internal struct Input
    {
        [FieldOffset(0)] internal uint Type;
        [FieldOffset(8)] internal ushort Key;
        [FieldOffset(10)] internal ushort Scan;
        [FieldOffset(12)] internal uint Flags;
        [FieldOffset(24)] internal nint ExtraInfo;
    }

    internal static unsafe int Send(ReadOnlySpan<int> keys, bool up)
    {
        Input* batch = stackalloc Input[keys.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            uint scan = MapVirtualKey((uint)keys[i], 4);
            batch[i] = new Input { Type = 1, Key = (ushort)keys[i], Scan = (byte)scan,
                Flags = ((scan >> 8) == 0xE0 ? 1u : 0u) | (up ? 2u : 0u), ExtraInfo = Marker };
        }
        return (int)SendInput((uint)keys.Length, batch, sizeof(Input));
    }

    [DllImport("user32.dll")]
    private static extern unsafe uint SendInput(uint count, Input* input, int bytes);
}
