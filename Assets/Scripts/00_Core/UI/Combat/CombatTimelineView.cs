using System.Collections.Generic;
using UnityEngine;
using Core.CombatSystem;
using Core.CombatSystem.Units;
using DG.Tweening;

namespace Core.UI.Combat
{
    /// <summary>
    /// Arc turn-order timeline. Slot 0 is the unit acting now, the next slots are the queue in
    /// order. Listens to CombatController only; nothing there knows this class exists.
    /// Rebuilds once per frame at most, after every event of that frame has fired, so the
    /// transient states inside EndTurn() (reinsert, pop, next turn) are never drawn.
    /// </summary>
    /// <remarks>
    /// One rule drives every reorder: each row tweens to the pose (position + size) of the slot
    /// of its index. Rows stay attached to their Unit, so Advance/Delay/Swap/InsertAfter look like
    /// dots sliding. Two cases fade instead of sliding: a unit that just finished its turn (fades
    /// at slot 0, reappears at the back) and units entering or leaving the list (inserted turn,
    /// revive, death, or pushed past the last slot).
    /// </remarks>
    public class CombatTimelineView : MonoBehaviour
    {
        [SerializeField] private CombatController combat;
        [Tooltip("Parent of the slots and the rows. It must NOT have a LayoutGroup " +
                 "or ContentSizeFitter (they would fight the tweens).")]
        [SerializeField] private RectTransform container;
        [Tooltip("Root must use center anchors and pivot (0.5, 0.5), same as the slots.")]
        [SerializeField] private TimelineEntryView entryPrefab;
        [Tooltip("Slot 0 = unit acting now (big). Each slot's position and size define the layout.")]
        [SerializeField] private RectTransform[] slots;

        [Header("--- Animation ---")]
        [SerializeField, Min(0f)] private float fadeOutDuration = 0.15f;
        [SerializeField, Min(0f)] private float slideDuration = 0.25f;
        [SerializeField, Min(0f)] private float fadeInDuration = 0.15f;

        private readonly List<TimelineEntryView> entries = new();
        private readonly List<Unit> order = new();
        private Unit previousTop;

        private bool dirty;
        private bool combatActive;

        private void Awake()
        {
            if (combat == null || container == null || entryPrefab == null ||
                slots == null || slots.Length == 0)
            {
                Debug.LogError($"[{nameof(CombatTimelineView)}] Assign CombatController, container, " +
                               "entry prefab and at least one slot in the Inspector.");
                enabled = false;
            }
        }

        private void OnEnable()
        {
            if (combat == null) return;

            combat.OnCombatStart += OnCombatStart;
            combat.OnTurnStart += OnUnitEvent;
            combat.OnTimelineChanged += OnTimelineChanged;
            combat.OnUnitKilled += OnUnitEvent;
            combat.OnUnitRevived += OnUnitEvent;
            combat.OnCombatEnd += OnCombatEnd;

            // In case this view was enabled after the combat already started.
            combatActive = combat.IsCombatActive;
            dirty = combatActive;
        }

        private void OnDisable()
        {
            foreach (TimelineEntryView entry in entries)
                entry.KillTweens();

            if (combat == null) return;

            combat.OnCombatStart -= OnCombatStart;
            combat.OnTurnStart -= OnUnitEvent;
            combat.OnTimelineChanged -= OnTimelineChanged;
            combat.OnUnitKilled -= OnUnitEvent;
            combat.OnUnitRevived -= OnUnitEvent;
            combat.OnCombatEnd -= OnCombatEnd;
        }

        private void OnCombatStart(IReadOnlyList<Unit> roster)
        {
            combatActive = true;
            dirty = true;
        }

        private void OnUnitEvent(Unit unit) => dirty = true;

        private void OnTimelineChanged(Unit unit, TIMELINE_OPERATION operation, int delta) => dirty = true;

        private void OnCombatEnd(COMBAT_OUTCOME outcome)
        {
            combatActive = false;
            dirty = false;
            previousTop = null;

            foreach (TimelineEntryView entry in entries)
                entry.Release();
        }

        private void LateUpdate()
        {
            if (!dirty || !combatActive) return;

            dirty = false;
            Rebuild();
        }

        private void BuildOrder()
        {
            order.Clear();

            // The acting unit is out of the queue while it acts, so it is listed first.
            Unit current = combat.CurrentActor;
            if (current != null && current.IsAlive)
                order.Add(current);

            // Only as many units as there are slots. Anything past the last slot is treated
            // like a unit that left the list (fades out) and fades back in when it returns.
            foreach (Unit unit in combat.UpcomingTurns)
            {
                if (order.Count >= slots.Length) break;
                order.Add(unit);
            }
        }

        private void Rebuild()
        {
            BuildOrder();

            // 1) Match each listed unit with the row that already shows it. Rows left over belong
            //    to units that are no longer listed (dead, or past the last slot).
            List<TimelineEntryView> leftovers = entries.FindAll(e => e.InUse);
            bool firstBuild = leftovers.Count == 0;

            var rows = new TimelineEntryView[order.Count];
            var isNew = new bool[order.Count];

            for (int i = 0; i < order.Count; i++)
            {
                int found = leftovers.FindIndex(e => e.Unit == order[i]);
                if (found < 0) continue;

                rows[i] = leftovers[found];
                leftovers.RemoveAt(found);
            }

            for (int i = 0; i < order.Count; i++)
            {
                if (rows[i] != null) continue;

                rows[i] = AcquireEntry();
                isNew[i] = true;
            }

            // 2) The unit that was acting and is no longer on top just finished its turn.
            int wrappedIndex = previousTop != null ? order.IndexOf(previousTop) : -1;
            bool wrapped = wrappedIndex > 0 && !isNew[wrappedIndex];

            // Slides wait for a fade-out in progress, so the order is: fade out → slide.
            float slideDelay = wrapped || leftovers.Count > 0 ? fadeOutDuration : 0f;

            // 3) Every row goes to the pose (position + size) of the slot of its index.
            Unit current = combat.CurrentActor;

            for (int i = 0; i < rows.Length; i++)
            {
                TimelineEntryView row = rows[i];
                Vector2 targetPos = slots[i].anchoredPosition;
                Vector2 targetSize = slots[i].sizeDelta;

                row.KillTweens();
                row.Bind(order[i], isCurrent: i == 0 && order[i] == current);

                if (isNew[i])
                {
                    // Entering the list (combat start, inserted turn, revive).
                    row.SetPose(targetPos, targetSize);
                    row.SetAlpha(firstBuild ? 1f : 0f);
                    if (!firstBuild)
                        row.FadeTo(1f, fadeInDuration, slideDelay);
                }
                else if (wrapped && i == wrappedIndex)
                {
                    // Finished its turn: fades out where it is, then reappears at the back.
                    row.FadeTo(0f, fadeOutDuration).OnComplete(() =>
                    {
                        row.SetPose(targetPos, targetSize);
                        row.FadeTo(1f, fadeInDuration);
                    });
                }
                else if (row.Alpha < 0.99f)
                {
                    // A previous fade was cut short: don't slide a half-transparent row.
                    row.SetPose(targetPos, targetSize);
                    row.FadeTo(1f, fadeInDuration);
                }
                else if (row.NeedsMove(targetPos, targetSize))
                {
                    row.MoveTo(targetPos, targetSize, slideDuration, slideDelay);
                }
            }

            // Lower slot = drawn on top, regardless of which row was created first.
            for (int i = rows.Length - 1; i >= 0; i--)
                rows[i].transform.SetAsLastSibling();

            // 4) Units that left the list fade where they stand, then return to the pool.
            foreach (TimelineEntryView gone in leftovers)
            {
                gone.KillTweens();
                gone.FadeTo(0f, fadeOutDuration).OnComplete(gone.Release);
            }

            previousTop = order.Count > 0 ? order[0] : null;
        }

        private TimelineEntryView AcquireEntry()
        {
            TimelineEntryView entry = entries.Find(e => !e.InUse);

            if (entry == null)
            {
                entry = Instantiate(entryPrefab, container);
                entries.Add(entry);
            }

            // Taken right away: Bind() runs later, and the next call must not get the same row.
            entry.Claim();
            return entry;
        }
    }
}