using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace DisplayRest;

internal sealed record CpuWatch(CpuProfile Limit, string[] Paths, bool Enabled = true)
{
    internal bool Valid => Limit is { Valid: true, Minutes: 0 } && Paths is { Length: > 0 } && Paths.All(PresetStep.IsExecutable);

    internal bool Running()
    {
        if (!Enabled) return false;
        if (!ProcessAffinity.ProcessIdToSessionId(Environment.ProcessId, out uint session))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        bool found = false;
        ProcessAffinity.Enumerate((pid, name) =>
        {
            if (found || pid == Environment.ProcessId) return;
            foreach (var path in Paths)
            {
                if (!name.Equals(Path.GetFileName(path.AsSpan()), StringComparison.OrdinalIgnoreCase)) continue;
                if (!ProcessAffinity.ProcessIdToSessionId(pid, out uint other) || other != session) return;
                using var process = ProcessAffinity.Open(pid, writable: false);
                if (process.IsInvalid) return;
                try { found = Paths.Contains(ProcessAffinity.ImagePath(process), CoreRule.Paths); }
                catch (Win32Exception) { } // Process exited while querying its executable.
                return;
            }
        });
        return found;
    }
}
