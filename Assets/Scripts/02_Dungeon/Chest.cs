using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Core;
using Core.UI;
using Core.TutorialSystem;
using Core.CombatSystem.ItemSystem;

namespace Dungeon
{
    /// <summary>
    /// Allows the player to interact when near (trigger).
    /// The rewards only randomize per floor, so if Player
    /// unlocks an item, this cant be obtained in chest 
    /// until floor changes.
    /// </summary>
    public class Chest : MonoBehaviour
    {
        [SerializeField] private ItemCatalog itemCatalog;
        [Header("--- Configuration ---")]
        [SerializeField] private int rewardsQuantity = 1;
        [ReadOnly] public List<ItemSO> rewards = new List<ItemSO>(0) ;

        [Header("Placeholders, replace with 3D Models later")]
        [SerializeField] private Transform lidPivot;

        [Header("Hold Prompt")]
        [SerializeField] private GameObject promptRoot;
        [SerializeField] private Image promptFill;

        private bool claimed;
        private InputAction interactAction;
        
        // ── Internal State ──────────────────────────────────────────────────
        private bool playerCanInteract = false;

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

        private void Update()
        {
            if (!playerCanInteract || claimed) return;

            // InputManager may not exist yet when this wakes up, so resolve it lazily.
            if (interactAction == null)
            {
                if (InputManager.Instance == null) return;
                interactAction = InputManager.Instance.Actions.Dungeon.Interact;
            }

            // Drive the radial fill while the hold is in progress.
            if (promptFill != null)
            {
                promptFill.fillAmount = interactAction.inProgress
                    ? interactAction.GetTimeoutCompletionPercentage()
                    : 0f;
            }

            // Performed fires when the Hold completes (WasPressedThisFrame would fire on press).
            if (interactAction.WasPerformedThisFrame())
                OpenChest();
        }

        private void OpenChest()
        {
            if (claimed == true) return;

            Debug.Log("[Chest] Opening chest.");
            Vector3 targetRot = new Vector3(135, 0, 0);
            lidPivot.transform.DORotate(targetRot, 0.75f);

            claimed = true;
            SetPromptVisible(false);

            ItemAssignationController.TryOpen(rewards);
            TutorialSignals.Raise("chest_opened");

            Debug.Log("[Chest] Giving reward.");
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

            playerCanInteract = true;
            SetPromptVisible(!claimed);
        }

        private void OnTriggerExit(Collider other)
        {
            if (!other.CompareTag("Player")) return;

            playerCanInteract = false;
            SetPromptVisible(false);
        }
    }
}