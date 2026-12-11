using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;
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

        [Header("Hold Prompt")]
        [SerializeField, Min(0f)] private float holdDuration = 0.8f;
        [SerializeField] private GameObject promptRoot;
        [SerializeField] private Image promptFill;

        private bool claimed;

        // ── IPlayerInteractable ─────────────────────────────────────────────
        public Transform InteractionPoint => transform;
        public float HoldDuration => holdDuration;
        public bool CanInteract => !claimed;
        public void Interact() => OpenChest();

        public void OnHoldProgress(float progress)
        {
            if (promptFill != null) promptFill.fillAmount = progress;
        }

        private void Awake()
        {
            if (promptFill == null)
            {
                Debug.LogError("[Chest] 'promptFill' is not assigned.", this);
                return;
            }

            // Configured here so it doesn't depend on Inspector setup.
            // These properties live on the Image, so InputEvent swapping the sprite doesn't reset them.
            promptFill.type = Image.Type.Filled;
            promptFill.fillMethod = Image.FillMethod.Vertical;
            promptFill.fillOrigin = (int)Image.OriginVertical.Bottom;
            promptFill.fillAmount = 0f;

            if (promptRoot != null)
                promptRoot.transform.rotation = Quaternion.identity;
        }

        private void Start()
        {
            RandomizeRewards();
            claimed = false;
            SetPromptVisible(false);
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
            SetPromptVisible(false);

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

        private void SetPromptVisible(bool visible)
        {
            if (promptRoot != null)
            {
                promptRoot.SetActive(visible);
                if (visible) promptRoot.transform.rotation = Quaternion.identity;
            }

            if (promptFill != null) promptFill.fillAmount = 0f;
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!other.CompareTag("Player")) return;

            SetPromptVisible(!claimed);
        }

        private void OnTriggerExit(Collider other)
        {
            if (!other.CompareTag("Player")) return;

            SetPromptVisible(false);
        }
    }
}