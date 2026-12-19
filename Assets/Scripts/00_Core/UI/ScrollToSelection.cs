using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Core.UI
{
    /// <summary>
    /// Keeps the selected child of a ScrollRect visible. Without it, moving the selection with a
    /// gamepad or the keyboard walks out of the viewport.
    /// </summary>
    [RequireComponent(typeof(ScrollRect))]
    public class ScrollToSelection : MonoBehaviour
    {
        [SerializeField, Min(0f)] private float padding = 8f;

        private ScrollRect _scroll;
        private GameObject _lastSelected;

        private void Awake() => _scroll = GetComponent<ScrollRect>();

        private void LateUpdate()
        {
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null) return;

            GameObject selected = eventSystem.currentSelectedGameObject;
            if (selected == _lastSelected) return;
            _lastSelected = selected;

            if (selected != null && _scroll.content != null && selected.transform.IsChildOf(_scroll.content))
                Reveal((RectTransform)selected.transform);
        }

        private void Reveal(RectTransform item)
        {
            RectTransform viewport = _scroll.viewport != null ? _scroll.viewport : (RectTransform)_scroll.transform;

            // The row may have just been created: make sure its position is up to date.
            LayoutRebuilder.ForceRebuildLayoutImmediate(_scroll.content);

            Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(viewport, item);
            Rect view = viewport.rect;

            float shift = 0f;
            if (bounds.min.y < view.yMin + padding) shift = view.yMin + padding - bounds.min.y;
            else if (bounds.max.y > view.yMax - padding) shift = view.yMax - padding - bounds.max.y;

            if (Mathf.Approximately(shift, 0f)) return;

            _scroll.StopMovement();
            _scroll.content.anchoredPosition += new Vector2(0f, shift);
        }
    }
}