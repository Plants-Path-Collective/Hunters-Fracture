using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Core.UI.Beeper
{
    /// <summary>
    /// View of the quest mini panel: a title and one line per step. It holds no quest logic;
    /// <see cref="Beeper"/> decides which steps to show.
    /// </summary>
    public class QuestMiniPanelView : MonoBehaviour
    {
        public struct StepLine
        {
            public string text;
            public bool done;
        }

        [SerializeField] private TMP_Text title;
        [SerializeField] private Transform stepsContainer;
        [Tooltip("Row prefab: dash + wrapping text. See QuestStepRowView.")]
        [SerializeField] private QuestStepRowView stepPrefab;
        [Tooltip("Optional. Scrolled back to the top every time a quest is shown.")]
        [SerializeField] private ScrollRect scroll;
        [SerializeField, Range(0f, 1f)] private float doneAlpha = 0.5f;

        public void Show(string questTitle, IReadOnlyList<StepLine> steps)
        {
            if (title != null) title.text = questTitle;

            // Detach first: Destroy is deferred and the old lines would still count in the layout.
            for (int i = stepsContainer.childCount - 1; i >= 0; i--)
            {
                Transform child = stepsContainer.GetChild(i);
                child.SetParent(null, false);
                Destroy(child.gameObject);
            }

            foreach (StepLine step in steps)
            {
                Instantiate(stepPrefab, stepsContainer, false).Bind(step.text, step.done, doneAlpha);
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)stepsContainer);

            if (scroll != null)
            {
                Canvas.ForceUpdateCanvases();
                scroll.verticalNormalizedPosition = 1f;
            }
        }
    }
}