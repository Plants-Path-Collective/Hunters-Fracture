using System.Collections.Generic;
using UnityEngine;
using Unity.Cinemachine;
using Core.CombatSystem.Backpack;

namespace Core.Shop
{
    /// <summary>
    /// The 3D part of the shop. Lives in the scene (e.g. a counter or a small shop room).
    /// Items are laid out in a row on one anchor, consumables in a grid on the other,
    /// so the two categories occupy different zones of the space.
    /// </summary>
    public class ShopStage : MonoBehaviour
    {
        [Header("Vendor")]
        [Tooltip("The shop catalog this stage displays. When a vendor opens that catalog, the controller finds this stage by it.")]
        [SerializeField] private ShopCatalogSO catalog;

        [Header("References")]
        [Tooltip("Cinemachine camera framing the shop. Its priority is raised while the shop is open.")]
        [SerializeField] private CinemachineCamera shopCamera;
        [Tooltip("Must be higher than the gameplay camera's priority.")]
        [SerializeField] private int openPriority = 11;
        [SerializeField] private int closedPriority = 0;
        [SerializeField] private ShopDisplaySlot slotPrefab;
        [Tooltip("Items are laid out in a row centered on this transform (its local X axis).")]
        [SerializeField] private Transform itemsAnchor;
        [Tooltip("Consumables are laid out in a grid centered on this transform (its local X/Y axes).")]
        [SerializeField] private Transform consumablesAnchor;
        [Tooltip("Hand / arrow object that points at the selected article.")]
        [SerializeField] private Transform cursor;

        [Header("Layout")]
        [Tooltip("Preferred horizontal distance between two items.")]
        [SerializeField, Min(0.1f)] private float itemSpacingX = 1.6f;
        [Tooltip("Preferred vertical distance between two rows of items.")]
        [SerializeField, Min(0.1f)] private float itemSpacingY = 1.6f;
        [Tooltip("Columns for items. 0 = auto (derived from Rows, or a single row if Rows is also 0).")]
        [SerializeField, Min(0)] private int itemColumns = 0;
        [Tooltip("Rows for items. 0 = auto (derived from Columns).")]
        [SerializeField, Min(0)] private int itemRows = 0;

        [Tooltip("Preferred horizontal distance between two consumables.")]
        [SerializeField, Min(0.1f)] private float consumableSpacingX = 1.2f;
        [Tooltip("Preferred vertical distance between two rows of consumables.")]
        [SerializeField, Min(0.1f)] private float consumableSpacingY = 1.2f;
        [Tooltip("Columns for consumables. 0 = auto (derived from Rows).")]
        [SerializeField, Min(0)] private int consumableColumns = 3;
        [Tooltip("Rows for consumables. 0 = auto (derived from Columns).")]
        [SerializeField, Min(0)] private int consumableRows = 0;

        [Header("Layout bounds (slot CENTERS must fit inside; units are local to each anchor)")]
        [Tooltip("Width (x) and height (y) of the area for items, centered on the items anchor. 0 = unbounded. Drawn as a cyan box when the stage is selected.")]
        [SerializeField] private Vector2 itemsBounds = new(4f, 1.5f);
        [Tooltip("Width (x) and height (y) of the area for consumables, centered on the consumables anchor. 0 = unbounded. Drawn as a yellow box when the stage is selected.")]
        [SerializeField] private Vector2 consumablesBounds = new(3.6f, 2.4f);
        [Tooltip("Slots are never packed closer than this. If a row doesn't fit, it wraps to another row instead. Set it a bit above your sprite width.")]
        [SerializeField, Min(0.1f)] private float minSpacing = 0.8f;

        [Header("Cursor")]
        [SerializeField] private Vector3 cursorOffset = new(0f, 0.9f, 0f);
        [SerializeField, Min(0.01f)] private float cursorSmoothTime = 0.07f;

        private readonly List<ShopDisplaySlot> allSlots = new();    // pooled instances
        private readonly List<ShopDisplaySlot> activeSlots = new(); // in use right now

        private ShopDisplaySlot target;
        private Vector3 cursorVelocity;

        public IReadOnlyList<ShopDisplaySlot> Slots => activeSlots;

        // ── Lookup by catalog ─────────────────────────────────────────────────

        private static readonly List<ShopStage> registered = new();

        public ShopCatalogSO Catalog => catalog;

        /// <summary>The active stage in the scene that displays this catalog, or null.</summary>
        public static ShopStage Find(ShopCatalogSO forCatalog)
        {
            if (forCatalog == null) return null;

            foreach (var stage in registered)
                if (stage.catalog == forCatalog) return stage;

            return null;
        }

        private void OnEnable() => registered.Add(this);
        private void OnDisable() => registered.Remove(this);

        private void Awake() => Show(false);

        // ── Visibility ────────────────────────────────────────────────────────

        public void Show(bool visible)
        {
            if (shopCamera != null) shopCamera.Priority = visible ? openPriority : closedPriority;
            if (cursor != null) cursor.gameObject.SetActive(visible);
            if (visible) SnapCursor();
        }

        // ── Building ──────────────────────────────────────────────────────────

        public IReadOnlyList<ShopDisplaySlot> Build(IReadOnlyList<ShopEntry> entries)
        {
            foreach (var s in allSlots) s.gameObject.SetActive(false);
            activeSlots.Clear();
            target = null;

            var items = new List<ShopEntry>();
            var consumables = new List<ShopEntry>();
            foreach (var entry in entries)
            {
                if (entry.Product == null)
                {
                    Debug.LogWarning($"[{nameof(ShopStage)}] Skipped an entry: it is missing or doesn't implement IShopProduct.", this);
                    continue;
                }

                if (entry.ProductAsset is ConsumableSO) consumables.Add(entry);
                else items.Add(entry);
            }

            LayoutZone(items, itemsAnchor, itemsBounds,
                    new Vector2(itemSpacingX, itemSpacingY), itemColumns, itemRows);
            LayoutZone(consumables, consumablesAnchor, consumablesBounds,
                    new Vector2(consumableSpacingX, consumableSpacingY), consumableColumns, consumableRows);

            return activeSlots;
        }

        /// <summary>
        /// Lays entries out as a centered grid inside the zone's bounds: columns are reduced (wrapping to
        /// more rows) when minSpacing wouldn't fit, and spacing is squeezed so slot centers stay in bounds.
        /// </summary>
        private void LayoutZone(List<ShopEntry> list, Transform anchor, Vector2 bounds,
                                Vector2 spacing, int columns, int rows)
        {
            int n = list.Count;
            if (n == 0) return;

            bool boundedX = bounds.x > 0f;
            bool boundedY = bounds.y > 0f;
            float minGapX = Mathf.Min(minSpacing, spacing.x);
            float minGapY = Mathf.Min(minSpacing, spacing.y);

            int preferredCols;
            if (columns > 0)      preferredCols = columns;
            else if (rows > 0)    preferredCols = Mathf.CeilToInt(n / (float)rows);
            else                  preferredCols = int.MaxValue;

            int maxColsByWidth = boundedX ? Mathf.Max(1, Mathf.FloorToInt(bounds.x / minGapX) + 1) : int.MaxValue;
            int cols = Mathf.Clamp(Mathf.Min(preferredCols, maxColsByWidth), 1, n);
            int rowCount = Mathf.CeilToInt(n / (float)cols);

            float spacingX = boundedX && cols > 1 ? Mathf.Min(spacing.x, bounds.x / (cols - 1)) : spacing.x;
            float spacingY = boundedY && rowCount > 1 ? Mathf.Min(spacing.y, bounds.y / (rowCount - 1)) : spacing.y;

            if (rowCount > 1 && spacingY < minGapY)
                Debug.LogWarning($"[{nameof(ShopStage)}] '{anchor.name}': {n} articles don't fit its bounds " +
                                $"without overlapping. Enlarge the bounds or lower Min Spacing.", this);

            for (int i = 0; i < n; i++)
            {
                int col = i % cols;
                int row = i / cols;
                int inRow = Mathf.Min(cols, n - row * cols);
                float x = (col - (inRow - 1) * 0.5f) * spacingX;
                float y = ((rowCount - 1) * 0.5f - row) * spacingY;
                Place(list[i], anchor, new Vector3(x, y, 0f));
            }
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            DrawBounds(itemsAnchor, itemsBounds, Color.cyan);
            DrawBounds(consumablesAnchor, consumablesBounds, Color.yellow);
        }

        private static void DrawBounds(Transform anchor, Vector2 size, Color color)
        {
            if (anchor == null || size.x <= 0f || size.y <= 0f) return;

            Gizmos.color = color;
            Gizmos.matrix = anchor.localToWorldMatrix;
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(size.x, size.y, 0.01f));
            Gizmos.matrix = Matrix4x4.identity;
        }
#endif

        private void Place(ShopEntry entry, Transform anchor, Vector3 localPos)
        {
            int index = activeSlots.Count;
            ShopDisplaySlot slot;

            if (index < allSlots.Count) slot = allSlots[index];
            else
            {
                slot = Instantiate(slotPrefab, anchor);
                allSlots.Add(slot);
            }

            slot.transform.SetParent(anchor, false);
            slot.transform.localPosition = localPos;
            slot.gameObject.SetActive(true);
            slot.Setup(entry, shopCamera.transform);
            activeSlots.Add(slot);
        }

        /// <summary>Updates the sold-out / unaffordable look of every slot.</summary>
        public void RefreshSlots(ShopService service)
        {
            foreach (var slot in activeSlots)
            {
                bool soldOut = service.GetStock(slot.Entry) == 0;
                slot.SetAvailability(soldOut, service.CanAfford(slot.Entry));
            }
        }

        // ── Cursor / selection ────────────────────────────────────────────────

        public void Select(ShopDisplaySlot slot)
        {
            if (target != null) target.SetSelected(false);
            target = slot;
            if (target != null) target.SetSelected(true);
        }

        /// <summary>
        /// Next slot in a screen direction (x: -1 left / 1 right, y: -1 down / 1 up),
        /// as seen from the shop camera. Works across both categories.
        /// </summary>
        public ShopDisplaySlot FindNeighbor(ShopDisplaySlot from, Vector2Int dir)
        {
            if (from == null || shopCamera == null) return from;

            Transform camT = shopCamera.transform;
            Vector3 worldDir = (camT.right * dir.x + camT.up * dir.y).normalized;

            ShopDisplaySlot best = null;
            float bestScore = float.MaxValue;

            foreach (var s in activeSlots)
            {
                if (s == from) continue;

                Vector3 delta = s.transform.position - from.transform.position;
                float along = Vector3.Dot(delta, worldDir);
                if (along <= 0.01f) continue;

                float across = (delta - worldDir * along).magnitude;
                if (across > along * 2f) continue; // outside the ~65° cone

                float score = along + across * 2f; // prefer close and well aligned
                if (score < bestScore)
                {
                    bestScore = score;
                    best = s;
                }
            }

            return best != null ? best : from; // nothing there: stay put
        }

        private void SnapCursor()
        {
            if (cursor == null || target == null) return;
            cursor.position = target.transform.position + cursorOffset;
            cursorVelocity = Vector3.zero;
        }

        private void LateUpdate()
        {
            if (cursor == null || !cursor.gameObject.activeSelf) return;

            if (target != null)
            {
                cursor.position = Vector3.SmoothDamp(
                    cursor.position,
                    target.transform.position + cursorOffset,
                    ref cursorVelocity,
                    cursorSmoothTime,
                    Mathf.Infinity,
                    Time.unscaledDeltaTime);
            }

            if (shopCamera != null) cursor.rotation = shopCamera.transform.rotation;
        }
    }
}