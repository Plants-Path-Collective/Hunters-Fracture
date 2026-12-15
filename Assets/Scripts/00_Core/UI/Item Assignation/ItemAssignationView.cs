using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Core.CombatSystem.ItemSystem;

namespace Core.UI
{
    /// <summary>One input hint shown as a pill: the key/button text plus what it does.</summary>
    public sealed class InputHint
    {
        /// <summary>Text fallback, used when there is no glyph sprite for the control.</summary>
        public string key;
        public string label;

        /// <summary>False when the action does nothing right now.</summary>
        public bool enabled = true;

        /// <summary>Legacy: party slot this hint assigns to (0..2), or -1 for a regular footer hint.</summary>
        public int slot = -1;

        /// <summary>True for a Vector2 action used left/right (shows the left/right glyphs, not up/down).</summary>
        public bool horizontal;

        /// <summary>Action this hint represents; the view resolves its glyph for the current device.</summary>
        public InputAction action;
    }

    /// <summary>Which row the player is controlling.</summary>
    public enum AssignFocus
    {
        /// <summary>Choosing an item in the unassigned row.</summary>
        Items,
        /// <summary>Carrying the selected item and choosing which character gets it.</summary>
        Characters,
        /// <summary>Browsing the party without carrying anything (up from the item row).</summary>
        Inspect,
        /// <summary>Browsing the objects of the hovered character (up again from Inspect).</summary>
        InspectItems
    }

    /// <summary>
    /// Contract between the assignment controller and any visual implementation (UI Toolkit, uGUI, 3D stage...).
    /// A view only draws what the session says; it never reads input or changes the session.
    /// </summary>
    public abstract class ItemAssignationView : MonoBehaviour
    {
        public abstract void Show();
        public abstract void Hide();

        /// <summary>Redraws everything from the session state.</summary>
        public abstract void Render(ItemAssignmentSession session);

        /// <summary>Redraws the input hint pills.</summary>
        public abstract void SetHints(IReadOnlyList<InputHint> hints);

        /// <summary>Confirm-hold progress, 0..1. 0 hides the indicator.</summary>
        public abstract void SetHoldProgress(float normalized);

        /// <summary>
        /// Which row has focus. 'slot' is the hovered party slot while focus is Characters, otherwise -1.
        /// Optional: 2D views can ignore it.
        /// </summary>
        public virtual void SetFocus(AssignFocus focus, int slot) { }

        /// <summary>
        /// The object being inspected while focus is InspectItems: its position among the hovered character's
        /// visible items and the item itself. (-1, null) in every other focus. Optional: 2D views can ignore it.
        /// </summary>
        public virtual void SetInspected(int index, ItemSO item) { }
    }
}