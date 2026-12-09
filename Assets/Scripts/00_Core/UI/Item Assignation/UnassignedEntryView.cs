using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;
using Core.CombatSystem.ItemSystem;

namespace Core.UI
{
    /// <summary>
    /// One icon-only entry of the item bar. The selected entry scales up with a DOTween.
    /// The item's name is not shown here: the HUD's description panel shows it for the selected item.
    /// Set the entry root's pivot to (0.5, 0.5) so it grows from its center.
    /// </summary>
    public class UnassignedEntryView : MonoBehaviour
    {
        [SerializeField] private Image icon;

        [Header("--- Selection animation ---")]
        [SerializeField] private float selectedScale = 1.25f;
        [SerializeField] private float duration = 0.15f;
        [SerializeField] private Ease ease = Ease.OutBack;

        private Tween scaleTween;
        private Vector3 baseScale = Vector3.one;
        private bool hasState;
        private bool lastSelected;

        public RectTransform Rect => (RectTransform)transform;

        private void Awake()
        {
            baseScale = transform.localScale;
        }

        private void OnDisable()
        {
            scaleTween?.Kill();
            scaleTween = null;
        }

        /// <param name="animate">False snaps to the final scale (use it when the entry was just shown).</param>
        public void Set(ItemSO item, bool selected, bool animate = true)
        {
            icon.sprite = item.itemIcon;
            icon.preserveAspect = true;

            // Same state as before and already animating/settled: nothing to do.
            if (hasState && animate && selected == lastSelected) return;

            animate &= hasState && isActiveAndEnabled;
            hasState = true;
            lastSelected = selected;


            Vector3 target = baseScale * (selected ? selectedScale : 1f);

            scaleTween?.Kill();
            if (animate)
            {
                // Unscaled: the game is frozen while the assignment is open.
                scaleTween = transform.DOScale(target, duration).SetEase(ease).SetUpdate(true);
            }
            else
            {
                transform.localScale = target;
            }
        }
    }
}