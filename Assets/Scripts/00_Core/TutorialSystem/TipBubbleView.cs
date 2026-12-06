using System;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Core.TutorialSystem
{
    /// <summary>
    /// Single screen-space bubble that fades in, waits and fades out. Lives on a persistent overlay canvas
    /// so it works in every scene. Never blocks input and ignores <c>Time.timeScale</c>.
    /// </summary>
    [RequireComponent(typeof(CanvasGroup))]
    public class TipBubbleView : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("Group used for fading. Taken from this object when empty.")]
        [SerializeField] private CanvasGroup group;
        [SerializeField] private TMP_Text label;
        [Tooltip("Optional. Hidden when the tip has no icon.")]
        [SerializeField] private Image iconImage;

        [Header("Timing")]
        [SerializeField, Min(0f)] private float fadeInDuration = 0.25f;
        [SerializeField, Min(0f)] private float fadeOutDuration = 0.35f;

        private Sequence sequence;
        private TutorialTipSO shownTip;
        private Action onHidden;

        /// <summary>True while a tip is on screen (including fades).</summary>
        public bool IsShowing => shownTip != null;

        private void Awake()
        {
            if (group == null) group = GetComponent<CanvasGroup>();

            group.alpha = 0f;
            group.interactable = false;
            group.blocksRaycasts = false;
        }

        /// <summary>Displays a tip. The callback runs once when the bubble is gone, however it ended.</summary>
        public void Show(TutorialTipSO tip, Action hiddenCallback)
        {
            if (IsShowing) HideNow();

            if (tip == null || tip.text == null || tip.text.IsEmpty)
            {
                Debug.LogWarning($"[TipBubbleView] Tip '{(tip != null ? tip.name : "null")}' has no localized text.", tip);
                hiddenCallback?.Invoke();
                return;
            }

            shownTip = tip;
            onHidden = hiddenCallback;

            if (iconImage != null)
            {
                iconImage.sprite = tip.icon;
                iconImage.gameObject.SetActive(tip.icon != null);
            }

            label.text = string.Empty;
            tip.text.StringChanged += OnTextChanged; // Fires once loaded and again on locale change.

            group.alpha = 0f;
            sequence = DOTween.Sequence().SetUpdate(true).SetLink(gameObject);
            sequence.Append(group.DOFade(1f, fadeInDuration));
            sequence.AppendInterval(tip.duration);
            sequence.Append(group.DOFade(0f, fadeOutDuration));
            sequence.OnComplete(Finish);
        }

        /// <summary>Hides the bubble immediately and runs the pending callback.</summary>
        public void HideNow()
        {
            if (!IsShowing) return;

            Teardown();
            group.alpha = 0f;
            Finish();
        }

        private void OnTextChanged(string value) => label.text = value;

        private void Finish()
        {
            Teardown();
            shownTip = null;

            var callback = onHidden;
            onHidden = null;
            callback?.Invoke();
        }

        private void Teardown()
        {
            if (sequence != null && sequence.IsActive()) sequence.Kill();
            sequence = null;

            if (shownTip != null && shownTip.text != null)
                shownTip.text.StringChanged -= OnTextChanged;
        }

        private void OnDestroy() => Teardown();
    }
}