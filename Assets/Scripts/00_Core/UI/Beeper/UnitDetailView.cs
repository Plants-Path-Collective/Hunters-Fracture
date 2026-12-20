using System.Collections.Generic;
using Core.UI;
using Core.CombatSystem.Units;
using Core.CombatSystem.ItemSystem;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.Localization;

namespace Core.UI.Beeper
{
    /// <summary>
    /// Stat sheet of one unit, with each stat shown next to its modifier (e.g. "30 (+5)").
    /// Two sources:
    /// <list type="bullet">
    /// <item><see cref="Bind(PartyMemberData, COMBAT_SLOT?)"/> — outside combat (Beeper). The modifier
    /// is what the unit's items add on top of its base stats.</item>
    /// <item><see cref="Bind(Unit, IReadOnlyDictionary{int, int})"/> — during combat. The modifier is
    /// everything active right now (items, statuses, form, guard) on top of the base stats.</item>
    /// </list>
    /// </summary>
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
        [Tooltip("Optional. Only filled when binding a combat Unit (Ally / Enemy).")]
        public TextMeshProUGUI teamText;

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

        [Header("--- Modifier display ---")]
        [Tooltip("Combat only. On: shows the current value then the modifier, e.g. '25 (-5)'. " +
                 "Off: shows the base value then the modifier, e.g. '30 (-5)' (Beeper style).")]
        [SerializeField] private bool combatShowsCurrentValue = true;
        [Tooltip("Tints '+x' and '-x' (Beeper and combat).")]
        [SerializeField] private bool colorizeModifiers = true;
        [SerializeField] private Color bonusColor = new(0.45f, 0.85f, 0.45f);
        [SerializeField] private Color penaltyColor = new(0.9f, 0.4f, 0.4f);

        private readonly List<GameObject> spawnedItemViews = new();
        private LocalizedString localizedTag1;
        private LocalizedString localizedTag2;
        private LocalizedString localizedTag3;
        private LocalizedString localizedCombatSlot;
        private LocalizedString localizedUnitType;

        #region Bind: party member (Beeper)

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
            SetPortrait(member.definition.partyPortrait);

            string slotKey = slot.HasValue ? GetCombatSlotLocalizationKey(slot.Value) : "ui_units_bench";
            string slotFallback = slot?.ToString() ?? "Bench";
            SetLocalizedCombatInfo(member.definition, slotKey, slotFallback, member.definition.type);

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

        #endregion

        #region Bind: combat unit

        /// <summary>
        /// Shows a combat unit with its CURRENT stats. Modifiers are measured against the base stats of
        /// its definition, so statuses, forms and active items all show up. A defending unit's
        /// guard bonus shows up in the defense lines.
        /// </summary>
        /// <param name="unit">Unit to show.</param>
        /// <param name="items">Optional item quantities (item id → count) to list. Null hides the list.</param>
        public bool Bind(Unit unit, IReadOnlyDictionary<int, int> items = null)
        {
            if (unit == null || unit.Definition == null)
            {
                Debug.LogError($"[{nameof(UnitDetailView)}] Cannot inspect a null unit or definition.", this);
                return false;
            }

            UnitDefinitionSO definition = unit.Definition;

            UnsubscribeLocalizedStrings();
            if (nameText != null) nameText.text = unit.Name;
            SetPortrait(unit.Portrait != null ? unit.Portrait : definition.partyPortrait);
            if (teamText != null) teamText.text = unit.Team.ToString();

            // Units without a slot (debug-only path) simply show no slot label.
            string slotKey = unit.Slot.HasValue ? GetCombatSlotLocalizationKey(unit.Slot.Value) : null;
            SetLocalizedCombatInfo(definition, slotKey, unit.Slot?.ToString() ?? string.Empty, unit.UnitType);

            bool total = combatShowsCurrentValue;
            UnitStatValues baseStats = UnitStatValues.From(definition);
            SetStat(HPText, baseStats.HP, unit.MaxHP, true, showCurrentValue: total);
            SetStat(SPText, baseStats.SP, unit.MaxSP, true, showCurrentValue: total);
            SetStat(SpeedText, baseStats.Speed, unit.Speed, showCurrentValue: total);
            SetStat(StrengthText, baseStats.Strength, unit.Strength, showCurrentValue: total);
            SetStat(MagicPowerText, baseStats.MagicPower, unit.MagicPower, showCurrentValue: total);
            SetStat(PDefText, baseStats.PhysicalDefense, unit.EffectivePhysicalDefense,
                percentage: true, showCurrentValue: total);
            SetStat(MDefText, baseStats.MagicalDefense, unit.EffectiveMagicalDefense,
                percentage: true, showCurrentValue: total);

            SetResource(currentHPText, unit.HP, unit.MaxHP);
            SetResource(currentSPText, unit.SP, unit.MaxSP);

            PopulateInventory(items);
            return true;
        }

        #endregion

        private void SetPortrait(Sprite portrait)
        {
            if (portraitImage == null) return;

            portraitImage.sprite = portrait;
            portraitImage.enabled = portrait != null;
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

        private void SetLocalizedCombatInfo(
            UnitDefinitionSO definition, string slotKey, string slotFallback, UNITY_TYPE type)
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

            if (combatSlotText != null && slotKey != null)
                localizedCombatSlot = new LocalizedString("UI_Units", slotKey);
            else if (combatSlotText != null)
                combatSlotText.text = slotFallback;

            string unitTypeKey = GetUnitTypeLocalizationKey(type);
            if (unitTypeText != null && unitTypeKey != null)
                localizedUnitType = new LocalizedString("UI_Units", unitTypeKey);
            else if (unitTypeText != null)
            {
                unitTypeText.text = type.ToString();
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

        private void PopulateInventory(IReadOnlyDictionary<int, int> snapshot)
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

            if (!itemPrefab.TryGetComponent(out ItemStackView prefabView))
            {
                Debug.LogError($"[{nameof(UnitDetailView)}] Item prefab must have a " +
                            $"{nameof(ItemStackView)} component on its root.", itemPrefab);
                return;
            }

            foreach (KeyValuePair<int, int> entry in snapshot)
            {
                if (entry.Value <= 0)
                    continue;

                ItemSO item = itemCatalog.GetById(entry.Key);
                if (item == null)
                    continue;

                ItemStackView itemView = Instantiate(prefabView, inventoryContainer, false);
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

        /// <summary>
        /// Writes "value (modifier)". The modifier is adjusted − base. By default the value is the base
        /// stat; with <paramref name="showCurrentValue"/> it is the adjusted (current) stat.
        /// </summary>
        private void SetStat(
            TextMeshProUGUI label,
            float baseValue,
            float adjustedValue,
            bool wholeNumber = false,
            bool percentage = false,
            bool showCurrentValue = false)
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

            string modifier = $"{bonusText}{suffix}";
            if (colorizeModifiers && Mathf.Abs(bonus) >= 0.005f)
            {
                Color color = bonus > 0f ? bonusColor : penaltyColor;
                modifier = $"<color=#{ColorUtility.ToHtmlStringRGB(color)}>{modifier}</color>";
            }

            float shown = showCurrentValue ? adjustedValue : baseValue;
            label.text = $"{shown:0.##}{suffix} ({modifier})";
        }
    }  
}