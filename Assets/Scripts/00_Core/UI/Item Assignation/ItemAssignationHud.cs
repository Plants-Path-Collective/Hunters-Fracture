using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Core.CombatSystem.ItemSystem;

namespace Core.UI
{
    /// <summary>
    /// Screen-space part of the 3D assignment view: the item bar (center), the hold-to-finish bar (below it)
    /// and the item description (right). There are no input hint pills.
    /// Put this on the Canvas object and keep that object active: Show/Hide only toggle 'root'.
    /// </summary>
    public class ItemAssignationHud : MonoBehaviour
    {
        [Header("--- Root ---")]
        [Tooltip("Child that holds the whole HUD. Toggled by Show/Hide.")]
        [SerializeField] private GameObject root;

        [Header("--- Item bar (center) ---")]
        [Tooltip("HorizontalLayoutGroup that holds the entries.")]
        [SerializeField] private RectTransform barContent;
        [SerializeField] private UnassignedEntryView entryPrefab;
        [Tooltip("Entries shown at once; the window follows the selection.")]
        [SerializeField, Min(1)] private int visibleEntries = 6;
        [Tooltip("Optional arrows shown when there are more items off-screen.")]
        [SerializeField] private GameObject moreLeft;
        [SerializeField] private GameObject moreRight;
        [Tooltip("Optional: shown when nothing is left to assign (e.g. 'Hold to finish').")]
        [SerializeField] private GameObject barEmptyLabel;
        [Tooltip("Optional: dims the bar while the player is choosing a character.")]
        [SerializeField] private CanvasGroup barGroup;
        [SerializeField, Range(0f, 1f)] private float dimmedAlpha = 0.5f;

        [Header("--- Description (right) ---")]
        [SerializeField] private GameObject descRoot;
        [SerializeField] private TMP_Text descName;
        [SerializeField] private TMP_Text descText;

        [Header("--- Hold feedback (below the bar) ---")]
        [Tooltip("Fill image of the hold bar. It needs a sprite (any plain one): the script sets it to " +
                 "Filled / Horizontal / Left and drives its Fill Amount.")]
        [SerializeField] private Image holdFill;
        [Tooltip("Optional: background of the hold bar; dimmed while finishing is not allowed yet.")]
        [SerializeField] private Image holdTrack;
        [SerializeField, Range(0f, 1f)] private float holdUnavailableAlpha = 0.35f;

        private readonly List<UnassignedEntryView> entries = new();

        // Names the empty field in the Console instead of failing later with a bare NullReferenceException.
        private void Require(UnityEngine.Object reference, string field)
        {
            if (reference == null)
                Debug.LogError($"[{nameof(ItemAssignationHud)}] '{field}' is not assigned.", this);
        }

        // ── Lifecycle ─────────────────────────────────────────────────────────

        private void Awake()
        {
            Require(root, nameof(root));
            Require(barContent, nameof(barContent));
            Require(entryPrefab, nameof(entryPrefab));
            Require(holdFill, nameof(holdFill));
            Require(descRoot, nameof(descRoot));
            Require(descName, nameof(descName));
            Require(descText, nameof(descText));

            if (holdFill != null)
            {
                if (holdFill.sprite == null)
                    Debug.LogWarning($"[{nameof(ItemAssignationHud)}] 'holdFill' has no sprite, so its fill will not show.", this);

                holdFill.type = Image.Type.Filled;
                holdFill.fillMethod = Image.FillMethod.Horizontal;
                holdFill.fillOrigin = (int)Image.OriginHorizontal.Left;
            }

            SetHoldProgress(0f);

            root.SetActive(false);
        }

        // ── API used by the stage view ────────────────────────────────────────

        public void Show() => root.SetActive(true);

        public void Hide() => root.SetActive(false);

        public void SetFocus(AssignFocus focus)
        {
            if (barGroup != null) barGroup.alpha = focus == AssignFocus.Items ? 1f : dimmedAlpha;
        }

        public void SetHoldProgress(float normalized)
        {
            if (holdFill != null) holdFill.fillAmount = Mathf.Clamp01(normalized);
        }

        // The view contract still sends hints; this HUD does not show them.
        public void SetHints(IReadOnlyList<InputHint> hints) { }

        public void Render(ItemAssignmentSession session)
        {
            int count = session.Unassigned.Count;

            RenderBar(session, count);

            // A hand-over has no hold-to-finish.
            if (holdFill != null) holdFill.gameObject.SetActive(!session.IsHandOver);
            if (holdTrack != null) holdTrack.gameObject.SetActive(!session.IsHandOver);

            if (holdTrack != null)
            {
                Color color = holdTrack.color;
                color.a = session.CanConfirm ? 1f : holdUnavailableAlpha;
                holdTrack.color = color;
            }

            ItemSO selected = session.Selected;
            bool hasSelection = selected != null;
            if (descRoot != null) descRoot.SetActive(hasSelection);
            if (!hasSelection) return;

            if (descName != null)
                descName.text = selected.localizedName != null ? selected.localizedName.GetLocalizedString() : selected.name;

            if (descText != null && selected.localizedDescription != null)
                descText.text = selected.localizedDescription.GetLocalizedString();
        }

        // ── Item bar ──────────────────────────────────────────────────────────

        private void RenderBar(ItemAssignmentSession session, int count)
        {
            if (barEmptyLabel != null) barEmptyLabel.SetActive(count == 0);

            int visible = Mathf.Min(visibleEntries, count);
            int start = Mathf.Clamp(session.SelectedIndex - visibleEntries / 2, 0, Mathf.Max(0, count - visibleEntries));

            while (entries.Count < visible) entries.Add(Instantiate(entryPrefab, barContent));

            for (int i = 0; i < entries.Count; i++)
            {
                bool inUse = i < visible;
                bool wasActive = entries[i].gameObject.activeSelf;
                entries[i].gameObject.SetActive(inUse);
                if (!inUse) continue;

                // Entries that were already on screen animate; newly shown ones snap to their state.
                int index = start + i;
                entries[i].Set(session.Unassigned[index], index == session.SelectedIndex, wasActive);
            }

            if (moreLeft != null) moreLeft.SetActive(start > 0);
            if (moreRight != null) moreRight.SetActive(start + visible < count);
        }
    }
}