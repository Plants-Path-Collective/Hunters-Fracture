using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Core.CombatSystem.Units;

namespace Core.UI.Combat
{
    /// <summary>
    /// World-space status icons that live on the Unit prefab and bind themselves to the Unit above
    /// them in the hierarchy. HP/SP bars are no longer drawn here: they live in the screen-space
    /// UnitHudBar managed by CombatUIManager. Lives on the world-space Canvas object itself.
    /// </summary>
    [RequireComponent(typeof(Canvas))]
    public class UnitBarsView : MonoBehaviour
    {
        // Field names are kept on purpose so the existing prefab assignments survive.
        [Header("--- Statuses ---")]
        public GridLayoutGroup statusesContainer;
        [SerializeField] private GameObject statusPrefab;
        public List<StatusIcon> activeStatuses = new List<StatusIcon>();

        [Header("--- Behaviour ---")]
        [Tooltip("Keeps the icons parallel to the screen, whatever the Unit's rotation.")]
        [SerializeField] private bool faceCamera = true;
        [SerializeField] private bool hideWhenDead = true;

        private Unit unit;
        private Canvas canvas;
        private StatusIconPresenter statuses;

        private void Awake()
        {
            canvas = GetComponent<Canvas>();
            statuses = new StatusIconPresenter(
                statusesContainer != null ? statusesContainer.transform : null, statusPrefab, activeStatuses);
        }

        private void OnEnable()
        {
            unit = GetComponentInParent<Unit>();
            if (unit == null)
            {
                Debug.LogError($"[{nameof(UnitBarsView)}] No Unit found in the parents of '{name}'.");
                return;
            }

            // Subscribe only. Reading stats here is not safe yet: Unit.Awake may not have run.
            unit.OnResourcesChanged += RefreshVisibility;
            unit.OnStatusesChanged += RefreshStatuses;
            unit.OnIndicatorsChanged += RefreshStatuses;
        }

        private void Start()
        {
            if (unit == null) return;

            RefreshVisibility(unit);
            RefreshStatuses(unit);
        }

        private void OnDisable()
        {
            if (unit == null) return;

            unit.OnResourcesChanged -= RefreshVisibility;
            unit.OnStatusesChanged -= RefreshStatuses;
            unit.OnIndicatorsChanged -= RefreshStatuses;
        }

        private void LateUpdate()
        {
            if (!faceCamera) return;

            Camera cam = Camera.main;
            if (cam != null) transform.rotation = cam.transform.rotation;
        }

        // Only HP matters here (a dead Unit hides its canvas); the event also fires on SP changes, which is harmless.
        private void RefreshVisibility(Unit changed)
        {
            canvas.enabled = unit.IsAlive || !hideWhenDead;
        }

        private void RefreshStatuses(Unit changed) => statuses.Refresh(unit);
    }
}