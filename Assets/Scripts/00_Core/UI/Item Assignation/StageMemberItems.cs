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
        [Tooltip("Bottom-center of the item grid. Place it beside or above the character; the grid grows upward.")]
        [SerializeField] private Transform itemsRoot;
        [Tooltip("Scene object (inactive is fine) placed where the carried item should float.")]
        [SerializeField] private FloatingItemView carriedPreview;
        [Tooltip("Optional 3D TextMeshPro with the character name, shown while hovered.")]
        [SerializeField] private TMP_Text nameLabel;

        [Header("--- Layout ---")]
        [SerializeField, Min(1)] private int columns = 3;
        [SerializeField] private float spacing = 0.45f;

        [Header("--- Scale ---")]
        [SerializeField] private float idleScale = 0.7f;
        [SerializeField] private float focusedScale = 1.25f;

        [Header("--- Gizmos (editor only) ---")]
        [SerializeField] private bool showGizmos = true;
        [Tooltip("Draw even when this object is not selected.")]
        [SerializeField] private bool gizmosAlways = true;
        [Tooltip("How many items to preview in the grid.")]
        [SerializeField, Min(0)] private int previewCount = 6;
        [Tooltip("Approximate world size of one item (the sprite size at scale 1).")]
        [SerializeField] private float previewItemSize = 0.35f;

        private readonly List<FloatingItemView> items = new();
        private int used;
        private bool focused;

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

            float scale = CurrentScale;
            for (int i = 0; i < used; i++) items[i].SetScale(scale);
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

        public void AddItem(ItemSO item, int quantity)
        {
            if (used >= items.Count) items.Add(Instantiate(itemPrefab, itemsRoot));

            FloatingItemView view = items[used++];
            view.gameObject.SetActive(true);
            view.Set(item, quantity);
            view.SetScale(CurrentScale, true);
        }

        public void EndItems()
        {
            for (int i = used; i < items.Count; i++)
                items[i].gameObject.SetActive(false);

            for (int i = 0; i < used; i++)
                items[i].SetBasePosition(LayoutPosition(i, used));
        }

        // Rows of 'columns' items, each row centered, growing upward from itemsRoot. Also drawn by the gizmos.
        private Vector3 LayoutPosition(int index, int total)
        {
            int row = index / columns;
            int col = index % columns;
            int inRow = Mathf.Min(columns, total - row * columns);

            return new Vector3((col - (inRow - 1) * 0.5f) * spacing, row * spacing, 0f);
        }

        private float CurrentScale => focused ? focusedScale : idleScale;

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
        // (red if hovered items would overlap their neighbours), yellow = whole grid area.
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
                bool overlaps = focusedSize > spacing;

                Vector3 first = LayoutPosition(0, count);
                var area = new Bounds(first, Vector3.zero);

                for (int i = 0; i < count; i++)
                {
                    Vector3 position = LayoutPosition(i, count);

                    Gizmos.color = new Color(0.3f, 0.9f, 1f, 0.95f);
                    Gizmos.DrawWireCube(position, new Vector3(idleSize, idleSize, 0.02f));

                    Gizmos.color = overlaps ? new Color(1f, 0.35f, 0.3f, 0.8f) : new Color(0.3f, 0.9f, 1f, 0.3f);
                    Gizmos.DrawWireCube(position, new Vector3(focusedSize, focusedSize, 0.02f));

                    area.Encapsulate(position + Vector3.one * (focusedSize * 0.5f));
                    area.Encapsulate(position - Vector3.one * (focusedSize * 0.5f));
                }

                Gizmos.color = new Color(1f, 0.9f, 0.2f, 0.9f);
                Gizmos.DrawWireCube(area.center, new Vector3(area.size.x, area.size.y, 0.02f));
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