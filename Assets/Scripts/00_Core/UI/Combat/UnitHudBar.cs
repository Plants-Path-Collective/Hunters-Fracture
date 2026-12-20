using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Core.CombatSystem.Units;

namespace Core.UI.Combat
{
    /// <summary>
    /// Screen-space HP/SP bar bound to ONE Unit at a time. Used for the ally bars (one instance
    /// per ally, bound once) and for the enemy target bar (a single instance, rebound every time
    /// the cursor moves to another enemy). Event-driven: it only redraws when the Unit reports a change.
    /// </summary>
    public class UnitHudBar : MonoBehaviour
    {
        [Header("--- Identity ---")]
        [Tooltip("Optional.")]
        [SerializeField] private TMP_Text nameLabel;
        [Tooltip("Optional.")]
        [SerializeField] private Image portrait;

        [Header("--- Health ---")]
        [SerializeField] private Image hpFill;
        [Tooltip("Optional.")]
        [SerializeField] private TMP_Text hpText;

        [Header("--- Energy ---")]
        [Tooltip("Root of the whole SP bar. Hidden when the Unit has no SP (generic enemies).")]
        [SerializeField] private GameObject spRoot;
        [SerializeField] private Image spFill;
        [Tooltip("Optional.")]
        [SerializeField] private TMP_Text spText;

        [Header("--- Statuses ---")]
        [Tooltip("Optional. Leave empty for a bar without status icons.")]
        [SerializeField] private Transform statusesContainer;
        [SerializeField] private GameObject statusPrefab;

        [Header("--- Behaviour ---")]
        [SerializeField, Min(0f)] private float fillDuration = 0.25f;
        [Tooltip("Portrait color while the bound Unit is dead (dark gray by default).")]
        [SerializeField] private Color deadPortraitTint = new Color(0.25f, 0.25f, 0.25f, 1f);

        private readonly List<StatusIcon> activeStatuses = new();
        private StatusIconPresenter statuses;
        private Tween hpTween;
        private Tween spTween;
        private bool firstFillDone;
        private bool initialized;

        /// <summary>Unit currently shown, or null.</summary>
        public Unit Unit { get; private set; }

        /// <summary>Shows this Unit. Safe to call again with another Unit to rebind.</summary>
        public void Bind(Unit unit)
        {
            EnsureInitialized();

            if (unit == null)
            {
                Unbind();
                return;
            }

            if (Unit == unit)
            {
                gameObject.SetActive(true);
                return;
            }

            Detach();
            Unit = unit;
            firstFillDone = false; // first fill snaps instead of animating from the previous Unit's value

            unit.OnResourcesChanged += HandleResources;
            unit.OnStatusesChanged += HandleStatuses;
            unit.OnIndicatorsChanged += HandleStatuses;

            if (nameLabel != null) nameLabel.text = unit.Name;
            if (portrait != null)
            {
                portrait.sprite = unit.Portrait;
                portrait.enabled = unit.Portrait != null;
            }

            gameObject.SetActive(true);
            HandleResources(unit);
            HandleStatuses(unit);
        }

        /// <summary>Stops listening to the current Unit and hides the bar.</summary>
        public void Unbind()
        {
            Detach();
            gameObject.SetActive(false);
        }

        private void OnDestroy() => Detach();

        private void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;

            if (statusesContainer != null)
                statuses = new StatusIconPresenter(statusesContainer, statusPrefab, activeStatuses);
        }

        private void Detach()
        {
            if (Unit != null)
            {
                Unit.OnResourcesChanged -= HandleResources;
                Unit.OnStatusesChanged -= HandleStatuses;
                Unit.OnIndicatorsChanged -= HandleStatuses;
                Unit = null;
            }

            hpTween?.Kill();
            spTween?.Kill();
            statuses?.Clear();
        }

        private void HandleResources(Unit changed)
        {
            // Stats are not ready until the Unit has been initialized (MaxHP is 0 before that).
            if (Unit == null || Unit.StatsController == null || Unit.MaxHP <= 0) return;

            bool animate = firstFillDone;
            firstFillDone = true;

            if (portrait != null)
                portrait.color = Unit.IsAlive ? Color.white : deadPortraitTint;

            SetFill(hpFill, Unit.HP / (float)Unit.MaxHP, ref hpTween, animate);
            if (hpText != null) hpText.text = $"{Unit.HP}/{Unit.MaxHP}";

            bool hasSp = Unit.MaxSP > 0;
            if (spRoot != null) spRoot.SetActive(hasSp);

            if (hasSp)
            {
                SetFill(spFill, Unit.SP / (float)Unit.MaxSP, ref spTween, animate);
                if (spText != null) spText.text = $"{Unit.SP}/{Unit.MaxSP}";
            }
        }

        private void HandleStatuses(Unit changed)
        {
            if (statusesContainer != null)
                statuses?.Refresh(Unit);
        }            

        private void SetFill(Image fill, float target, ref Tween tween, bool animate)
        {
            if (fill == null) return;

            tween?.Kill();
            target = Mathf.Clamp01(target);

            if (!animate || fillDuration <= 0f)
            {
                fill.fillAmount = target;
                return;
            }

            tween = DOTween.To(() => fill.fillAmount, v => fill.fillAmount = v, target, fillDuration)
                .SetEase(Ease.OutQuad)
                .SetLink(gameObject);
        }
    }
}