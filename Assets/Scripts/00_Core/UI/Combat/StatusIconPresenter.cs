using System.Collections.Generic;
using UnityEngine;
using Core.CombatSystem.Units;
using Core.CombatSystem.StatusSystem;

namespace Core.UI.Combat
{
    /// <summary>
    /// Keeps a container of StatusIcon objects in sync with a Unit's statuses and indicators.
    /// Plain C# class (not a component) so both the world-space canvas and the screen-space
    /// bars can share the same logic without adding components to prefabs.
    /// </summary>
    public sealed class StatusIconPresenter
    {
        private readonly struct IconEntry
        {
            public readonly object key;
            public readonly Sprite sprite;
            public readonly int count;
            public readonly Color tint;

            public IconEntry(object key, Sprite sprite, int count, Color tint)
            {
                this.key = key;
                this.sprite = sprite;
                this.count = count;
                this.tint = tint;
            }
        }

        private readonly Transform container;
        private readonly GameObject prefab;
        private readonly List<StatusIcon> active;
        private readonly List<IconEntry> wanted = new();

        /// <param name="container">Parent of the spawned icons.</param>
        /// <param name="prefab">Icon prefab. Must have a StatusIcon on its root.</param>
        /// <param name="active">List that tracks the live icons (owned by the caller).</param>
        public StatusIconPresenter(Transform container, GameObject prefab, List<StatusIcon> active)
        {
            this.container = container;
            this.prefab = prefab;
            this.active = active;
        }

        /// <summary>Adds, updates and removes icons so they match the Unit's current state.</summary>
        public void Refresh(Unit unit)
        {
            if (container == null || prefab == null || unit == null) return;

            wanted.Clear();
            if (unit.Combat != null)
                foreach (StatusInstance s in unit.Combat.GetStatuses(unit))
                    wanted.Add(new IconEntry(s.definition, s.definition.icon, s.definition.GetDisplayCount(s), Color.white));
            foreach (IndicatorEntry e in unit.Indicators)
                wanted.Add(new IconEntry(e.definition, e.definition.icon, e.count, e.definition.tint));

            for (int i = active.Count - 1; i >= 0; i--)
            {
                StatusIcon icon = active[i];
                if (icon == null) { active.RemoveAt(i); continue; }

                if (!Wants(icon.Key))
                {
                    active.RemoveAt(i);
                    icon.Remove();
                }
            }

            foreach (IconEntry entry in wanted)
            {
                StatusIcon icon = Find(entry.key);
                if (icon != null) { icon.SetTurns(entry.count); continue; }

                GameObject go = Object.Instantiate(prefab, container);
                icon = go.GetComponent<StatusIcon>();
                icon.Show(entry.key, entry.sprite, entry.count, entry.tint);
                active.Add(icon);
            }
        }

        /// <summary>Destroys every icon at once. Used when a bar is rebound to another Unit.</summary>
        public void Clear()
        {
            foreach (StatusIcon icon in active)
                if (icon != null) Object.Destroy(icon.gameObject);
            active.Clear();
        }

        private StatusIcon Find(object key)
        {
            for (int i = 0; i < active.Count; i++)
                if (active[i].Key == key) return active[i];
            return null;
        }

        private bool Wants(object key)
        {
            for (int i = 0; i < wanted.Count; i++)
                if (wanted[i].key == key) return true;
            return false;
        }
    }
}