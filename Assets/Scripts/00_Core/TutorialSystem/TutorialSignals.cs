using System;

namespace Core.TutorialSystem
{
    /// <summary>
    /// Static hub for tutorial signals. Gameplay systems call <see cref="Raise"/> without knowing
    /// the tutorial system exists; nothing happens if nobody is subscribed.
    /// </summary>
    public static class TutorialSignals
    {
        /// <summary>Raised with the signal key every time <see cref="Raise"/> is called.</summary>
        public static event Action<string> OnSignal;

        /// <summary>Reports that something tutorial-relevant happened (e.g. "combat_started").</summary>
        /// <param name="key">Non-empty signal key. Must match <see cref="SignalTriggerSO"/> exactly.</param>
        public static void Raise(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            OnSignal?.Invoke(key);
        }
    }
}