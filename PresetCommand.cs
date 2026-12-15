using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace DisplayRest;

// Only transport a saved name or built-in verbs. Never accept executable paths from window messages.
internal sealed record PresetCommand(string? Name, string[] Actions)
{
    internal const int CopyData = 0x004A;
    private const int Tag = 0x50524318;
    private const int MaxChars = 16384;

    internal static PresetCommand? Parse(string[] args)
    {
        if (args.Length < 3 || !args[0].Equals(LaunchProfile.ExecuteOption, StringComparison.OrdinalIgnoreCase)) return null;
        if (args[1].Equals("preset", StringComparison.OrdinalIgnoreCase) && args.Length == 3 &&
            args[2].Trim().Length is > 0 and <= RestPreset.MaxName)
            return new(args[2].Trim(), []);
        if (!args[1].Equals("action", StringComparison.OrdinalIgnoreCase)) return null;
        var actions = args[2..];
        return actions.All(a => Step(a, new()) != null) ? new(null, actions) : null;
    }

    private static PresetStep? Step(string verb, CpuProfile cpu) => verb.ToLowerInvariant() switch
    {
        var text when text.StartsWith("delay=", StringComparison.Ordinal) && uint.TryParse(text.AsSpan(6),
            System.Globalization.NumberStyles.None, null, out uint ms) && ms is > 0 and <= 86400000 =>
            new(RestAction.Delay, Value: ms),
        var text when text.Length == 24 && text.StartsWith("display=", StringComparison.Ordinal) &&
            text.AsSpan(8).IndexOfAnyExcept("0123456789abcdef") < 0 => new(RestAction.SingleOutput, text),
        "next-display" => new(RestAction.CycleOutput),
        "mouse-on" => new(RestAction.MouseOn),
        "mouse-off" => new(RestAction.MouseOff),
        "cpu-on" => new(RestAction.CpuOn, Value: cpu.Value, MHz: cpu.MHz),
        "cpu-off" => new(RestAction.CpuOff),
        "hdr-on" => new(RestAction.Hdr, Hdr: HdrMode.On),
        "hdr-off" => new(RestAction.Hdr, Hdr: HdrMode.Off),
        "hdr-toggle" => new(RestAction.Hdr),
        "displays-off" => new(RestAction.Displays),
        "disconnect-gamepads" => new(RestAction.Gamepads),
        "black-screen" => new(RestAction.BlackScreen),
        "lock" => new(RestAction.Lock),
        "sleep" => new(RestAction.Sleep),
        _ => null
    };

    internal PresetStep[]? Resolve(UserSettings settings)
    {
        if (Name == null) return Actions.Select(a => Step(a, settings.Cpu ?? new())!).ToArray();
        var matches = settings.PresetList.Where(p => p.Name.Trim().Equals(Name, StringComparison.OrdinalIgnoreCase)).ToArray();
        return matches.Length == 1 ? matches[0].Sequence : null;
    }

    internal int Error(int code) => LaunchProfile.ReportCommandError(code switch
    {
        2 => UiText.Get("PresetMissing", Name),
        3 => UiText.Get("PresetBusy"),
        _ => UiText.Get("PresetDeliveryError")
    }, 1);

    internal unsafe int Send()
    {
        string payload = Name == null ? "a" + string.Join(' ', Actions) : "p" + Name;
        if (payload.Length > MaxChars) return Error(0);
        nint host = 0;
        for (int i = 0; i < 50 && host == 0; i++)
        {
            host = FindWindowW("DisplayRest.Host", null);
            if (host == 0) Thread.Sleep(50);
        }
        fixed (char* str = payload)
        {
            var data = new Packet { Id = Tag, Bytes = payload.Length * 2, Text = str };
            if (host == 0 || SendMessageTimeoutW(host, CopyData, 0, &data, 2, 5000, out var result) == 0)
                return Error(0);
            return result == 1 ? 0 : Error((int)result);
        }
    }

    internal static unsafe PresetCommand? Receive(nint address)
    {
        if (address == 0) return null;
        var packet = *(Packet*)address;
        if (packet.Id != Tag || packet.Bytes is < 4 or > MaxChars * 2 || packet.Bytes % 2 != 0 || packet.Text == null) return null;
        var value = new string(packet.Text, 1, packet.Bytes / 2 - 1);
        return packet.Text[0] switch
        {
            'p' => Parse(["-execute", "preset", value]),
            'a' => Parse(["-execute", "action", .. value.Split(' ')]),
            _ => null
        };
    }

    private unsafe struct Packet { internal nuint Id; internal int Bytes; internal char* Text; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint FindWindowW(string name, string? title);
    [DllImport("user32.dll")]
    private static extern unsafe nint SendMessageTimeoutW(nint window, int msg, nint sender, Packet* data, uint flags, uint timeout, out nuint result);
}
