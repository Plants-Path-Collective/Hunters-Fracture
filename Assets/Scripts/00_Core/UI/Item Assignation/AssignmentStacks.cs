using System.Collections.Generic;
using Core.CombatSystem.ItemSystem;

namespace Core.UI
{
    /// <summary>
    /// The items a slot shows on the stage, in display order. The controller (which item is being inspected)
    /// and the stage view (which floating object is drawn at that index) must agree on this order, so both
    /// get it from here.
    /// </summary>
    public static class AssignmentStacks
    {
        public static List<(ItemSO item, int quantity)> Visible(ItemAssignmentSession session, int slot)
        {
            var result = new List<(ItemSO item, int quantity)>();

            foreach ((ItemSO item, int quantity) in session.GetStacks(slot))
                if (item != null && quantity > 0) result.Add((item, quantity));

            return result;
        }
    }
}