using System.Collections.Generic;
using Core.Audio;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Localization;

namespace Core.UI.Hints
{
    /// <summary>
    /// Stacked contextual hints. Lives on the persistent GameManager canvas.
    /// Priority 10 is drawn on top, 1 at the bottom.
    /// </summary>
    public class InputHintHUD : MonoBehaviour
    {
        public static InputHintHUD Instance { get; private set; }

        [SerializeField] private InputHintView rowPrefab;
        [SerializeField] private RectTransform container;
        [SerializeField] private LocalizedString defaultLabel;

        private class Entry
        {
            public Object Owner;
            public InputAction Action;
            public int Priority;
            public InputHintView View;
            public bool Announced;
            public bool Blocked;
        }

        private readonly List<Entry> _entries = new();

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        // Keeps device detection running even when no row exists.
        private void OnEnable() => InputEvent.RegisterListener();
        private void OnDisable() => InputEvent.UnregisterListener();

        /// <summary>Adds or updates the hint for this owner and action. Safe to call every frame.</summary>
        public void Show(Object owner, InputAction action, LocalizedString label, int priority,
            InputGlyphs glyphs = null, bool isHold = false, float holdProgress = 0f,
            bool isBlocked = false)
        {
            if (owner == null || action == null) return;

            priority = Mathf.Clamp(priority, 1, 10);
            Entry entry = _entries.Find(e => e.Owner == owner && e.Action == action);

            if (entry == null)
            {
                entry = new Entry
                {
                    Owner = owner,
                    Action = action,
                    Priority = priority,
                    View = Instantiate(rowPrefab, container)
                };
                entry.View.gameObject.SetActive(action.enabled);
                Insert(entry);
            }
            else if (entry.Priority != priority)
            {
                _entries.Remove(entry);
                entry.Priority = priority;
                Insert(entry);
            }

            entry.View.Bind(label == null || label.IsEmpty ? defaultLabel : label, glyphs);
            entry.View.SetHold(isHold, holdProgress);
            entry.View.SetBlocked(isBlocked);
            entry.Blocked = isBlocked;
        }

        /// <summary>Removes every hint of this owner.</summary>
        public void Hide(Object owner)
        {
            for (int i = _entries.Count - 1; i >= 0; i--)
                if (ReferenceEquals(_entries[i].Owner, owner)) RemoveAt(i);
        }

        private void LateUpdate()
        {
            bool playSound = false;

            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                Entry entry = _entries[i];
                if (entry.Owner == null) { RemoveAt(i); continue; } // destroyed, e.g. scene change

                // Hidden while its action map is disabled (dialogue, menus...).
                bool visible = entry.Action.enabled;
                entry.View.gameObject.SetActive(visible);

                // The sound means "you can do this now", so blocked hints stay silent.
                if (visible && !entry.Blocked && !entry.Announced)
                {
                    entry.Announced = true;
                    playSound = true;
                }
            }

            if (playSound && AudioManager.Instance != null && FMODEvents.Instance != null
                && !FMODEvents.Instance.InputHintAppear.IsNull)
                AudioManager.Instance.PlayOneShotNoPos(FMODEvents.Instance.InputHintAppear);
        }

        // Equal priorities keep their arrival order.
        private void Insert(Entry entry)
        {
            int index = _entries.FindIndex(e => e.Priority < entry.Priority);
            _entries.Insert(index < 0 ? _entries.Count : index, entry);

            for (int i = 0; i < _entries.Count; i++)
                _entries[i].View.transform.SetSiblingIndex(i);
        }

        private void RemoveAt(int index)
        {
            if (_entries[index].View != null) Destroy(_entries[index].View.gameObject);
            _entries.RemoveAt(index);
        }
    }
}