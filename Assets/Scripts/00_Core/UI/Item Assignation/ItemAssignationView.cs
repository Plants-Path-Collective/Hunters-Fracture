using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Core.CombatSystem.ItemSystem;

namespace Core.UI
{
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