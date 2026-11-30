using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Core.CombatSystem.Units;

namespace Core.CombatSystem
{
    /// <summary>
    /// Owns the combat turn order: an ordered list of Unit, index 0 = next to act. Pure
    /// positioning — no damage, no actions, no AI. CombatController consumes this (Pop/Reinsert
    /// around its own turn loop); this class never runs a turn itself.
    /// </summary>
    public class TimelineController : MonoBehaviour
    {
        private List<Unit> queue = new();

        // Units that Delay pushed "past" the acting unit. The actor is out of the queue while it acts
        // and is reinserted when its turn closes, so it must go in front of these.
        private readonly List<Unit> behindActor = new();

        /// <summary>Read-only view for UI/CombatLog. Never mutate through this.</summary>
        public IReadOnlyList<Unit> Queue => queue;

        /// <summary>
        /// Fired by every operation below. unit is null for Initialize/Clear (whole-queue
        /// events); delta carries the N for Advance/Delay, otherwise 0.
        /// </summary>
        public event Action<Unit, TIMELINE_OPERATION, int> OnTimelineChanged;

        // ── Setup ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Sorts by Speed descending, then applies advantage: every unit on advantageTeam goes
        /// before every unit on the other team. Called once, when combat starts.
        /// </summary>
        public void Initialize(IEnumerable<Unit> units, UNIT_TEAM advantageTeam)
        {
            behindActor.Clear();
            List<Unit> sorted = units.OrderByDescending(u => u.Speed).ToList();

            queue = sorted.Where(u => u.Team == advantageTeam)
                .Concat(sorted.Where(u => u.Team != advantageTeam))
                .ToList();

            RaiseChanged(null, TIMELINE_OPERATION.Initialize, 0);
        }

        // ── Core cycle ────────────────────────────────────────────────────────

        /// <summary>Removes and returns index 0 — the unit whose turn it is.</summary>
        public Unit Pop()
        {
            if (queue.Count == 0) return null;

            Unit unit = queue[0];
            queue.RemoveAt(0);
            behindActor.Clear();
            RaiseChanged(unit, TIMELINE_OPERATION.Pop, 0);
            return unit;
        }

        /// <summary>Appends to the end. With endOfTurn, the actor goes in front of any unit that was
        /// delayed past it during its turn.</summary>
        public void Reinsert(Unit unit, bool endOfTurn = false)
        {
            int at = queue.Count;

            if (endOfTurn)
            {
                int firstBehind = queue.FindIndex(u => behindActor.Contains(u));
                if (firstBehind >= 0) at = firstBehind;
                behindActor.Clear();
            }

            queue.Insert(at, unit);
            RaiseChanged(unit, TIMELINE_OPERATION.Reinsert, 0);
        }

        // ── Manipulation ──────────────────────────────────────────────────────

        public void Advance(Unit unit, int n)
        {
            int index = queue.IndexOf(unit);
            if (index < 0) return;

            int target = Mathf.Max(0, index - n);
            if (target == index) return;

            Reposition(index, target, unit);
            RaiseChanged(unit, TIMELINE_OPERATION.Advance, n);
        }

        public void Delay(Unit unit, int n, bool actorPending = false)
        {
            int index = queue.IndexOf(unit);
            if (index < 0) return;

            int last = queue.Count - 1;
            int target = Mathf.Min(last, index + n);

            // Counting past the last queued unit lands on the pending actor's slot.
            bool pastActor = actorPending && index + n > last;
            bool newlyBehind = pastActor && !behindActor.Contains(unit);

            if (target == index && !newlyBehind) return; // nothing changes

            if (target != index) Reposition(index, target, unit);
            if (newlyBehind) behindActor.Add(unit);
            RaiseChanged(unit, TIMELINE_OPERATION.Delay, n);
        }

        public void MoveToFront(Unit unit)
        {
            int index = queue.IndexOf(unit);
            if (index <= 0) return; // not found, or already there

            Reposition(index, 0, unit);
            RaiseChanged(unit, TIMELINE_OPERATION.MoveToFront, 0);
        }

        public void MoveToBack(Unit unit)
        {
            int index = queue.IndexOf(unit);
            if (index < 0 || index == queue.Count - 1) return;

            Reposition(index, queue.Count - 1, unit);
            RaiseChanged(unit, TIMELINE_OPERATION.MoveToBack, 0);
        }

        public void Swap(Unit a, Unit b)
        {
            if (a == null || b == null) return;
            if (!a.IsAlive || !b.IsAlive) return; // swap involving a dead unit is ignored

            int ia = queue.IndexOf(a);
            int ib = queue.IndexOf(b);
            if (ia < 0 || ib < 0) return;

            (queue[ia], queue[ib]) = (queue[ib], queue[ia]);
            RaiseChanged(a, TIMELINE_OPERATION.Swap, 0);
        }

        public void InsertAfter(Unit unit, Unit after)
        {
            if (unit == null || after == null || unit == after) return;

            int currentIndex = queue.IndexOf(unit);
            if (currentIndex >= 0)
                queue.RemoveAt(currentIndex);

            int afterIndex = queue.IndexOf(after);
            queue.Insert(afterIndex < 0 ? queue.Count : afterIndex + 1, unit);

            RaiseChanged(unit, TIMELINE_OPERATION.InsertAfter, 0);
        }

        /// <summary>
        /// Inserts at the front. No-op (returns false) if unit is already queued — that's what
        /// "no encadenar" means here: a unit with an extra turn already pending (or one that's
        /// simply already waiting its normal turn) can't be granted a second one right now.
        /// </summary>
        public bool GrantExtraTurn(Unit unit)
        {
            if (unit == null || queue.Contains(unit)) return false;

            queue.Insert(0, unit);
            RaiseChanged(unit, TIMELINE_OPERATION.GrantExtraTurn, 0);
            return true;
        }

        // ── Death & flee ──────────────────────────────────────────────────────

        /// <summary>Removes every occurrence of unit (including a pending extra-turn duplicate).</summary>
        public void Remove(Unit unit)
        {
            int removed = queue.RemoveAll(u => u == unit);
            if (removed > 0)
                RaiseChanged(unit, TIMELINE_OPERATION.Remove, removed);
        }

        /// <summary>Empties the queue entirely — successful flee.</summary>
        public void Clear()
        {
            behindActor.Clear();
            queue.Clear();
            RaiseChanged(null, TIMELINE_OPERATION.Clear, 0);
        }

        // ── Internals ─────────────────────────────────────────────────────────

        private void Reposition(int fromIndex, int toIndex, Unit unit)
        {
            behindActor.Remove(unit); 
            queue.RemoveAt(fromIndex);
            queue.Insert(toIndex, unit);
        }

        private void RaiseChanged(Unit unit, TIMELINE_OPERATION operation, int delta)
        {
            OnTimelineChanged?.Invoke(unit, operation, delta);
        }
    }
}