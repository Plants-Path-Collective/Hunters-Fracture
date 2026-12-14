using TMPro;
using UnityEngine;
using Core.CombatSystem.ItemSystem;

namespace Core.UI
{
    /// <summary>
    /// An item shown as a billboarded sprite that bobs in place and scales smoothly (same idea as the shop items).
    /// Prefab: root with this component, a SpriteRenderer (use an UNLIT sprite material so stage lights
    /// don't darken it) and an optional 3D TextMeshPro child for the "xN" quantity.
    /// Everything runs on unscaled time because the game is frozen while the stage is open.
    /// </summary>
    public class FloatingItemView : MonoBehaviour
    {
        [SerializeField] private SpriteRenderer icon;
        [Tooltip("Optional 3D TextMeshPro, shown only when the quantity is above 1.")]
        [SerializeField] private TMP_Text quantityLabel;

        [Header("--- Float ---")]
        [SerializeField] private float bobHeight = 0.06f;
        [SerializeField] private float bobSpeed = 1.5f;
        [SerializeField] private float scaleSpeed = 10f;
        [SerializeField] private bool billboard = true;

        [Header("--- Dimming ---")]
        [Tooltip("Opacity of items that can't be picked right now.")]
        [SerializeField, Range(0f, 1f)] private float dimmedAlpha = 0.3f;

        private Vector3 baseLocalScale;
        private Vector3 basePosition;
        private float targetScale = 1f;
        private float currentScale = 1f;
        private float phase;

        private void Awake()
        {
            baseLocalScale = transform.localScale;
            basePosition = transform.localPosition;
            phase = Random.value * Mathf.PI * 2f; // so neighbours don't bob in sync
        }

        private void Update()
        {
            currentScale = Mathf.Lerp(currentScale, targetScale, 1f - Mathf.Exp(-scaleSpeed * Time.unscaledDeltaTime));
            transform.localScale = baseLocalScale * currentScale;

            float bob = Mathf.Sin(Time.unscaledTime * bobSpeed + phase) * bobHeight;
            transform.localPosition = basePosition + Vector3.up * bob;
        }

        private void LateUpdate()
        {
            if (!billboard) return;

            Camera cam = Camera.main;
            if (cam != null) transform.rotation = cam.transform.rotation;
        }

        public void Set(ItemSO item, int quantity, bool highlighted = true)
        {
            icon.sprite = item.itemIcon;

            // Set every time: views are pooled and reused for other items.
            float alpha = highlighted ? 1f : dimmedAlpha;
            Color color = icon.color;
            color.a = alpha;
            icon.color = color;
            if (quantityLabel != null) quantityLabel.alpha = alpha;

            if (quantityLabel == null) return;

            bool showQuantity = quantity > 1;
            quantityLabel.gameObject.SetActive(showQuantity);
            if (showQuantity) quantityLabel.text = $"x{quantity}";
        }

        /// <summary>Resting position (local) the item bobs around.</summary>
        public void SetBasePosition(Vector3 localPosition)
        {
            basePosition = localPosition;
            transform.localPosition = localPosition;
        }

        /// <summary>Scale multiplier on the prefab's own scale; 'instant' skips the smoothing.</summary>
        public void SetScale(float scale, bool instant = false)
        {
            targetScale = scale;
            if (instant) currentScale = scale;
        }
    }
}