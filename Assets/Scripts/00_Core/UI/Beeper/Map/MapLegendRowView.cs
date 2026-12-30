using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Core.UI.Beeper
{
    /// <summary>One legend line: the marker icon and its name.</summary>
    public class MapLegendRowView : MonoBehaviour
    {
        [SerializeField] private Image icon;
        [SerializeField] private TMP_Text label;

        public void Bind(Sprite sprite, string text)
        {
            icon.sprite = sprite;
            icon.enabled = sprite != null;
            label.text = text;
        }
    }
}