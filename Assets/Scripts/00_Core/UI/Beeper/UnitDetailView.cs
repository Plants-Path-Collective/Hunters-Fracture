using System;
using Core.CombatSystem.Units;
using Core.CombatSystem.ItemSystem;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;
using UnityEngine.Localization;

namespace Core.UI.Beeper
{
    public class UnitDetailView : MonoBehaviour
    {
        // References
        [SerializeField] private ItemCatalog itemCatalog;

        [Header("--- Identity ---")]
        public TextMeshProUGUI nameText;
        public Image portraitImage;
        public TextMeshProUGUI tag1Text;
        public TextMeshProUGUI tag2Text;
        public TextMeshProUGUI tag3Text; 
        
        [Header("--- Combat Info ---")]
        public TextMeshProUGUI combatSlotText;
        public TextMeshProUGUI unitTypeText;

        [Header("--- Current resources (optional) ---")]
        public TextMeshProUGUI currentHPText;
        public TextMeshProUGUI currentSPText;

        [Header("--- Stats ---")]
        public TextMeshProUGUI HPText;
        public TextMeshProUGUI SPText;
        public TextMeshProUGUI SpeedText;
        public TextMeshProUGUI StrengthText;
        public TextMeshProUGUI MagicPowerText;
        public TextMeshProUGUI PDefText;
        public TextMeshProUGUI MDefText;

        [Header("--- Items Inventory ---")]
        public GameObject itemPrefab;
        public Transform inventoryContainer;

        private readonly List<GameObject> spawnedItemViews = new();
        private LocalizedString localizedTag1;
        private LocalizedString localizedTag2;
        private LocalizedString localizedTag3;
        private LocalizedString localizedCombatSlot;
        private LocalizedString localizedUnitType;

        public bool Bind(PartyMemberData member, COMBAT_SLOT? slot)
        {
            if (member == null || member.definition == null)
            {
                Debug.LogError($"[{nameof(UnitDetailView)}] Cannot inspect a null party member or definition.", this);
                return false;
            }

            if (!UnitStatsController.TryCalculateItemAdjustedStats(
                    member.definition, member.inventorySnapshot, itemCatalog, out UnitStatValues adjustedStats))
                return false;

            UnsubscribeLocalizedStrings();
            if (nameText != null) nameText.text = member.definition.unitName;
            if (portraitImage != null)
            {
                portraitImage.sprite = member.definition.partyPortrait;
                portraitImage.enabled = member.definition.partyPortrait != null;
            }
            SetLocalizedCombatInfo(member.definition, slot);

            UnitStatValues baseStats = UnitStatValues.From(member.definition);
            SetStat(HPText, baseStats.HP, adjustedStats.HP, true);
            SetStat(SPText, baseStats.SP, adjustedStats.SP, true);
            SetStat(SpeedText, baseStats.Speed, adjustedStats.Speed);
            SetStat(StrengthText, baseStats.Strength, adjustedStats.Strength);
            SetStat(MagicPowerText, baseStats.MagicPower, adjustedStats.MagicPower);
            SetStat(PDefText, baseStats.PhysicalDefense, adjustedStats.PhysicalDefense, percentage: true);
            SetStat(MDefText, baseStats.MagicalDefense, adjustedStats.MagicalDefense, percentage: true);

            SetResource(currentHPText, member.currentHP, adjustedStats.HP);
            SetResource(currentSPText, member.currentSP, adjustedStats.SP);

            PopulateInventory(member.inventorySnapshot);
            return true;
        }

        private static void SetResource(TextMeshProUGUI label, int current, float adjustedMax)
        {
            if (label == null) return;
            int max = Mathf.Max(0, Mathf.RoundToInt(adjustedMax));
            int value = current < 0 ? max : Mathf.Min(current, max);   // -1 = full
            label.text = $"{value} / {max}";
        }

        private void OnEnable()
        {
            SubscribeLocalizedStrings();
        }

        private void OnDisable()
        {
            UnsubscribeLocalizedStrings();
        }

        private void SetLocalizedCombatInfo(UnitDefinitionSO definition, COMBAT_SLOT? slot)
        {
            if (definition.localizedTag1 != null)
                localizedTag1 = definition.localizedTag1;
            else if (tag1Text != null)
            {
                tag1Text.text = definition.tag1;
            }

            if (definition.localizedTag2 != null)
                localizedTag2 = definition.localizedTag2;
            else if (tag2Text != null)
            {
                tag2Text.text = definition.tag2;
            }

            if (definition.localizedTag3 != null)
                localizedTag3 = definition.localizedTag3;
            else if (tag3Text != null)
            {
                tag3Text.text = definition.tag3;
            }

            string slotKey = slot.HasValue ? GetCombatSlotLocalizationKey(slot.Value) : "ui_units_bench";
            if (combatSlotText != null && slotKey != null)
                localizedCombatSlot = new LocalizedString("UI_Units", slotKey);
            else if (combatSlotText != null)
                combatSlotText.text = slot?.ToString() ?? "Bench";

            string unitTypeKey = GetUnitTypeLocalizationKey(definition.type);
            if (unitTypeText != null && unitTypeKey != null)
                localizedUnitType = new LocalizedString("UI_Units", unitTypeKey);
            else if (unitTypeText != null)
            {
                unitTypeText.text = definition.type.ToString();
            }

            SubscribeLocalizedStrings();
        }

        private void SubscribeLocalizedStrings()
        {
            UnsubscribeLocalizedStringEvents();
            if (localizedTag1 != null) localizedTag1.StringChanged += UpdateTag1Text;
            if (localizedTag2 != null) localizedTag2.StringChanged += UpdateTag2Text;
            if (localizedTag3 != null) localizedTag3.StringChanged += UpdateTag3Text;
            if (localizedCombatSlot != null) localizedCombatSlot.StringChanged += UpdateCombatSlotText;
            if (localizedUnitType != null) localizedUnitType.StringChanged += UpdateUnitTypeText;
        }

        private void UnsubscribeLocalizedStrings()
        {
            UnsubscribeLocalizedStringEvents();

            localizedTag1 = null;
            localizedTag2 = null;
            localizedTag3 = null;
            localizedCombatSlot = null;
            localizedUnitType = null;
        }

        private void UnsubscribeLocalizedStringEvents()
        {
            if (localizedTag1 != null) localizedTag1.StringChanged -= UpdateTag1Text;
            if (localizedTag2 != null) localizedTag2.StringChanged -= UpdateTag2Text;
            if (localizedTag3 != null) localizedTag3.StringChanged -= UpdateTag3Text;
            if (localizedCombatSlot != null) localizedCombatSlot.StringChanged -= UpdateCombatSlotText;
            if (localizedUnitType != null) localizedUnitType.StringChanged -= UpdateUnitTypeText;
        }

        private void UpdateTag1Text(string value)
        {
            if (tag1Text != null) tag1Text.text = value;
        }

        private void UpdateTag2Text(string value)
        {
            if (tag2Text != null) tag2Text.text = value;
        }

        private void UpdateTag3Text(string value)
        {
            if (tag3Text != null) tag3Text.text = value;
        }

        private void UpdateCombatSlotText(string value)
        {
            if (combatSlotText != null) combatSlotText.text = value;
        }

        private void UpdateUnitTypeText(string value)
        {
            if (unitTypeText != null) unitTypeText.text = value;
        }

        private static string GetCombatSlotLocalizationKey(COMBAT_SLOT slot)
        {
            return slot switch
            {
                COMBAT_SLOT.Left => "ui_units_left",
                COMBAT_SLOT.Mid => "ui_units_mid",
                COMBAT_SLOT.Right => "ui_units_right",
                _ => null
            };
        }

        private static string GetUnitTypeLocalizationKey(UNITY_TYPE type)
        {
            return type switch
            {
                UNITY_TYPE.Physical => "ui_units_physical",
                UNITY_TYPE.Magical => "ui_units_magical",
                _ => null
            };
        }

        private void PopulateInventory(ItemSnapshot snapshot)
        {
            ClearInventory();

            if (snapshot == null || snapshot.Count == 0)
                return;

            bool hasItems = false;
            foreach (KeyValuePair<int, int> entry in snapshot)
            {
                if (entry.Value <= 0) continue;
                hasItems = true;
                break;
            }

            if (!hasItems)
                return;

            if (inventoryContainer == null)
            {
                Debug.LogError($"[{nameof(UnitDetailView)}] Inventory container is not assigned.", this);
                return;
            }

            if (itemPrefab == null)
            {
                Debug.LogError($"[{nameof(UnitDetailView)}] Reward item prefab is not assigned.", this);
                return;
            }

            if (itemCatalog == null)
            {
                Debug.LogError($"[{nameof(UnitDetailView)}] Item catalog is not assigned.", this);
                return;
            }

            if (!itemPrefab.TryGetComponent(out RewardItemView prefabView))
            {
                Debug.LogError($"[{nameof(UnitDetailView)}] Reward item prefab must have a " +
                            $"{nameof(RewardItemView)} component on its root.", itemPrefab);
                return;
            }

            foreach (KeyValuePair<int, int> entry in snapshot)
            {
                if (entry.Value <= 0)
                    continue;

                ItemSO item = itemCatalog.GetById(entry.Key);
                if (item == null)
                    continue;

                RewardItemView itemView = Instantiate(prefabView, inventoryContainer, false);
                itemView.Bind(item, entry.Value);
                spawnedItemViews.Add(itemView.gameObject);
            }
        }

        private void ClearInventory()
        {
            foreach (GameObject itemView in spawnedItemViews)
            {
                if (itemView != null)
                    Destroy(itemView);
            }

            spawnedItemViews.Clear();
        }

        private static void SetStat(
            TextMeshProUGUI label,
            float baseValue,
            float adjustedValue,
            bool wholeNumber = false,
            bool percentage = false)
        {
            if (label == null) return;

            if (wholeNumber)
            {
                baseValue = Mathf.RoundToInt(baseValue);
                adjustedValue = Mathf.RoundToInt(adjustedValue);
            }

            if (percentage)
            {
                baseValue *= 100f;
                adjustedValue *= 100f;
            }

            float bonus = adjustedValue - baseValue;
            string bonusText = bonus >= 0f ? $"+{bonus:0.##}" : $"{bonus:0.##}";
            string suffix = percentage ? "%" : string.Empty;
            label.text = $"{baseValue:0.##}{suffix} ({bonusText}{suffix})";
        }
    }  
}