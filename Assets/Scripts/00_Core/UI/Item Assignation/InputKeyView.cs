using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Core.UI
{
    /// <summary>
    /// Shows the control for an <see cref="InputHint"/>: glyph sprite(s) for the current device,
    /// or the text badge when the glyph library has nothing for that control.
    /// Layout: glyphContainer (HorizontalLayoutGroup, child control OFF) holding a disabled template Image,
    /// plus a textBadge object with a TMP label.
    /// </summary>
    [RequireComponent(typeof(CanvasGroup))]
    public class InputKeyView : MonoBehaviour
    {
        [Header("Glyphs")]
        [SerializeField] private RectTransform glyphContainer;
        [Tooltip("Disabled Image child of glyphContainer, cloned for every glyph.")]
        [SerializeField] private Image glyphTemplate;
        [SerializeField] private float glyphSize = 24f;

        [Header("Text fallback")]
        [SerializeField] private GameObject textBadge;
        [SerializeField] private TMP_Text textLabel;

        private readonly List<Image> glyphs = new();
        private CanvasGroup group;

        private CanvasGroup Group => group != null ? group : (group = GetComponent<CanvasGroup>());

        /// <summary>Hidden keeps the layout space (alpha 0), like visibility:hidden did in UI Toolkit.</summary>
        public void SetVisible(bool visible) => Group.alpha = visible ? 1f : 0f;

        public void Set(InputHint hint, InputGlyphLibrary library, List<Sprite> buffer)
        {
            InputGlyphs.Resolve(hint.action, InputEvent.CurrentInputType, library, buffer, hint.horizontal);
            bool useGlyphs = buffer.Count > 0;

            glyphContainer.gameObject.SetActive(useGlyphs);
            textBadge.SetActive(!useGlyphs);

            for (int i = 0; i < buffer.Count; i++)
            {
                Image image = GetGlyph(i);
                image.sprite = buffer[i];
                image.gameObject.SetActive(true);
            }

            for (int i = buffer.Count; i < glyphs.Count; i++)
                glyphs[i].gameObject.SetActive(false);

            if (!useGlyphs) textLabel.text = hint.key;
        }

        private Image GetGlyph(int index)
        {
            while (glyphs.Count <= index)
            {
                Image image = Instantiate(glyphTemplate, glyphContainer);
                image.raycastTarget = false;
                image.preserveAspect = true;
                image.rectTransform.sizeDelta = new Vector2(glyphSize, glyphSize);
                glyphs.Add(image);
            }

            return glyphs[index];
        }
    }
}