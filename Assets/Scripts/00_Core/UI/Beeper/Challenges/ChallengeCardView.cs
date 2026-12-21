using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Core.UI.Beeper
{
    /// <summary>
    /// One challenge card of the Beeper grid: icon, name, progress bar with its count, and a medal once
    /// completed. It holds no challenge logic; <see cref="Beeper"/> decides what to show.
    /// </summary>
    public class ChallengeCardView : MonoBehaviour,
        ISelectHandler, IDeselectHandler, IPointerEnterHandler, IPointerExitHandler
    {
        public struct Data
        {
            public string name;
            public Sprite icon;
            public int current;
            public int target;
            public bool completed;
            /// <summary>False for a hidden challenge that is not completed: no progress is revealed.</summary>
            public bool showProgress;
        }

        [SerializeField] private Button button;
        [SerializeField] private TMP_Text nameText;
        [SerializeField] private Image icon;

        [Header("Progress")]
        [Tooltip("Bar and count. Hidden for locked challenges.")]
        [SerializeField] private GameObject progressRoot;
        [Tooltip("Image set to Filled > Horizontal.")]
        [SerializeField] private Image progressFill;
        [Tooltip("Shows 'current/target' when the target is above 1.")]
        [SerializeField] private TMP_Text progressText;

        [Header("Completed")]
        [Tooltip("Takes the place of the count when the challenge is completed.")]
        [SerializeField] private GameObject medal;

        [Header("Border")]
        [Tooltip("Image of the Border object. Its sprite should be white; the color is set here.")]
        [SerializeField] private Image border;
        [Tooltip("Fully transparent by default: only selected, completed and locked cards show a border.")]
        [SerializeField] private Color normalColor = new Color32(0x2D, 0x3A, 0x41, 0x00);
        [SerializeField] private Color selectedColor = new Color32(0x5F, 0xB3, 0xB3, 0xFF);
        [SerializeField] private Color completedColor = new Color32(0xA8, 0x92, 0x3F, 0xFF);
        [SerializeField] private Color completedSelectedColor = new Color32(0xD4, 0xB2, 0x4A, 0xFF);

        [SerializeField] private Color lockedColor = new Color32(0x5B, 0x62, 0x72, 0xFF);
        [SerializeField] private Color lockedSelectedColor = new Color32(0x8A, 0x8F, 0xA0, 0xFF);

        private bool _completed;
        private bool _locked;
        private bool _selected;
        private bool _hovered;

        // Selection comes from the gamepad, the keyboard or a click; hover from the mouse.
        public void OnSelect(BaseEventData eventData) { _selected = true; UpdateBorder(); }
        public void OnDeselect(BaseEventData eventData) { _selected = false; UpdateBorder(); }
        public void OnPointerEnter(PointerEventData eventData) { _hovered = true; UpdateBorder(); }
        public void OnPointerExit(PointerEventData eventData) { _hovered = false; UpdateBorder(); }

        private void OnDisable()
        {
            _selected = false;
            _hovered = false;
            UpdateBorder();
        }

        private void UpdateBorder()
        {
            if (border == null) return;

            bool highlighted = _selected || _hovered;
            if (_locked) border.color = highlighted ? lockedSelectedColor : lockedColor;
            else if (_completed) border.color = highlighted ? completedSelectedColor : completedColor;
            else border.color = highlighted ? selectedColor : normalColor;
        }

        public void SetOnClick(UnityAction onClick)
        {
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(onClick);
        }

        public void SetData(Data data)
        {
            nameText.text = data.name;

            _completed = data.completed;
            _locked = !data.showProgress; // hidden challenge that is not completed yet
            UpdateBorder();

            icon.sprite = data.icon;
            icon.enabled = data.icon != null;

            if (progressRoot != null) progressRoot.SetActive(data.showProgress);

            if (progressFill != null)
                progressFill.fillAmount = data.completed ? 1f
                    : data.target > 0 ? Mathf.Clamp01((float)data.current / data.target) : 0f;

            if (progressText != null)
            {
                bool showCount = !data.completed && data.target > 1;
                progressText.gameObject.SetActive(showCount);
                if (showCount) progressText.text = $"{data.current}/{data.target}";
            }

            if (medal != null) medal.SetActive(data.completed);
        }
    }
}