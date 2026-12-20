using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;
using Core.CombatSystem.Units;
using UnityEngine.Localization;

namespace Core.UI.Beeper
{
    public class PartySlot : MonoBehaviour,
        IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
    {
        /// <summary>Raised only when the slot holds a member.</summary>
        public event Action<PartyMemberData, COMBAT_SLOT> Clicked;

        /// <summary>Raised on every click, including empty slots.</summary>
        public event Action<PartySlot> SlotClicked;

        [Header("--- Identity ---")]
        public TextMeshProUGUI nameLabel;
        public Image portraitImage;

        [Header("--- Combat Info ---")]
        [Tooltip("The combat slot this party member is assigned to. Meaningless for bench slots.")]
        public COMBAT_SLOT combatSlot; 

        [Header("--- Status Bars ---")]
        public Image HPBar;
        public Image SPBar;

        [Header("--- Feedback ---")]
        public GameObject selectionHighlight;
        [Tooltip("Optional marker shown while this slot is picked to be swapped.")]
        public GameObject pickedMarker;
        [Tooltip("Optional object shown while this slot has no member (e.g. an 'Empty' label).")]
        public GameObject emptyMarker;

        /// <summary>Member shown by this slot, or null when it is empty.</summary>
        public PartyMemberData Member => member;

        /// <summary>True when this slot is an empty combat slot.</summary>
        public bool IsEmpty => member == null;

        /// <summary>True when this slot was populated as a bench slot.</summary>
        public bool IsBench { get; private set; }

        /// <summary>Index of this slot in the party roster. Set by the owner of the slot.</summary>
        public int PartyIndex { get; set; }

        private Button button;
        private PartyMemberData member;
        private LocalizedString localizedCombatSlot;

        private void Awake()
        {
            if (selectionHighlight != null)
                selectionHighlight.SetActive(false);
            if (pickedMarker != null)
                pickedMarker.SetActive(false);

            button = GetComponent<Button>();
            if (button == null)
                Debug.LogError($"[{nameof(PartySlot)}] A {nameof(Button)} component is required.", this);
            else
                button.onClick.AddListener(HandleClick);
        }

        private void OnDestroy()
        {
            if (button != null)
                button.onClick.RemoveListener(HandleClick);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            SetSelectionHighlight(true);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            SetSelectionHighlight(false);
        }

        public void OnSelect(BaseEventData eventData)
        {
            SetSelectionHighlight(true);
        }

        public void OnDeselect(BaseEventData eventData)
        {
            SetSelectionHighlight(false);
        }

        private void SetSelectionHighlight(bool active)
        {
            if (selectionHighlight != null)
                selectionHighlight.SetActive(active);
        }

        /// <summary>Shows or hides the "picked for swap" marker.</summary>
        public void SetPicked(bool picked)
        {
            if (pickedMarker != null)
                pickedMarker.SetActive(picked);
        }

        public void SetInteractable(bool interactable)
        {
            Button target = button != null ? button : GetComponent<Button>();
            if (target != null)
                target.interactable = interactable;
        }

        private void HandleClick()
        {
            if (member != null)
                Clicked?.Invoke(member, combatSlot);

            SlotClicked?.Invoke(this);
        }

        /// <summary>Populates this slot as one of the active party slots (left / mid / right).</summary>
        public void PopulateSlot(PartyMemberData member, COMBAT_SLOT slot)
        {
            if (!PopulateIdentityAndBars(member))
                return;

            IsBench = false;
        }

        /// <summary>Populates this slot as an empty combat slot (left / mid / right).</summary>
        public void PopulateEmptySlot(COMBAT_SLOT slot)
        {
            member = null;
            IsBench = false;

            if (nameLabel != null) nameLabel.text = string.Empty;
            if (portraitImage != null) portraitImage.enabled = false;
            if (HPBar != null) HPBar.fillAmount = 0f;
            if (SPBar != null) SPBar.fillAmount = 0f;
            if (emptyMarker != null) emptyMarker.SetActive(true);
        }

        /// <summary>Populates this slot as a bench slot: same info, no combat slot label.</summary>
        public void PopulateBenchSlot(PartyMemberData member)
        {
            if (!PopulateIdentityAndBars(member))
                return;

            IsBench = true;
        }

        private bool PopulateIdentityAndBars(PartyMemberData newMember)
        {
            if (newMember == null || newMember.definition == null)
            {
                Debug.LogError($"[{nameof(PartySlot)}] Cannot populate slot from a null member or definition.", this);
                return false;
            }

            member = newMember;
            UnitDefinitionSO definition = member.definition;
            int maxHP = Mathf.Max(0, definition.maxHP);
            int maxSP = Mathf.Max(0, definition.maxSP);
            int currentHP = member.currentHP < 0 ? maxHP : Mathf.Clamp(member.currentHP, 0, maxHP);
            int currentSP = member.currentSP < 0 ? maxSP : Mathf.Clamp(member.currentSP, 0, maxSP);

            if (emptyMarker != null)
                emptyMarker.SetActive(false);

            if (nameLabel != null)
                nameLabel.text = definition.unitName;

            if (portraitImage != null)
            {
                portraitImage.sprite = definition.partyPortrait;
                portraitImage.enabled = definition.partyPortrait != null;
            }

            if (HPBar != null)
                HPBar.fillAmount = maxHP > 0 ? currentHP / (float)maxHP : 0f;
            if (SPBar != null)
                SPBar.fillAmount = maxSP > 0 ? currentSP / (float)maxSP : 0f;

            return true;
        }

        public void SetCombatSlot(COMBAT_SLOT newSlot, out COMBAT_SLOT previousSlot)
        {
            previousSlot = combatSlot;
            combatSlot = newSlot;
        }
    }
}