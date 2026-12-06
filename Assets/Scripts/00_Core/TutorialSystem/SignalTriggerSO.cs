using System;
using UnityEngine;

namespace Core.TutorialSystem
{
    /// <summary>Trigger that fires when <see cref="TutorialSignals.Raise"/> is called with a matching key.</summary>
    [CreateAssetMenu(fileName = "TriggerSignal_", menuName = "Tutorial/Triggers/Signal")]
    public class SignalTriggerSO : TutorialTriggerSO
    {
        [Tooltip("Signal key to listen for, e.g. \"combat_started\".")]
        [SerializeField] private string signalKey;

        public override Action Subscribe(Action onTriggered)
        {
            if (string.IsNullOrEmpty(signalKey))
            {
                Debug.LogWarning($"[SignalTriggerSO] '{name}' has no signalKey.", this);
                return null;
            }

            void Handler(string key)
            {
                if (key == signalKey)
                    onTriggered?.Invoke();
            }

            TutorialSignals.OnSignal += Handler;
            return () => TutorialSignals.OnSignal -= Handler;
        }
    }
}