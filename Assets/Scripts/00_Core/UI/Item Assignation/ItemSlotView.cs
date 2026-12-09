using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Core.CombatSystem.ItemSystem;

namespace Core.UI
{
    /// <summary>Small item icon with an "xN" counter, used inside the party cards.</summary>
    public class ItemSlotView : MonoBehaviour
    {
        [SerializeField] private Image icon;
        [SerializeField] private TMP_Text quantityLabel;

        public void Set(ItemSO item, int quantity)
        {
            icon.sprite = item.itemIcon;
            icon.preserveAspect = true;

            bool showQuantity = quantity > 1;
            quantityLabel.gameObject.SetActive(showQuantity);
            if (showQuantity) quantityLabel.text = $"×{quantity}";
        }
    }
}