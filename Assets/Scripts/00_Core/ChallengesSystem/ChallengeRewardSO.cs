using UnityEngine;
using UnityEngine.Localization;

namespace Core.ChallengesSystem
{
    /// <summary>
    /// Base class for anything granted when a challenge is completed.
    /// </summary>
    public abstract class ChallengeRewardSO : ScriptableObject
    {
        [Header("Display")]
        [Tooltip("Line shown in the Beeper, e.g. 'Unlocks: Aniki Magazine'. Empty = nothing is shown.")]
        [SerializeField] private LocalizedString description;

        /// <summary>
        /// Applies the reward. Must not store per-player state in the asset.
        /// </summary>
        /// <param name="manager">Manager that owns the persistent state.</param>
        public abstract void Grant(ChallengeManager manager);

        /// <summary>
        /// Localized line for the Beeper. Null or empty shows nothing.
        /// Reward types can override it to build the line from their own data.
        /// </summary>
        public virtual string Describe() =>
            description == null || description.IsEmpty ? null : description.GetLocalizedString();
    }
}