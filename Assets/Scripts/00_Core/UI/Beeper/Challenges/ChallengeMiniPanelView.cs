using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Core.UI.Beeper
{
    /// <summary>Mini panel of a challenge: name, description and rewards. View only.</summary>
    public class ChallengeMiniPanelView : MonoBehaviour
    {
        [SerializeField] private TMP_Text title;
        [SerializeField] private Image icon;
        [SerializeField] private TMP_Text description;

        [Header("Rewards")]
        [Tooltip("Heading + text. Hidden when there is nothing to show.")]
        [SerializeField] private GameObject rewardsRoot;
        [SerializeField] private TMP_Text rewardsText;

        [Header("Scroll (optional)")]
        [Tooltip("Content of the scroll, rebuilt after the text changes.")]
        [SerializeField] private RectTransform content;
        [SerializeField] private ScrollRect scroll;

        public void Show(string challengeName, string challengeDescription, Sprite challengeIcon,
            IReadOnlyList<string> rewards)
        {
            title.text = challengeName;
            description.text = challengeDescription;

            if (icon != null)
            {
                icon.sprite = challengeIcon;
                icon.enabled = challengeIcon != null;
            }

            bool hasRewards = rewards != null && rewards.Count > 0;
            if (rewardsRoot != null) rewardsRoot.SetActive(hasRewards);
            if (hasRewards && rewardsText != null) rewardsText.text = string.Join("\n", rewards);

            if (content != null) LayoutRebuilder.ForceRebuildLayoutImmediate(content);

            if (scroll != null)
            {
                Canvas.ForceUpdateCanvases();
                scroll.verticalNormalizedPosition = 1f;
            }
        }
    }
}