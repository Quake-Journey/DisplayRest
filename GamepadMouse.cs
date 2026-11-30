using System;
using System.Runtime.InteropServices;

namespace DisplayRest;

// Reports supply button edges immediately. A timer moves the pointer while a stick stays deflected.
internal sealed class GamepadMouse
{
    internal sealed class Source
    {
        internal int Generation;
        internal GamepadButtons IgnoreUntilReleased;
    }

    private const GamepadButtons Triggers = GamepadButtons.LeftTrigger | GamepadButtons.RightTrigger;
    private const double DeadZone = 0.22;
    private const uint Move = 1, LeftDown = 2, LeftUp = 4, RightDown = 8, RightUp = 16;
    private Source? _owner;
    private GamepadButtons _pressed, _reserved;
    private int _generation;
    private double _vx, _vy, _fractionX, _fractionY;
    private long _lastMove;
    internal bool Enabled { get; private set; }
    internal bool Moving => _vx != 0 || _vy != 0;

    internal void Configure(bool enabled, GamepadButtons reserved)
    {
        Release();
        _generation++;
        _reserved = reserved & Triggers;
        Enabled = enabled;
    }

    internal void Forget(Source source)
    {
        if (_owner == source)
            Release();
        source.Generation = 0;
    }

    internal void Sample(Source source, double x, double y, GamepadButtons buttons)
    {
        if (!Enabled)
            return;
        var triggers = buttons & Triggers & ~_reserved;
        if (source.Generation != _generation)
        {
            source.Generation = _generation;
            source.IgnoreUntilReleased = triggers;
        }
        source.IgnoreUntilReleased &= triggers;
        triggers &= ~source.IgnoreUntilReleased;
        if (_owner != null && _owner != source)
            return;

        double radius = Math.Sqrt(x * x + y * y);
        if (radius <= DeadZone && triggers == 0)
        {
            if (_owner == source)
                Release();
            return;
        }
        _owner = source;
        SetButtons(triggers);
        if (radius <= DeadZone)
        {
            StopMotion();
            return;
        }
        // Squared response allows both fine pointing and crossing a large TV.
        double distance = (Math.Min(radius, 1) - DeadZone) / (1 - DeadZone);
        double speed = 1400 * distance * distance / radius;
        if (!Moving)
            _lastMove = Environment.TickCount64;
        _vx = x * speed;
        _vy = y * speed;
    }

    internal void Tick(long now)
    {
        if (!Moving)
            return;
        double seconds = Math.Clamp(now - _lastMove, 0, 60) / 1000.0;
        _lastMove = now;
        _fractionX += _vx * seconds;
        _fractionY += _vy * seconds;
        int dx = (int)_fractionX, dy = (int)_fractionY;
        _fractionX -= dx;
        _fractionY -= dy;
        if (dx != 0 || dy != 0)
            Send(dx, dy, Move);
    }

    private void Release()
    {
        SetButtons(0);
        _owner = null;
        StopMotion();
    }

    private void StopMotion() => _vx = _vy = _fractionX = _fractionY = 0;

    private void SetButtons(GamepadButtons buttons)
    {
        var changed = buttons ^ _pressed;
        if (changed == 0)
            return;
        uint flags = 0;
        if ((changed & GamepadButtons.RightTrigger) != 0)
            flags |= (buttons & GamepadButtons.RightTrigger) != 0 ? LeftDown : LeftUp;
        if ((changed & GamepadButtons.LeftTrigger) != 0)
            flags |= (buttons & GamepadButtons.LeftTrigger) != 0 ? RightDown : RightUp;
        if (Send(0, 0, flags))
            _pressed = buttons;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        internal int X, Y;
        internal uint Data, Flags, Time;
        internal nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        internal uint Type;
        internal MouseInput Mouse;
    }

    private static unsafe bool Send(int x, int y, uint flags)
    {
        var input = new Input { Mouse = new MouseInput { X = x, Y = y, Flags = flags } };
        return SendInput(1, in input, sizeof(Input)) == 1;
    }

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, in Input input, int bytes);
}
