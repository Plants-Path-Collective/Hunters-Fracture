using UnityEngine;

namespace Core.Shop
{
    /// <summary>
    /// One article on display in the 3D shop: a billboarded sprite that bobs gently,
    /// grows when the cursor is on it and dims when sold out / unaffordable.
    /// Uses unscaled time so it keeps animating while the game clock is paused.
    /// </summary>
    public class ShopDisplaySlot : MonoBehaviour
    {
        [Tooltip("Child object holding the sprite (it is the one that bobs).")]
        [SerializeField] private SpriteRenderer spriteRenderer;

        [Header("Motion")]
        [SerializeField] private float bobAmplitude = 0.06f;
        [SerializeField] private float bobSpeed = 2f;
        [SerializeField] private float selectedScale = 1.25f;
        [SerializeField] private float scaleSharpness = 12f;

        [Header("Tints")]
        [SerializeField] private Color normalColor = Color.white;
        [SerializeField] private Color unaffordableColor = new(0.65f, 0.65f, 0.65f, 1f);
        [SerializeField] private Color soldOutColor = new(0.3f, 0.3f, 0.3f, 0.6f);

        private Transform view;
        private Vector3 baseScale = Vector3.one; // the scale authored on the prefab root
        private Vector3 spriteBasePos;
        private float phase;
        private float currentScale = 1f;
        private bool selected;

        public ShopEntry Entry { get; private set; }

        private void Awake() => baseScale = transform.localScale;

        public void Setup(ShopEntry entry, Transform viewTransform)
        {
            Entry = entry;
            view = viewTransform;

            spriteRenderer.sprite = entry.Product.Icon;
            spriteBasePos = spriteRenderer.transform.localPosition;
            phase = Random.value * Mathf.PI * 2f;

            selected = false;
            currentScale = 1f;
            transform.localScale = baseScale;
            SetAvailability(soldOut: false, affordable: true);
        }

        public void SetSelected(bool value) => selected = value;

        public void SetAvailability(bool soldOut, bool affordable)
        {
            spriteRenderer.color = soldOut ? soldOutColor : affordable ? normalColor : unaffordableColor;
        }

        private void LateUpdate()
        {
            if (view != null) transform.rotation = view.rotation; // billboard

            float bob = Mathf.Sin(Time.unscaledTime * bobSpeed + phase) * bobAmplitude * (selected ? 1.5f : 1f);
            spriteRenderer.transform.localPosition = spriteBasePos + Vector3.up * bob;

            float target = selected ? selectedScale : 1f;
            currentScale = Mathf.Lerp(currentScale, target, 1f - Mathf.Exp(-scaleSharpness * Time.unscaledDeltaTime));
            transform.localScale = baseScale * currentScale;
        }
    }
}