using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Core.UI.Beeper
{
    /// <summary>Mini panel of the Maps section: the icon guide. View only; Beeper decides the lines.</summary>
    public class MapLegendView : MonoBehaviour
    {
        public struct Line
        {
            public Sprite icon;
            public string name;
        }

        [Tooltip("Content of the list. Needs a VerticalLayoutGroup.")]
        [SerializeField] private RectTransform content;
        [SerializeField] private MapLegendRowView rowPrefab;
        [Tooltip("Optional. Scrolled back to the top every time the legend is shown.")]
        [SerializeField] private ScrollRect scroll;

        public void Show(IReadOnlyList<Line> lines)
        {
            // Detach first: Destroy is deferred and the old rows would still count in the layout.
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                Transform child = content.GetChild(i);
                child.SetParent(null, false);
                Destroy(child.gameObject);
            }

            foreach (Line line in lines)
                Instantiate(rowPrefab, content, false).Bind(line.icon, line.name);

            LayoutRebuilder.ForceRebuildLayoutImmediate(content);

            if (scroll != null)
            {
                Canvas.ForceUpdateCanvases();
                scroll.verticalNormalizedPosition = 1f;
            }
        }
    }
}