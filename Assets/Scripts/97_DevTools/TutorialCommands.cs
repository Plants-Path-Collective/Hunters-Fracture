#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Text;
using Core.TutorialSystem;
using DevTools;
using UnityEngine.Scripting;

/// <summary>Dev console commands for testing the tutorial system without gameplay emitters.</summary>
[Preserve]
internal static class TutorialCommands
{
    [ConsoleCommand("tip.list", "Lists every tip and whether it has been seen.")]
    private static string ListTips()
    {
        var manager = TutorialManager.Instance;
        if (manager == null || manager.Catalog == null) return "TutorialManager or catalog not available.";

        var sb = new StringBuilder();
        sb.AppendLine($"Context: {manager.GetCurrentContext()} | Repeat each run: {manager.RepeatEachRun}");
        foreach (var tip in manager.Catalog.Tips)
        {
            if (tip == null) continue;
            sb.AppendLine($"[{(manager.IsSeen(tip.tipID) ? "x" : " ")}] {tip.tipID} ({tip.category})");
        }
        return sb.ToString();
    }

    [ConsoleCommand("tip.show", "Queues a tip, respecting seen state, context and blockers.")]
    private static string ShowTip(string tipID)
    {
        var manager = TutorialManager.Instance;
        if (manager == null) return "TutorialManager not available.";
        return manager.Request(tipID) ? $"Queued '{tipID}'." : $"Could not queue '{tipID}' (unknown or already seen).";
    }

    [ConsoleCommand("tip.replay", "Shows a tip immediately, ignoring seen state and context.")]
    private static string ReplayTip(string tipID)
    {
        var manager = TutorialManager.Instance;
        if (manager == null) return "TutorialManager not available.";
        return manager.Replay(tipID) ? $"Replaying '{tipID}'." : $"Unknown tip '{tipID}'.";
    }

    [ConsoleCommand("tip.signal", "Raises a tutorial signal, e.g. tip.signal combat_started.")]
    private static string RaiseSignal(string key)
    {
        TutorialSignals.Raise(key);
        return $"Raised signal '{key}'.";
    }

    [ConsoleCommand("tip.repeat", "Enables or disables repeating tips every run.")]
    private static string SetRepeat(bool enabled)
    {
        var manager = TutorialManager.Instance;
        if (manager == null) return "TutorialManager not available.";

        manager.RepeatEachRun = enabled;
        return $"Repeat each run: {manager.RepeatEachRun}";
    }

    [ConsoleCommand("tip.reset", "Forgets all seen tips.")]
    private static string ResetTips()
    {
        var manager = TutorialManager.Instance;
        if (manager == null) return "TutorialManager not available.";

        manager.ResetProgress();
        return "Tutorial progress reset.";
    }
}
#endif