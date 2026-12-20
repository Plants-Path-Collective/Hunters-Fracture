using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Core.CombatSystem;
using Core.CombatSystem.Units;

namespace Core.UI.Beeper
{
    /// <summary>
    /// Shows the three combat slots (left, mid, right; any of them can be empty) and the bench.
    /// The player picks a unit and then picks a destination: another unit (swap), an empty
    /// combat slot (move) or a bench unit (swap with the bench).
    /// Also supports a one-shot "pick a target" mode used when consuming an item.
    /// </summary>
    public class PartyOverview : MonoBehaviour
    {
        [Header("--- Slots ---")]
        [SerializeField] private GameObject partySlotPrefab;
        [Tooltip("Parent of the combat slots. Must come before the bench in the hierarchy.")]
        [SerializeField] private Transform activeSlotsContainer;
        [Tooltip("Parent of the bench slots.")]
        [SerializeField] private Transform benchSlotsContainer;

        [Header("--- Feedback ---")]
        [Tooltip("Optional object shown while a unit is picked and waiting for a destination.")]
        [SerializeField] private GameObject swapHint;

        private AllyParty currentParty;
        private readonly List<PartySlot> activeSlots = new();
        private readonly List<PartySlot> benchSlots = new();
        private Action<PartyMemberData> consumableTargetSelected;
        private int pickedIndex = -1;

        /// <summary>True while a unit is picked and waiting for a destination.</summary>
        public bool IsPicking => pickedIndex >= 0;

        private void OnEnable()
        {
            GameManager gameManager = GameManager.Instance;
            if (gameManager == null || gameManager.party == null)
            {
                Debug.LogError($"[{nameof(PartyOverview)}] {nameof(GameManager)} has no party.", this);
                return;
            }

            Initialize(gameManager.party);
        }

        private void OnDisable()
        {
            UnsubscribeFromParty();
            ClearPick();
        }

        public void Initialize(AllyParty party)
        {
            if (party == null)
            {
                Debug.LogError($"[{nameof(PartyOverview)}] Cannot initialize from a null party.", this);
                return;
            }

            UnsubscribeFromParty();
            currentParty = party;
            currentParty.OnChanged += HandlePartyChanged;

            pickedIndex = -1;
            Rebuild();
        }

        public void Refresh() => Rebuild();

        /// <summary>Next confirmed unit (active or bench) is reported to the callback instead of picked.</summary>
        public void BeginConsumableTargetSelection(Action<PartyMemberData> onSelected)
        {
            ClearPick();
            consumableTargetSelected = onSelected;
        }

        public void CancelConsumableTargetSelection()
        {
            consumableTargetSelected = null;
        }

        /// <summary>
        /// Cancels the current pick, if any, and returns focus to the picked unit.
        /// Returns true when something was cancelled.
        /// </summary>
        public bool TryCancelPick()
        {
            if (!IsPicking)
                return false;

            int from = pickedIndex;
            ClearPick();
            FocusSlot(from);
            return true;
        }

        private void UnsubscribeFromParty()
        {
            if (currentParty != null)
                currentParty.OnChanged -= HandlePartyChanged;
        }

        private void HandlePartyChanged() => Rebuild();

        #region Build

        private void Rebuild()
        {
            if (currentParty == null)
                return;

            if (partySlotPrefab == null)
            {
                Debug.LogError($"[{nameof(PartyOverview)}] Party slot prefab is not assigned.", this);
                return;
            }

            int benchCount = Mathf.Max(0, currentParty.Members.Count - AllyParty.MaxMembers);

            EnsureSlots(activeSlots, activeSlotsContainer, AllyParty.MaxMembers, nameof(activeSlotsContainer));
            EnsureSlots(benchSlots, benchSlotsContainer, benchCount, nameof(benchSlotsContainer));

            // The three combat slots are always visible, empty or not.
            for (int i = 0; i < activeSlots.Count; i++)
            {
                PartySlot slot = activeSlots[i];
                slot.PartyIndex = i;

                if (!CombatSlots.TryFromIndex(i, out COMBAT_SLOT combatSlot))
                {
                    Debug.LogError($"[{nameof(PartyOverview)}] Party index {i} has no combat slot.", this);
                    slot.gameObject.SetActive(false);
                    continue;
                }

                slot.gameObject.SetActive(true);
                PartyMemberData member = currentParty.GetMember(i);
                if (member != null)
                    slot.PopulateSlot(member, combatSlot);
                else
                    slot.PopulateEmptySlot(combatSlot);
            }

            for (int j = 0; j < benchSlots.Count; j++)
            {
                PartySlot slot = benchSlots[j];
                int partyIndex = AllyParty.MaxMembers + j;
                slot.PartyIndex = partyIndex;

                PartyMemberData member = j < benchCount ? currentParty.GetMember(partyIndex) : null;
                slot.gameObject.SetActive(member != null);
                if (member != null)
                    slot.PopulateBenchSlot(member);
            }

            UpdatePickVisuals();
        }

        private void EnsureSlots(List<PartySlot> slots, Transform container, int count, string containerName)
        {
            if (slots.Count >= count)
                return;

            if (container == null)
            {
                Debug.LogError($"[{nameof(PartyOverview)}] {containerName} is not assigned.", this);
                return;
            }

            while (slots.Count < count)
            {
                GameObject slotObject = Instantiate(partySlotPrefab, container, false);
                PartySlot slot = slotObject.GetComponent<PartySlot>();
                if (slot == null)
                {
                    Debug.LogError($"[{nameof(PartyOverview)}] Party slot prefab is missing a " +
                                   $"{nameof(PartySlot)} component.", this);
                    Destroy(slotObject);
                    return;
                }

                slot.SlotClicked += HandleSlotClicked;
                slots.Add(slot);
            }
        }

        #endregion

        #region Pick & move

        private void HandleSlotClicked(PartySlot slot)
        {
            if (consumableTargetSelected != null)
            {
                if (slot.IsEmpty)
                    return;

                Action<PartyMemberData> onSelected = consumableTargetSelected;
                consumableTargetSelected = null;
                onSelected.Invoke(slot.Member);
                return;
            }

            int index = slot.PartyIndex;

            if (!IsPicking)
            {
                if (slot.IsEmpty)
                    return;

                pickedIndex = index;
                UpdatePickVisuals();
                return;
            }

            if (pickedIndex == index)
            {
                ClearPick();
                return;
            }

            int from = pickedIndex;
            pickedIndex = -1;

            // Combat slots accept empty destinations; the bench only swaps.
            bool moved = index < AllyParty.MaxMembers
                ? currentParty.TryPlaceInSlot(from, index)
                : currentParty.TrySwap(from, index);

            if (moved)
                return; // OnChanged triggers the rebuild; focus stays on the clicked slot.

            Debug.LogWarning($"[{nameof(PartyOverview)}] Could not move party index {from} to {index}.", this);
            UpdatePickVisuals();
        }

        private void ClearPick()
        {
            pickedIndex = -1;
            UpdatePickVisuals();
        }

        private void FocusSlot(int partyIndex)
        {
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null)
                return;

            PartySlot target = partyIndex < AllyParty.MaxMembers
                ? (partyIndex < activeSlots.Count ? activeSlots[partyIndex] : null)
                : (partyIndex - AllyParty.MaxMembers < benchSlots.Count
                    ? benchSlots[partyIndex - AllyParty.MaxMembers] : null);

            if (target != null && target.gameObject.activeInHierarchy)
                eventSystem.SetSelectedGameObject(target.gameObject);
        }

        private void UpdatePickVisuals()
        {
            for (int i = 0; i < activeSlots.Count; i++)
            {
                PartySlot slot = activeSlots[i];
                slot.SetPicked(i == pickedIndex);

                // Empty slots are only reachable as a destination, i.e. while a unit is picked.
                slot.SetInteractable(!slot.IsEmpty || IsPicking);
            }

            for (int j = 0; j < benchSlots.Count; j++)
                benchSlots[j].SetPicked(AllyParty.MaxMembers + j == pickedIndex);

            if (swapHint != null)
                swapHint.SetActive(IsPicking);

            ConfigureNavigation();
        }

        #endregion

        #region Navigation

        private void ConfigureNavigation()
        {
            List<Button> activeButtons = CollectButtons(activeSlots);
            List<Button> benchButtons = CollectButtons(benchSlots);

            LinkRow(activeButtons, benchButtons, true);
            LinkRow(benchButtons, activeButtons, false);
        }

        private static List<Button> CollectButtons(List<PartySlot> slots)
        {
            List<Button> buttons = new();
            foreach (PartySlot slot in slots)
            {
                if (slot == null || !slot.gameObject.activeSelf)
                    continue;

                Button button = slot.GetComponent<Button>();
                if (button != null && button.interactable)
                    buttons.Add(button);
            }

            return buttons;
        }

        private static void LinkRow(List<Button> row, List<Button> otherRow, bool rowIsActive)
        {
            for (int i = 0; i < row.Count; i++)
            {
                Button other = otherRow.Count > 0
                    ? otherRow[Mathf.Min(i, otherRow.Count - 1)]
                    : null;

                Navigation navigation = row[i].navigation;
                navigation.mode = Navigation.Mode.Explicit;

                // Slots inside the same group are stacked vertically.
                navigation.selectOnUp   = row.Count > 1 ? row[(i + row.Count - 1) % row.Count] : null;
                navigation.selectOnDown = row.Count > 1 ? row[(i + 1) % row.Count] : null;

                // Left/Right crosses over to the other group (active ↔ bench).
                navigation.selectOnLeft  = rowIsActive ? null : other;  // bench is on the right
                navigation.selectOnRight = rowIsActive ? other : null;  // active is on the left

                row[i].navigation = navigation;
            }
        }

        #endregion
    }
}