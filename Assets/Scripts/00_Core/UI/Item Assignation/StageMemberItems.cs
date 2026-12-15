using System.Collections.Generic;
using TMPro;
using UnityEngine;
using Core.CombatSystem.ItemSystem;

namespace Core.UI
{
    /// <summary>
    /// The items a character has equipped, floating next to them on the stage. They are always visible
    /// (small) so you can see who carries what at a glance, and scale up while the character is hovered.
    /// Also shows the item the player is carrying (a floating preview) while choosing a character.
    /// </summary>
    public class StageMemberItems : MonoBehaviour
    {
        [SerializeField] private FloatingItemView itemPrefab;
        [Tooltip("Bottom of the item circle. Place it beside or above the character.")]
        [SerializeField] private Transform itemsRoot;
        [Tooltip("Scene object (inactive is fine) placed where the carried item should float.")]
        [SerializeField] private FloatingItemView carriedPreview;
        [Tooltip("Optional 3D TextMeshPro with the character name, shown while hovered.")]
        [SerializeField] private TMP_Text nameLabel;

        [Header("--- Layout ---")]
        [Tooltip("Minimum distance between item centers. The circle grows with the item count.")]
        [SerializeField, Min(0.05f)] private float spacing = 0.62f;

        [Header("--- Scale ---")]
        [SerializeField] private float idleScale = 0.7f;
        [SerializeField] private float focusedScale = 1.25f;
        [Tooltip("Scale of the object being inspected.")]
        [SerializeField] private float inspectedScale = 1.7f;

        [Header("--- Gizmos (editor only) ---")]
        [SerializeField] private bool showGizmos = true;
        [Tooltip("Draw even when this object is not selected.")]
        [SerializeField] private bool gizmosAlways = true;
        [Tooltip("How many items to preview in the circle.")]
        [SerializeField, Range(0, 12)] private int previewCount = 12;
        [Tooltip("Approximate world size of one item (the sprite size at scale 1).")]
        [SerializeField] private float previewItemSize = 0.35f;

        private readonly List<FloatingItemView> items = new();
        private int used;
        private bool focused;
        private int inspectedIndex = -1;

        private void Awake()
        {
            if (carriedPreview != null) carriedPreview.gameObject.SetActive(false);
            if (nameLabel != null) nameLabel.gameObject.SetActive(false);
        }

        private void LateUpdate()
        {
            if (nameLabel == null || !focused) return;

            Camera cam = Camera.main;
            if (cam != null) nameLabel.transform.rotation = cam.transform.rotation;
        }

        public void SetName(string text)
        {
            if (nameLabel != null) nameLabel.text = text;
        }

        /// <summary>True while this character is the one being hovered.</summary>
        public void SetFocused(bool value)
        {
            focused = value;
            if (nameLabel != null) nameLabel.gameObject.SetActive(value);

            if (!value) inspectedIndex = -1;
            ApplyScales();
        }

        /// <summary>Enlarges one of this character's items while it is inspected (-1 = none).</summary>
        public void SetInspectedIndex(int index)
        {
            inspectedIndex = index;
            ApplyScales();
        }

        public void SetCarried(ItemSO item)
        {
            if (carriedPreview == null) return;

            carriedPreview.gameObject.SetActive(item != null);
            if (item == null) return;

            carriedPreview.Set(item, 1);
            carriedPreview.SetScale(focusedScale);
        }

        // Call BeginItems, then AddItem for every stack, then EndItems.
        public void BeginItems() => used = 0;

        public void AddItem(ItemSO item, int quantity, bool highlighted = true)
        {
            if (used >= items.Count) items.Add(Instantiate(itemPrefab, itemsRoot));

            FloatingItemView view = items[used++];
            view.gameObject.SetActive(true);
            view.Set(item, quantity, highlighted);
            view.SetScale(ScaleFor(used - 1), true);
        }

        public void EndItems()
        {
            for (int i = used; i < items.Count; i++)
                items[i].gameObject.SetActive(false);

            for (int i = 0; i < used; i++)
                items[i].SetBasePosition(LayoutPosition(i, used));
        }

        // Concentric rings, evenly spaced and starting at the top. Designed for up to 12 items
        // (3 inside, 9 outside). The circle rests on itemsRoot. Also used by the gizmos.
        private Vector3 LayoutPosition(int index, int total)
        {
            Vector3 center = Vector3.up * LayoutRadius(total);

            int inner = InnerCount(total);
            bool isInner = index < inner;

            int ringIndex = isInner ? index : index - inner;
            int ringCount = isInner ? inner : total - inner;
            float ringRadius = isInner ? RingRadius(inner) : OuterRadius(total);

            float angle = Mathf.PI * 0.5f - ringIndex * Mathf.PI * 2f / ringCount;

            return center + new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * ringRadius;
        }

        private static int InnerCount(int total) => total <= 4 ? 0 : total <= 8 ? 1 : 3;

        // Smallest radius that keeps 'count' items 'spacing' apart.
        private float RingRadius(int count) =>
            count <= 1 ? 0f : spacing / (2f * Mathf.Sin(Mathf.PI / count));

        private float OuterRadius(int total)
        {
            int inner = InnerCount(total);
            float needed = RingRadius(total - inner);
            return inner == 0 ? needed : Mathf.Max(needed, RingRadius(inner) + spacing);
        }

        private float LayoutRadius(int total) => OuterRadius(total) + spacing * 0.5f;

        private float CurrentScale => focused ? focusedScale : idleScale;

        private float ScaleFor(int index) => index == inspectedIndex ? inspectedScale : CurrentScale;

        private void ApplyScales()
        {
            for (int i = 0; i < used; i++) items[i].SetScale(ScaleFor(i));
        }

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            if (gizmosAlways) DrawLayoutGizmos();
        }

        private void OnDrawGizmosSelected()
        {
            if (!gizmosAlways) DrawLayoutGizmos();
        }

        // Preview of where the items will float. Cyan = idle size, faint box = size when hovered
        // (red if hovered items would overlap), yellow = the circle and its middle line.
        private void DrawLayoutGizmos()
        {
            if (!showGizmos) return;

            if (itemsRoot == null)
            {
                Gizmos.color = Color.red;
                Gizmos.DrawWireSphere(transform.position, 0.15f);
                UnityEditor.Handles.Label(transform.position + Vector3.up * 0.25f, "Items Root is not assigned");
                return;
            }

            if (itemsRoot == transform)
            {
                UnityEditor.Handles.Label(itemsRoot.position + Vector3.up * 0.25f, "Items Root is this same object");
            }
            else
            {
                // Line from this object to the transform the items are parented to.
                Gizmos.color = new Color(1f, 1f, 1f, 0.35f);
                Gizmos.DrawLine(transform.position, itemsRoot.position);
            }

            Matrix4x4 previous = Gizmos.matrix;
            Gizmos.matrix = itemsRoot.localToWorldMatrix;

            Gizmos.color = Color.white;
            Gizmos.DrawWireSphere(Vector3.zero, 0.05f);

            int count = Mathf.Max(previewCount, 0);
            if (count > 0)
            {
                float idleSize = previewItemSize * idleScale;
                float focusedSize = previewItemSize * focusedScale;

                for (int i = 0; i < count; i++)
                {
                    Vector3 position = LayoutPosition(i, count);

                    bool overlaps = false;
                    for (int j = 0; j < count && !overlaps; j++)
                    {
                        Vector3 delta = LayoutPosition(j, count) - position;
                        overlaps = j != i && Mathf.Abs(delta.x) < focusedSize && Mathf.Abs(delta.y) < focusedSize;
                    }

                    Gizmos.color = new Color(0.3f, 0.9f, 1f, 0.95f);
                    Gizmos.DrawWireCube(position, new Vector3(idleSize, idleSize, 0.02f));

                    Gizmos.color = overlaps ? new Color(1f, 0.35f, 0.3f, 0.8f) : new Color(0.3f, 0.9f, 1f, 0.3f);
                    Gizmos.DrawWireCube(position, new Vector3(focusedSize, focusedSize, 0.02f));
                }

                float r = LayoutRadius(count);
                Vector3 center = Vector3.up * r;
                Gizmos.color = new Color(1f, 0.9f, 0.2f, 0.9f);
                Gizmos.DrawLine(Vector3.zero, center * 2f);

                const int segments = 48;
                Vector3 last = center + Vector3.right * r;
                for (int i = 1; i <= segments; i++)
                {
                    float angle = i / (float)segments * Mathf.PI * 2f;
                    Vector3 next = center + new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * r;
                    Gizmos.DrawLine(last, next);
                    last = next;
                }
            }

            Gizmos.matrix = previous;

            if (carriedPreview != null)
            {
                Gizmos.color = new Color(1f, 0.4f, 0.9f, 0.9f);
                Gizmos.DrawWireSphere(carriedPreview.transform.position, previewItemSize * focusedScale * 0.5f);
            }

            if (nameLabel != null)
            {
                Gizmos.color = new Color(0.4f, 1f, 0.5f, 0.9f);
                Gizmos.DrawWireCube(nameLabel.transform.position, Vector3.one * 0.15f);
            }
        }
#endif
    }
}