using System.Collections.Generic;
using Dungeon;
using TMPro;
using UnityEngine;

namespace Core
{
    // ── Dungeon ─────────────────────────────────────────────────────────────

    public class DungeonSceneSetter : SceneSetter
    {
        protected override INPUTACTION_MAP InitialActionMap => INPUTACTION_MAP.Dungeon;

        /// <summary>The variants of one dungeon floor: scene objects kept inactive until one is picked.</summary>
        [System.Serializable]
        public class FloorVariants
        {
            [Tooltip("Up to 3 inactive scene objects. One of them is activated at random.")]
            public List<GameObject> variants = new List<GameObject>();
        }

        public GameObject inputHints;
        public GameObject logText;
        public GameObject globalVisuals;

        [Header("--- Dungeon Floors ---")]
        [Tooltip("One entry per floor (3). Each entry lists that floor's variants.")]
        public List<FloorVariants> floors = new List<FloorVariants>();

        public int FloorCount => floors.Count;

        /// <summary>The variant that is active right now, or null.</summary>
        public GameObject ActiveVariant { get; private set; }

        protected override void OnSceneReady()
        {
            UIManager.Instance.inputsHints = inputHints;
            UIManager.Instance.dungeonLogText = logText.GetComponent<TextMeshProUGUI>();
            GameManager.Instance.globalVisuals = globalVisuals;

            PlayerEntity.Instance.SetCurrentParty(GameManager.Instance.party);

            ActivateRandomVariant();

            Debug.Log($"[DungeonSceneSetter] Scene ready — {InitialActionMap} map active.");
        }

        /// <summary>Activates a random variant of the current floor.</summary>
        public GameObject ActivateRandomVariant() => ActivateRandomVariant(GameManager.Instance.CurrentFloor);

        /// <summary>
        /// Activates a random variant of the given floor and deactivates every other one.
        /// The ladder will call this with CurrentFloor + 1. Returns the activated variant,
        /// or null if the floor does not exist or has no variants.
        /// </summary>
        public GameObject ActivateRandomVariant(int floorIndex)
        {
            if (floorIndex < 0 || floorIndex >= floors.Count)
            {
                Debug.LogWarning($"[DungeonSceneSetter] Floor {floorIndex} does not exist ({floors.Count} configured).");
                return null;
            }

            DeactivateAllVariants();

            var candidates = new List<GameObject>();
            foreach (GameObject variant in floors[floorIndex].variants)
                if (variant != null) candidates.Add(variant);

            if (candidates.Count == 0)
            {
                Debug.LogWarning($"[DungeonSceneSetter] Floor {floorIndex} has no variants assigned.");
                return null;
            }

            ActiveVariant = candidates[Random.Range(0, candidates.Count)];
            ActiveVariant.SetActive(true);
            return ActiveVariant;
        }

        private void DeactivateAllVariants()
        {
            foreach (FloorVariants floor in floors)
                foreach (GameObject variant in floor.variants)
                    if (variant != null) variant.SetActive(false);

            ActiveVariant = null;
        }
    }
}