using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.Localization;
using Core;
using Core.UI;
using Core.TutorialSystem;
using Core.CombatSystem.ItemSystem;
using Player;

namespace World
{
    /// <summary>
    /// Allows the player to interact when near (trigger).
    /// The rewards only randomize per floor, so if Player
    /// unlocks an item, this cant be obtained in chest 
    /// until floor changes.
    /// </summary>
    public class Chest : MonoBehaviour, IPlayerInteractable
    {
        [SerializeField] private ItemCatalog itemCatalog;
        [Header("--- Configuration ---")]
        [Range(1, 10)] [SerializeField] private int rewardsQuantity;
        [ReadOnly] public List<ItemSO> rewards = new List<ItemSO>(0) ;

        [Header("Placeholders, replace with 3D Models later")]
        [SerializeField] private Transform lidPivot;

        [Header("Hold")]
        [SerializeField, Min(0f)] private float holdDuration = 0.8f;

        [Header("Input Hint")]
        [SerializeField] private LocalizedString hintLabel;
        [SerializeField, Range(1, 10)] private int hintPriority = 5;

        public LocalizedString HintLabel => hintLabel;
        public int HintPriority => hintPriority;

        private bool claimed;

        // ── IPlayerInteractable ─────────────────────────────────────────────
        public Transform InteractionPoint => transform;
        public float HoldDuration => holdDuration;
        public bool CanInteract => !claimed;
        public void Interact() => OpenChest();

        public float HoldProgress { get; private set; }
        public void OnHoldProgress(float progress) => HoldProgress = progress;

        private void Start()
        {
            RandomizeRewards();
            claimed = false;
        }

        private void RandomizeRewards()
        {
            rewards.Clear();

            List<ItemSO> canBeReward = new List<ItemSO>();
            foreach (ItemSO item in itemCatalog.AllItems)
            {
                if (itemCatalog.IsAvailable(item))
                    canBeReward.Add(item);
            }

            if (canBeReward.Count == 0)
            {
                Debug.LogWarning("[Chest] No items available for rewards.");
                return;
            }

            int remaining = Mathf.Max(1, rewardsQuantity);

            while (remaining > 0 && canBeReward.Count > 0)
            {
                int index = UnityEngine.Random.Range(0, canBeReward.Count);
                ItemSO chosenReward = canBeReward[index];
                rewards.Add(chosenReward);
                canBeReward.RemoveAt(index);
                remaining--;
            }

            canBeReward.Clear();
        }

        private void OpenChest()
        {
            if (claimed) return;
            claimed = true;
            HoldProgress = 0f;

            // Stop the player and the world while the lid opens
            InputManager input = InputManager.Instance;
            INPUTACTION_MAP previousMap = input.CurrentMap;
            input.ChangeActionMap(INPUTACTION_MAP.Empty);
            GameManager.Instance.RequestFreeze(this);

            lidPivot.DOLocalRotate(new Vector3(135f, 0f, 0f), 0.75f)
                .SetUpdate(true) // keeps playing while time is frozen
                .SetLink(gameObject)
                .OnComplete(() =>
                {
                    input.ChangeActionMap(previousMap);

                    // Keep the chest's freeze until the panel closes
                    bool opened = ItemAssignationController.TryOpen(rewards,
                        _ => GameManager.Instance.ReleaseFreeze(this));

                    if (!opened) GameManager.Instance.ReleaseFreeze(this);

                    TutorialSignals.Raise("chest_opened");
                });
        }
    }
}