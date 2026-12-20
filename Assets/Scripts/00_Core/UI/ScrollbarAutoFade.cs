using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Core.UI
{
    /// <summary>
    /// Put on a Scrollbar that is a child of a ScrollRect. It fades in while the content moves
    /// (wheel, drag, gamepad selection) or the pointer is over the bar, and fades out when idle.
    /// Uses unscaled time because the Beeper runs with the game paused.
    /// </summary>
    [RequireComponent(typeof(Scrollbar))]
    public class ScrollbarAutoFade : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        [SerializeField, Min(0f)] private float visibleSeconds = 1f;
        [SerializeField, Min(0.1f)] private float fadeSpeed = 6f;

        private ScrollRect _scroll;
        private CanvasGroup _group;
        private float _timer;
        private bool _hovering;

        private void Awake()
        {
            if (!TryGetComponent(out _group)) _group = gameObject.AddComponent<CanvasGroup>();
        }

        private void OnEnable()
        {
            _scroll = GetComponentInParent<ScrollRect>();
            if (_scroll != null) _scroll.onValueChanged.AddListener(OnScrolled);

            _group.alpha = 0f;
            _timer = 0f;
            _hovering = false;
        }

        private void OnDisable()
        {
            if (_scroll != null) _scroll.onValueChanged.RemoveListener(OnScrolled);
        }

        private void OnScrolled(Vector2 _) => _timer = visibleSeconds;

        public void OnPointerEnter(PointerEventData eventData) => _hovering = true;
        public void OnPointerExit(PointerEventData eventData) => _hovering = false;

        private void Update()
        {
            if (_hovering) _timer = visibleSeconds;

            float target = _timer > 0f ? 1f : 0f;
            _timer -= Time.unscaledDeltaTime;
            _group.alpha = Mathf.MoveTowards(_group.alpha, target, fadeSpeed * Time.unscaledDeltaTime);
        }
    }
}