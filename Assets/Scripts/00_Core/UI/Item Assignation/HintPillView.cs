using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Core.UI
{
    /// <summary>Footer pill: key badge + action label. Build the look in the prefab.</summary>
    public class HintPillView : MonoBehaviour
    {
        [SerializeField] private InputKeyView key;
        [SerializeField] private TMP_Text label;

        public void Set(InputHint hint, InputGlyphLibrary library, List<Sprite> buffer)
        {
            key.Set(hint, library, buffer);
            label.text = hint.label;
        }
    }
}