using TMPro;
using UnityEngine;

namespace Core.UI.Beeper
{
    /// <summary>One step line: a fixed "-" on the left and the wrapping text beside it.</summary>
    public class QuestStepRowView : MonoBehaviour
    {
        [SerializeField] private TMP_Text text;
        [Tooltip("Fades the whole row (dash included). Added at runtime if missing.")]
        [SerializeField] private CanvasGroup group;

        public void Bind(string value, bool done, float doneAlpha)
        {
            text.text = value;

            if (!done) return;

            text.fontStyle |= FontStyles.Strikethrough;
            if (group == null && !TryGetComponent(out group))
                group = gameObject.AddComponent<CanvasGroup>();
            group.alpha = doneAlpha;
        }
    }
}