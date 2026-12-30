using UnityEngine;
using UnityEngine.UI;

namespace Core.UI.Beeper
{
    /// <summary>UI icon of one map marker. Positioned by MapViewer; holds no logic.</summary>
    public class MapMarkerView : MonoBehaviour
    {
        [SerializeField] private Image icon;

        public RectTransform Rect => (RectTransform)transform;

        public void Bind(Sprite sprite)
        {
            icon.sprite = sprite;
            icon.enabled = sprite != null;

            // Never blocks the mouse drag that rotates the map.
            icon.raycastTarget = false;
        }
    }
}