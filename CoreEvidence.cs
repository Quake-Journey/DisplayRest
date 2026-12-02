using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Xml.Linq;

namespace DisplayRest;

internal sealed record CoreHistory(int Total, int Recent, DateTimeOffset Latest);
internal sealed class CoreEvidence
{
    internal readonly Dictionary<int, CoreHistory> ByCore = new();
    internal int Unmapped { get; private set; }

    internal void Include(string xml, CoreTopology topology, DateTimeOffset cutoff)
    {
        var root = XElement.Parse(xml);
        var ns = root.Name.Namespace;
        var system = root.Element(ns + "System");
        if ((string?)system?.Element(ns + "Provider")?.Attribute("Name") != "Microsoft-Windows-WHEA-Logger" ||
            ((string?)system?.Element(ns + "EventID") is not ("18" or "19"))) return;
        var fields = root.Element(ns + "EventData")?.Elements(ns + "Data");
        string? Value(string name) => fields?.FirstOrDefault(f => (string?)f.Attribute("Name") == name)?.Value;
        // Local TLB, cache hierarchy and internal parity reports. Bus/PCIe or memory errors
        // do not identify a faulty core merely because a processor reported them.
        if (Value("ErrorType") is not ("8" or "9" or "12")) return;
        if (!DateTimeOffset.TryParse((string?)system?.Element(ns + "TimeCreated")?.Attribute("SystemTime"),
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)) return;
        string? apic = Value("ApicId");
        bool hex = apic?.StartsWith("0x", StringComparison.OrdinalIgnoreCase) == true;
        if (!uint.TryParse(hex ? apic![2..] : apic, hex ? NumberStyles.HexNumber : NumberStyles.None,
            CultureInfo.InvariantCulture, out uint id) || !topology.ApicToCore.TryGetValue(id, out int core))
        {
            Unmapped++;
            return;
        }
        ByCore.TryGetValue(core, out var old);
        ByCore[core] = new((old?.Total ?? 0) + 1, (old?.Recent ?? 0) + (time >= cutoff ? 1 : 0),
            old != null && old.Latest > time ? old.Latest : time);
    }

    internal static unsafe CoreEvidence Read(CoreTopology topology, CancellationToken token)
    {
        const string filter = "*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (EventID=18 or EventID=19)]]";
        nint query = EvtQuery(0, "System", filter, 0x201); // channel path, newest first
        if (query == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var result = new CoreEvidence();
            var cutoff = DateTimeOffset.UtcNow.AddDays(-30);
            nint* events = stackalloc nint[16];
            char[] xml = new char[4096];
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (!EvtNext(query, 16, events, 750, 0, out uint count))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == 259) return result;
                    if (error == 1460) continue;
                    throw new Win32Exception(error);
                }
                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        while (true)
                        {
                            fixed (char* p = xml)
                            {
                                if (EvtRender(0, events[i], 1, xml.Length * 2, p, out int size, out _))
                                {
                                    result.Include(new string(p, 0, size / 2 - 1), topology, cutoff);
                                    break;
                                }
                                int error = Marshal.GetLastWin32Error();
                                if (error != 122) throw new Win32Exception(error);
                                xml = new char[(size + 1) / 2];
                            }
                        }
                    }
                }
                finally { for (int i = 0; i < count; i++) EvtClose(events[i]); }
            }
        }
        finally { EvtClose(query); }
    }

    [DllImport("wevtapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint EvtQuery(nint session, string channel, string query, uint flags);
    [DllImport("wevtapi.dll", SetLastError = true)]
    private static extern unsafe bool EvtNext(nint query, int capacity, nint* events, int timeout, int flags, out uint count);
    [DllImport("wevtapi.dll", SetLastError = true)]
    private static extern unsafe bool EvtRender(nint context, nint ev, int flags, int bytes, char* buffer, out int used, out int properties);
    [DllImport("wevtapi.dll")] private static extern bool EvtClose(nint handle);
}
