using UnityEngine;
using UnityEngine.UI;
using Core.CombatSystem.Units;
using TMPro;
using DG.Tweening;

namespace Core.UI.Combat
{
    /// <summary>
    /// One dot of the turn-order timeline. Positioned and sized by CombatTimelineView (no
    /// LayoutGroup), which tweens it to the slot of its index. Owns its own tweens so a new
    /// reorder can cut them.
    /// </summary>
    [RequireComponent(typeof(CanvasGroup))]
    public class TimelineEntryView : MonoBehaviour
    {
        [Tooltip("The colored circle. Must stretch to fill the root.")]
        [SerializeField] private Image frame;
        [Tooltip("Unit portrait. Must stretch to fill the root.")]
        [SerializeField] private Image portrait;
        [Tooltip("Optional. Text does not scale with the dot, so leave empty for the arc layout.")]
        [SerializeField] private TMP_Text nameLabel;
        [Tooltip("Optional: shown only on the unit that is acting right now.")]
        [SerializeField] private GameObject currentMarker;

        [Header("--- Look ---")]
        [SerializeField] private Color allyColor = new(0.25f, 0.6f, 1f);
        [SerializeField] private Color enemyColor = new(1f, 0.35f, 0.3f);
        [Tooltip("Frame color of the unit acting now (the big dot).")]
        [SerializeField] private Color currentColor = new(0.5f, 0.07f, 0.25f);

        [Header("--- Long jumps ---")]
        [Tooltip("Moves longer than this (in canvas units) curve sideways. Use about 1.5x the distance between slots.")]
        [SerializeField] private float jumpDistance = 150f;
        [Tooltip("Sideways bulge as a fraction of the move length.")]
        [SerializeField, Range(0f, 0.5f)] private float jumpArc = 0.2f;

        private RectTransform rect;
        private CanvasGroup group;
        private Color frameTarget;

        /// <summary>The unit this row currently shows. Null while the row is free in the pool.</summary>
        public Unit Unit { get; private set; }
        public bool InUse { get; private set; }

        public float Alpha => group.alpha;

        private void Awake()
        {
            rect = (RectTransform)transform;
            group = GetComponent<CanvasGroup>();
        }

        public void Bind(Unit unit, bool isCurrent)
        {
            bool unitChanged = Unit != unit;

            Unit = unit;
            InUse = true;
            gameObject.SetActive(true);

            if (portrait != null)
            {
                portrait.sprite = unit.Portrait;
                portrait.enabled = unit.Portrait != null;
            }

            if (nameLabel != null)
                nameLabel.text = unit.Name;

            if (currentMarker != null)
                currentMarker.SetActive(isCurrent);

            // Size comes from the slot now, so scale stays at 1.
            transform.localScale = Vector3.one;

            frameTarget = isCurrent
                ? currentColor
                : unit.Team == UNIT_TEAM.Ally ? allyColor : enemyColor;

            // A row that keeps its unit blends to the new color inside MoveTo (no pop).
            // A row showing a different unit has nothing to blend from, so it snaps.
            if (frame != null && unitChanged)
                frame.color = frameTarget;
        }

        public bool NeedsMove(Vector2 pos, Vector2 size) =>
            (rect.anchoredPosition - pos).sqrMagnitude > 0.25f ||
            (rect.sizeDelta - size).sqrMagnitude > 0.25f ||
            (frame != null && frame.color != frameTarget);

        /// <summary>Instant: puts the row exactly on a slot, color included.</summary>
        public void SetPose(Vector2 pos, Vector2 size)
        {
            rect.anchoredPosition = pos;
            rect.sizeDelta = size;
            if (frame != null) frame.color = frameTarget;
        }

        public void SetAlpha(float alpha) => group.alpha = alpha;

        // One 0→1 tween drives position, size and color, so they always stay in sync. Plain
        // DOTween.To, so the DOTween UI module is not required. Tagged with this row (SetTarget)
        // so KillTweens() cuts exactly its own, and linked to its GameObject.
        public Tween MoveTo(Vector2 pos, Vector2 size, float duration, float delay = 0f)
        {
            Vector2 fromPos = rect.anchoredPosition;
            Vector2 fromSize = rect.sizeDelta;
            Color fromColor = frame != null ? frame.color : default;
            Color toColor = frameTarget;

            Vector2 delta = pos - fromPos;
            Vector2 bulge = delta.magnitude > jumpDistance
                ? new Vector2(-delta.y, delta.x) * jumpArc
                : Vector2.zero;

            return DOTween.To(() => 0f, t =>
                {
                    rect.anchoredPosition = Vector2.LerpUnclamped(fromPos, pos, t)
                                            + bulge * Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI);
                    rect.sizeDelta = Vector2.LerpUnclamped(fromSize, size, t);
                    if (frame != null)
                        frame.color = Color.LerpUnclamped(fromColor, toColor, t);
                }, 1f, duration)
                .SetDelay(delay)
                .SetEase(Ease.OutCubic)
                .SetTarget(this)
                .SetLink(gameObject);
        }

        public Tween FadeTo(float alpha, float duration, float delay = 0f) =>
            DOTween.To(() => group.alpha, a => group.alpha = a, alpha, duration)
                .SetDelay(delay)
                .SetTarget(this)
                .SetLink(gameObject);

        public void KillTweens() => DOTween.Kill(this);

        /// <summary>Back to the pool: cuts tweens and hides the row.</summary>
        public void Release()
        {
            KillTweens();
            Unit = null;
            InUse = false;
            gameObject.SetActive(false);
        }

        /// <summary>Marks the row as taken. Rebuild() acquires every missing row before binding any of
        /// them, so the pool has to know right away that this one is no longer free.</summary>
        public void Claim() => InUse = true;
    }
}