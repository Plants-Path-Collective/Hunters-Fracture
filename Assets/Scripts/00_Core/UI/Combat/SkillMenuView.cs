using System.Collections.Generic;
using TMPro;
using UnityEngine;
using Core.CombatSystem;
using Core.CombatSystem.SkillSystem;
using Core.CombatSystem.Units;
using UnityEngine.Localization;

namespace Core.UI.Combat
{
    /// <summary>Skills list. Driven only by CombatInputHandler's menu events.</summary>
    public class SkillsMenuView : MonoBehaviour
    {
        [SerializeField] private CombatInputHandler inputHandler;
        [Tooltip("Root shown while the menu is open.")]
        [SerializeField] private GameObject panel;
        [Tooltip("Parent of the rows. Give it a VerticalLayoutGroup.")]
        [SerializeField] private RectTransform listRoot;
        [SerializeField] private GameObject slotPrefab;
        [Tooltip("Optional: description of the highlighted skill.")]
        [SerializeField] private TMP_Text descriptionLabel;

        private readonly List<SkillSlotView> rows = new();
        private IReadOnlyList<ActionSO> skills;
        private LocalizedString localizedDescription;

        private void OnEnable()
        {
            panel.SetActive(false);
            if (inputHandler == null) return;

            inputHandler.OnSkillsMenuOpened += Open;
            inputHandler.OnSkillsMenuIndexChanged += Select;
            inputHandler.OnSkillsMenuClosed += Close;
        }

        private void OnDisable()
        {
            UnsubscribeLocalizedDescription();
            if (inputHandler == null) return;

            inputHandler.OnSkillsMenuOpened -= Open;
            inputHandler.OnSkillsMenuIndexChanged -= Select;
            inputHandler.OnSkillsMenuClosed -= Close;
        }

        private void Open(Unit actor, IReadOnlyList<ActionSO> list, int selected)
        {
            skills = list;

            while (rows.Count < list.Count)
            {
                GameObject instance = Instantiate(slotPrefab, listRoot);
                SkillSlotView slotView = instance.GetComponent<SkillSlotView>();

                if (slotView == null)
                {
                    Debug.LogError($"{nameof(SkillsMenuView)} requires a {nameof(SkillSlotView)} component on the slot prefab.", this);
                    Destroy(instance);
                    break;
                }

                rows.Add(slotView);
            }

            for (int i = 0; i < rows.Count; i++)
            {
                bool used = i < list.Count;
                rows[i].gameObject.SetActive(used);
                if (used)
                {
                    int cost = actor.GetEffectiveSpCost(list[i]);
                    int furyCost = list[i].furyCost;
                    rows[i].Bind(
                        list[i],
                        cost,
                        furyCost,
                        affordable: actor.SP >= cost && actor.Fury >= furyCost);
                }
            }

            panel.SetActive(true);
            Select(selected);
        }

        private void Select(int index)
        {
            for (int i = 0; i < rows.Count; i++)
                rows[i].SetSelected(i == index);

            SetDescription(index);
        }

        private void SetDescription(int index)
        {
            UnsubscribeLocalizedDescription();

            if (descriptionLabel == null || skills == null || index < 0 || index >= skills.Count)
                return;

            ActionSO selectedSkill = skills[index];
            if (selectedSkill.localizedDescription != null)
            {
                localizedDescription = selectedSkill.localizedDescription;
                localizedDescription.StringChanged += UpdateDescription;
            }
            else
            {
                descriptionLabel.text = selectedSkill.description;
            }
        }

        private void UpdateDescription(string value)
        {
            if (descriptionLabel != null)
                descriptionLabel.text = value;
        }

        private void UnsubscribeLocalizedDescription()
        {
            if (localizedDescription != null)
                localizedDescription.StringChanged -= UpdateDescription;

            localizedDescription = null;
        }

        private void Close()
        {
            UnsubscribeLocalizedDescription();
            panel.SetActive(false);
        }
    }
}