using TMPro;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.UI;

namespace Core.UI.Combat
{
    /// <summary>
    /// Ultimate button of one ally panel: name, SP cost, the key to hold, and a description that
    /// shows while the ultimate key is held. Pure view: CombatUIManager binds it each turn and
    /// drives the hold fill (HoldFill) through its existing hold-indicator code.
    /// </summary>
    public class UltimateButtonView : MonoBehaviour
    {
        [Header("--- Button ---")]
        [SerializeField] private TMP_Text nameLabel;
        [SerializeField] private TMP_Text costLabel;
        [Tooltip("Optional. Dimmed while the ultimate cannot be cast (not enough SP).")]
        [SerializeField] private CanvasGroup canvasGroup;
        [SerializeField, Range(0f, 1f)] private float unusableAlpha = 0.5f;

        [Header("--- Description ---")]
        [Tooltip("Inactive by default. Can be shared by the three ally panels.")]
        [SerializeField] private GameObject descriptionPanel;
        [Tooltip("The TMP text that receives the localized description.")]
        [SerializeField] private TMP_Text descriptionTMP;

        [Header("--- Hold ---")]
        [Tooltip("Image Type = Filled. Leave it INACTIVE: the hold code shows it while charging.")]
        [SerializeField] private Image holdFill;

        // The description currently being listened to. Kept so it can be unsubscribed later.
        private LocalizedString current;

        public Image HoldFill => holdFill;
        public bool IsUsable { get; private set; } = true;
        public bool IsSelected { get; private set; }

        public void Bind(string displayName, string cost, LocalizedString description, bool usable)
        {
            if (nameLabel != null) nameLabel.text = displayName;
            if (costLabel != null) costLabel.text = $"{cost} SP";
            SetDescription(description);

            SetUsable(usable);
            SetSelected(false);
        }

        private void SetDescription(LocalizedString description)
        {
            // Stop listening to the previous entry (it is a shared ScriptableObject reference).
            if (current != null)
                current.StringChanged -= OnDescriptionChanged;

            current = description;

            if (current != null && !current.IsEmpty)
            {
                // Fires once the string is loaded, and again whenever the locale changes.
                current.StringChanged += OnDescriptionChanged;
            }
            else if (descriptionTMP != null)
            {
                descriptionTMP.text = string.Empty;
            }
        }

        private void OnDescriptionChanged(string value)
        {
            if (descriptionTMP != null)
                descriptionTMP.text = value;
        }

        public void SetUsable(bool usable)
        {
            IsUsable = usable;
            if (canvasGroup != null)
                canvasGroup.alpha = usable ? 1f : unusableAlpha;
        }

        public void SetSelected(bool selected)
        {
            IsSelected = selected;

            if (descriptionPanel != null)
                descriptionPanel.SetActive(selected);

            if (!selected && holdFill != null)
            {
                holdFill.fillAmount = 0f;
                holdFill.gameObject.SetActive(false);
            }
        }

        private void OnDisable()
        {
            SetSelected(false);

            // A handler left on the shared LocalizedString would keep firing into destroyed UI.
            if (current != null)
            {
                current.StringChanged -= OnDescriptionChanged;
                current = null;
            }
        }

        /// <summary>Shows the description if hidden, hides it if shown.</summary>
        public void ToggleDescription()
        {
            SetSelected(!IsSelected);   
        }
    }
}