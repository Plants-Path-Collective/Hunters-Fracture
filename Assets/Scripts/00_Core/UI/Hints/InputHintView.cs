using TMPro;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.UI;

namespace Core.UI.Hints
{
    /// <summary>One row of the hint stack: label on the left, input icon on the right.</summary>
    public class InputHintView : MonoBehaviour
    {
        [SerializeField] private TMP_Text label;
        [SerializeField] private InputEvent glyph;

        [Header("Hold feedback")]
        [SerializeField] private GameObject holdRoot;
        [SerializeField] private Image holdFill;

        private const float BlockedAlpha = 0.25f;

        private LocalizedString _text;
        private CanvasGroup _group;

        public void Bind(LocalizedString text, InputGlyphs glyphs)
        {
            if (glyphs != null) glyph.SetSprites(glyphs);

            if (ReferenceEquals(_text, text)) return;

            Unbind();
            _text = text;

            if (_text == null || _text.IsEmpty) label.text = string.Empty;
            else _text.StringChanged += SetText; // also fires on locale change
        }

        public void SetHold(bool isHoldAction, float progress)
        {
            holdRoot.SetActive(isHoldAction);
            holdFill.fillAmount = Mathf.Clamp01(progress);
        }

        public void SetBlocked(bool blocked)
        {
            // Added at runtime if missing, so the existing prefab needs no changes.
            if (_group == null && !TryGetComponent(out _group))
                _group = gameObject.AddComponent<CanvasGroup>();

            _group.alpha = blocked ? BlockedAlpha : 1f;
            holdFill.gameObject.SetActive(!blocked);
        }

        private void SetText(string value) => label.text = value;

        private void Unbind()
        {
            if (_text != null && !_text.IsEmpty) _text.StringChanged -= SetText;
        }

        private void OnDestroy() => Unbind();
    }
}