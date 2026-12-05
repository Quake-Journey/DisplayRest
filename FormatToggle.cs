namespace DisplayRest;

using System;
using System.Linq;

internal sealed record FormatToggle(string Monitor, string Name, DisplayFormat First, DisplayFormat Second, Shortcut? Shortcut)
{
    internal bool Valid => !string.IsNullOrWhiteSpace(Monitor) && !string.IsNullOrWhiteSpace(Name) && First != Second &&
        First.Valid && Second.Valid && First.Source == Second.Source && Shortcut is not { IsValid: false };

    // A third format in the second bank goes back to the first bank, just like the second format itself.
    internal DisplayFormat Next(DisplayFormat current)
    {
        if (current == Second) return First;
        if (current.Source == FormatSource.Monitor && current != First &&
            First.PanelCode >> 8 != Second.PanelCode >> 8 && current.PanelCode >> 8 == Second.PanelCode >> 8) return First;
        return Second;
    }

    internal void Run()
    {
        using var owner = LaunchProfile.MutexFor("transition", Monitor);
        if (!LaunchProfile.Acquire(owner, 0)) throw new RestUnavailableException("LaunchTransitionBusy");
        try
        {
            var state = MonitorModeCache.ForAction(DualDisplay.Find(Monitor), First.Source);
            if (!state.Modes.Contains(First) || !state.Modes.Contains(Second)) throw new RestUnavailableException("LaunchUnavailable");
            bool changed = false;
            try { LaunchProfile.EnsureMode(Monitor, Next(state.Current), ref changed); }
            catch (Exception e)
            {
                if (changed) LaunchProfile.Rollback(Monitor, state.Current, e);
                throw;
            }
        }
        finally { owner.ReleaseMutex(); }
    }
}
