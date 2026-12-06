using System.Collections.Generic;
using UnityEngine;

namespace Core.TutorialSystem
{
    /// <summary>
    /// Passive registry of every <see cref="TutorialTipSO"/>, searchable by ID.
    /// Assigned by reference to <see cref="TutorialManager"/>; not a Singleton.
    /// </summary>
    [CreateAssetMenu(fileName = "TutorialTipCatalog", menuName = "Tutorial/Tip Catalog")]
    public class TutorialTipCatalog : ScriptableObject
    {
        [SerializeField] private List<TutorialTipSO> tips = new();

        private Dictionary<string, TutorialTipSO> lookup;

        /// <summary>All tips in catalog order.</summary>
        public IReadOnlyList<TutorialTipSO> Tips => tips;

        /// <summary>Finds a tip by its <c>tipID</c>.</summary>
        public bool TryGet(string tipID, out TutorialTipSO tip)
        {
            BuildLookup();
            return lookup.TryGetValue(tipID ?? string.Empty, out tip);
        }

        private void BuildLookup()
        {
            if (lookup != null) return;

            lookup = new Dictionary<string, TutorialTipSO>();
            foreach (var tip in tips)
            {
                if (tip == null) continue;

                if (string.IsNullOrEmpty(tip.tipID))
                {
                    Debug.LogWarning($"[TutorialTipCatalog] Tip '{tip.name}' has an empty tipID and was skipped.", tip);
                    continue;
                }

                if (!lookup.TryAdd(tip.tipID, tip))
                    Debug.LogWarning($"[TutorialTipCatalog] Duplicate tipID '{tip.tipID}' on '{tip.name}'.", tip);
            }
        }

        private void OnEnable() => lookup = null;
        private void OnValidate() => lookup = null;
    }
}