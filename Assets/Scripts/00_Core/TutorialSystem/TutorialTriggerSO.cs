using System;
using UnityEngine;

namespace Core.TutorialSystem
{
    /// <summary>
    /// Reusable "when" of a tip. Subscribes to some event and notifies the manager when it happens.
    /// </summary>
    public abstract class TutorialTriggerSO : ScriptableObject
    {
        /// <summary>
        /// Starts listening and returns an action that stops listening.
        /// The callback must not be invoked synchronously from inside this method.
        /// This asset is shared by every tip using it, so never store per-subscription state in its fields:
        /// capture it in a closure instead.
        /// </summary>
        /// <param name="onTriggered">Called each time the underlying event happens.</param>
        /// <returns>Cleanup action that unsubscribes.</returns>
        public abstract Action Subscribe(Action onTriggered);
    }
}