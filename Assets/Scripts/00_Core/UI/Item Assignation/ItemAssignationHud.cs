using System.Collections.Generic;
using DG.Tweening;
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
        [Tooltip("CanvasGroup for fading the bar while the player assigns an item.")]
        [SerializeField] private CanvasGroup barGroup;
        [SerializeField, Min(0f)] private float barFadeDuration = 0.2f;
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
        private Tween barFade;

        // What the description panel can show, depending on where the focus is.
        private AssignFocus focus = AssignFocus.Items;
        private ItemSO selectedItem;
        private ItemSO inspectedItem;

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
            Require(barGroup, nameof(barGroup));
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

        public void Hide()
        {
            barFade?.Kill();
            barFade = null;
            root.SetActive(false);
        }

        private void OnDestroy() => barFade?.Kill();

        public void SetFocus(AssignFocus value)
        {
            focus = value;
            if (barGroup != null)
            {
                bool hideBar = focus == AssignFocus.Characters || focus == AssignFocus.InspectItems;
                float targetAlpha = focus switch
                {
                    AssignFocus.Items => 1f,
                    AssignFocus.Characters or AssignFocus.InspectItems => 0f,
                    _ => dimmedAlpha
                };

                barFade?.Kill();
                barGroup.interactable = !hideBar;
                barGroup.blocksRaycasts = !hideBar;
                barFade = barGroup
                    .DOFade(targetAlpha, barFadeDuration)
                    .SetUpdate(true)
                    .SetLink(barGroup.gameObject);
            }

            RefreshDescription();
        }

        /// <summary>The object being inspected (null when none): it is described while focus is InspectItems.</summary>
        public void SetInspected(ItemSO item)
        {
            inspectedItem = item;
            RefreshDescription();
        }

        public void SetHoldProgress(float normalized)
        {
            if (holdFill != null) holdFill.fillAmount = Mathf.Clamp01(normalized);
        }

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

            selectedItem = session.Selected;
            RefreshDescription();
        }

        // Item bar / carrying: the selected item. Browsing characters: nothing. Browsing objects: that object.
        private void RefreshDescription()
        {
            ItemSO shown = focus switch
            {
                AssignFocus.Inspect => null,
                AssignFocus.InspectItems => inspectedItem,
                _ => selectedItem
            };

            bool hasItem = shown != null;
            if (descRoot != null) descRoot.SetActive(hasItem);
            if (!hasItem) return;

            if (descName != null)
                descName.text = shown.localizedName != null ? shown.localizedName.GetLocalizedString() : shown.name;

            if (descText != null && shown.localizedDescription != null)
                descText.text = shown.localizedDescription.GetLocalizedString();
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