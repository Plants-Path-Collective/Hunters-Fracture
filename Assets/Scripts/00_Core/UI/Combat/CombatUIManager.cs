using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DG.Tweening;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Core.CombatSystem.Backpack;
using Core.CombatSystem;
using Core.CombatSystem.Units;
using Core.CombatSystem.ItemSystem;
using Core.CombatSystem.SkillSystem;
using Core.UI.Beeper;

namespace Core.UI.Combat
{
    /// <summary>
    /// Combat HUD. Listens to CombatController (turn flow) and CombatInputHandler (target cursor,
    /// hold feedback); neither of them knows this class exists.
    /// </summary>
    public class CombatUIManager : MonoBehaviour
    {
        public static CombatUIManager Instance;

        [Header("--- Sources ---")]
        [SerializeField] private CombatController combat;
        [SerializeField] private CombatInputHandler inputHandler;
        [Tooltip("Camera used to place the target cursor. Falls back to Camera.main.")]
        [SerializeField] private Camera worldCamera;

        [Header("--- Panels ---")]
        [SerializeField] private CombatPanelUI leftPanel;
        [SerializeField] private CombatPanelUI midPanel;
        [SerializeField] private CombatPanelUI rightPanel;
        [SerializeField] private GameObject skillsPanel;
        [SerializeField] private GameObject backpackPanel;
        [SerializeField] private CanvasGroup gameoverScreen;
        [SerializeField, Min(0f)] private float gameOverFadeDuration = 0.5f;
        [SerializeField] private GameObject combatHints;

        [Header("--- Unit Inspection ---")]
        [Tooltip("Root object shown/hidden by the Inspect input. Can be the UnitDetailView object or a parent.")]
        [SerializeField] private GameObject inspectionPanel;
        [SerializeField] private UnitDetailView unitDetailView;

        [System.Serializable]
        private class CombatPanelUI
        {
            public GameObject panel;
            public GameObject attackButton;
            public GameObject defendButton;
            public GameObject skillsButton;
            public UltimateButtonView ultimateButton;
            public GameObject backpackButton;
            public GameObject fleeButton;
        }

        [Header("--- Unit Bars ---")]
        [SerializeField] private Transform allyBarsContainer;
        [SerializeField] private UnitHudBar allyBarPrefab;
        [SerializeField] private UnitHudBar enemyTargetBar;

        private static readonly COMBAT_SLOT[] SlotDisplayOrder =
            { COMBAT_SLOT.Left, COMBAT_SLOT.Mid, COMBAT_SLOT.Right };
        private readonly List<UnitHudBar> allyBars = new();
        private bool allyTurnActive;

        [Header("--- Hold Indicators ---")]
        [Tooltip("Shared Image (Type = Filled) used for every hold action. Hidden until a hold starts.")]
        [SerializeField] private Image holdFill;

        [Header("--- Combat Extras ---")]
        [Tooltip("Marker over the highlighted target. A UI element (RectTransform) is placed in " +
                 "screen space; any other object is placed in world space.")]
        [SerializeField] private GameObject cursor;
        [Tooltip("Extra height above the top of the unit's renderers.")]
        [SerializeField] private float cursorHeightPadding = 0.5f;
        [Tooltip("Seconds the cursor takes to slide to a new target. 0 = snap.")]
        [SerializeField] private float cursorMoveDuration = 0.1f;

        [Header("--- Backpack ---")]
        [SerializeField] private GameObject backpackSlotPrefab;

        private readonly List<BackpackSlotUI> backpackSlotViews = new();
        private BackpackSlotUI selectedBackpackSlot;
        private readonly Dictionary<Image, Tween> holdTweens = new();
        private Unit cursorTarget;
        private Tween cursorTween;
        private Tween gameOverTween;
        private InputAction gameOverConfirmAction;
        private InputAction gameOverCancelAction;
        private bool gameOverChoiceMade;
        private int backpackIndex;

        private UltimateButtonView activeUltimate;

        private void Awake()
        {
            // Local singleton, scoped to the Combat scene only (not persisted across scenes)
            if (Instance != null && Instance != this) { Destroy(this); return; }

            Instance = this;

            if (gameoverScreen != null)
            {
                gameoverScreen.alpha = 0f;
                gameoverScreen.interactable = false;
                gameoverScreen.blocksRaycasts = false;
            }
            else
            {
                Debug.LogError($"[{nameof(CombatUIManager)}] Game over CanvasGroup is not assigned.", this);
            }

            if (combat == null || inputHandler == null)
                Debug.LogError($"[{nameof(CombatUIManager)}] Assign CombatController and " +
                               "CombatInputHandler in the Inspector.");
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void OnEnable()
        {
            if (combat != null)
            {
                combat.OnTurnStart += HandleTurnStart;
                combat.OnTurnEnd += HandleTurnEnd;
                combat.OnCombatEnd += HandleCombatEnd;
                combat.OnCombatStart += HandleCombatStart;
                combat.OnSlotChanged += HandleSlotChanged;
                combat.OnUnitKilled += HandleUnitKilled;
            }

            if (inputHandler != null)
            {
                inputHandler.OnTargetChanged += HandleTargetChanged;
                inputHandler.OnHoldStarted += HandleHoldStarted;
                inputHandler.OnHoldCanceled += HandleHoldCanceled;
                inputHandler.OnInspectUnit += ToggleInspectionPanel;
                inputHandler.OnUltimateTapped += HandleUltimateTapped;
                inputHandler.OnSkillsMenuOpened += HandleSkillsMenuOpened;
            }

            // Everything starts hidden; the first ally turn opens the panel.
            CloseCombatUI();
            HideCursor();
            RefreshEnemyBar();
            HideInspectionPanel();
        }

        private void OnDisable()
        {
            gameOverTween?.Kill();
            UnsubscribeGameOverInput();

            if (combat != null)
            {
                combat.OnTurnStart -= HandleTurnStart;
                combat.OnTurnEnd -= HandleTurnEnd;
                combat.OnCombatEnd -= HandleCombatEnd;
                combat.OnCombatStart -= HandleCombatStart;
                combat.OnSlotChanged -= HandleSlotChanged;
                combat.OnUnitKilled -= HandleUnitKilled;
            }

            if (inputHandler != null)
            {
                inputHandler.OnTargetChanged -= HandleTargetChanged;
                inputHandler.OnHoldStarted -= HandleHoldStarted;
                inputHandler.OnHoldCanceled -= HandleHoldCanceled;
                inputHandler.OnInspectUnit -= ToggleInspectionPanel;
                inputHandler.OnUltimateTapped -= HandleUltimateTapped;
                inputHandler.OnSkillsMenuOpened -= HandleSkillsMenuOpened;
            }
        }

        // ── Turn Panel ─────────────────────────────────────────────────────────────

        /// <summary>Opens the left combat action panel by default.</summary>
        public void OpenCombatUI() => OpenCombatUI(COMBAT_SLOT.Left);

        /// <summary>Opens the combat action panel for the given ally slot.</summary>
        public void OpenCombatUI(COMBAT_SLOT slot)
        {
            CloseCombatUI();
            CombatPanelUI panel = GetPanelForSlot(slot);
            if (panel != null && panel.panel != null) panel.panel.SetActive(true);
        }

        /// <summary>Closes every ally action panel and cancels any hold indicator still filling.</summary>
        public void CloseCombatUI()
        {
            HideAllHolds();
            activeUltimate = null;
            ClosePanel(leftPanel);
            ClosePanel(midPanel);
            ClosePanel(rightPanel);
        }

        private void HandleTurnStart(Unit actor)
        {
            allyTurnActive = actor.Team == UNIT_TEAM.Ally;

            if (allyTurnActive)
            {
                if (actor.Slot.HasValue) OpenCombatUI(actor.Slot.Value);
                else OpenCombatUI(COMBAT_SLOT.Left);
                BindUltimateButton(actor, GetPanelForSlot(actor.Slot ?? COMBAT_SLOT.Left));
                ResetCursorToLivingEnemy();   
            }
            else
            {
                CloseCombatUI();
                HideCursor();
                RefreshEnemyBar();
            }
        }

        private CombatPanelUI GetPanelForSlot(COMBAT_SLOT slot)
        {
            return slot switch
            {
                COMBAT_SLOT.Left => leftPanel,
                COMBAT_SLOT.Mid => midPanel,
                COMBAT_SLOT.Right => rightPanel,
                _ => null
            };
        }

        private static void ClosePanel(CombatPanelUI panel)
        {
            if (panel != null && panel.panel != null)
                panel.panel.SetActive(false);
        }

        // The action was resolved (or the turn was lost): the panel closes until the next ally turn.
        private void HandleTurnEnd(Unit actor)
        {
            CloseCombatUI();
            HideCursor();
            HideInspectionPanel();

            allyTurnActive = false; 
            RefreshEnemyBar();
        }

        private void HandleCombatEnd(COMBAT_OUTCOME outcome)
        {
            CloseCombatUI();
            HideCursor();
            cursorTarget = null;

            allyTurnActive = false; 
            RefreshEnemyBar();

            HideInspectionPanel();

            if (outcome == COMBAT_OUTCOME.Defeat)
                ShowGameOverScreen();

            if (combatHints != null)
                combatHints.SetActive(false);

            if (outcome == COMBAT_OUTCOME.Victory)
            {
                List<ItemSO> rewards = combat.RollVictoryRewards();
                if (rewards.Count > 0)
                    StartCoroutine(CloseCombatAndAssignRewards(rewards));
                else
                {
                    Debug.LogWarning($"[{nameof(CombatUIManager)}] No items to offer after victory.", this);
                    StartCoroutine(CloseCombatNextFrame());
                }
            }
            else
            {
                StartCoroutine(CloseCombatNextFrame());
            }
        }

        private IEnumerator CloseCombatNextFrame()
        {
            yield return null;
            combat.CloseCombat();
        }

        private IEnumerator CloseCombatAndAssignRewards(List<ItemSO> rewards)
        {
            yield return null;
            combat.CloseCombat();

            if (!ItemAssignationController.TryOpen(rewards))
                Debug.LogError($"[{nameof(CombatUIManager)}] Could not open item assignment for victory rewards.", this);
        }

        private void ShowGameOverScreen()
        {
            if (gameoverScreen == null)
            {
                Debug.LogError($"[{nameof(CombatUIManager)}] Cannot show game over screen: " +
                               "CanvasGroup is not assigned.", this);
                return;
            }

            if (InputManager.Instance == null)
            {
                Debug.LogError($"[{nameof(CombatUIManager)}] Game-over input is unavailable: " +
                               $"{nameof(InputManager)} is not available.", this);
            }
            else
            {
                gameOverChoiceMade = false;
                SubscribeGameOverInput();
                InputManager.Instance.ChangeActionMap(INPUTACTION_MAP.UI);
            }

            gameOverTween?.Kill();
            gameoverScreen.interactable = false;
            gameoverScreen.blocksRaycasts = true;
            gameOverTween = gameoverScreen
                .DOFade(1f, gameOverFadeDuration)
                .SetEase(Ease.OutQuad)
                .SetLink(gameoverScreen.gameObject)
                .OnComplete(() => gameoverScreen.interactable = true);
        }

        private void SubscribeGameOverInput()
        {
            UnsubscribeGameOverInput();

            gameOverConfirmAction = InputManager.Instance.UI.Confirm;
            gameOverCancelAction = InputManager.Instance.UI.CancelBack;
            gameOverConfirmAction.performed += HandleGameOverConfirm;
            gameOverCancelAction.performed += HandleGameOverCancel;
        }

        private void UnsubscribeGameOverInput()
        {
            if (gameOverConfirmAction != null)
                gameOverConfirmAction.performed -= HandleGameOverConfirm;
            if (gameOverCancelAction != null)
                gameOverCancelAction.performed -= HandleGameOverCancel;

            gameOverConfirmAction = null;
            gameOverCancelAction = null;
        }

        private void HandleGameOverConfirm(InputAction.CallbackContext context)
        {
            if (gameoverScreen != null && gameoverScreen.interactable)
                LeaveGameOver("Overworld - CombatDemo1");
        }

        private void HandleGameOverCancel(InputAction.CallbackContext context)
        {
            if (gameoverScreen != null && gameoverScreen.interactable)
                LeaveGameOver("Main Menu - CombatDemo");
        }

        private void LeaveGameOver(string destinationScene)
        {
            if (gameOverChoiceMade) return;
            gameOverChoiceMade = true;

            UnsubscribeGameOverInput();
            gameOverTween?.Kill();

            if (PartyBackpack.Instance != null)
                PartyBackpack.Instance.Clear();

            CombatTransition.ClearDefeatState();
            StartCoroutine(LoadFreshScene(destinationScene));
        }

        private IEnumerator LoadFreshScene(string destinationScene)
        {
            GameManager.DestroyPersistentGameObjects();
            yield return null;
            SceneManager.LoadScene(destinationScene, LoadSceneMode.Single);
        }

        // ── Backpack panel ─────────────────────────────────────────────────────
        public void OpenBackpackPanel()
        {
            if (activeUltimate != null)
                activeUltimate.SetSelected(false); 

            RenderBackpackSlots();
            if (backpackPanel != null) backpackPanel.SetActive(true);
            SelectBackpackSlotIndex(0);
        }

        public void CloseBackpackPanel()
        {
            if (backpackPanel != null) backpackPanel.SetActive(false);
            selectedBackpackSlot = null;
            foreach (BackpackSlotUI slotUI in backpackSlotViews)
                if (slotUI != null) slotUI.SetSelected(false);
        }

        public void SelectBackpackSlotIndex(int index)
        {
            if (backpackSlotViews.Count == 0)
            {
                selectedBackpackSlot = null;
                backpackIndex = 0;
                return;
            }

            index = Mathf.Clamp(index, 0, backpackSlotViews.Count - 1);
            backpackIndex = index;

            BackpackSlotUI slotUI = backpackSlotViews[index];
            SelectBackpackSlot(slotUI);
        }

        public int GetSelectedBackpackIndex() => backpackIndex;

        public ConsumableSO GetSelectedConsumable()
        {
            return selectedBackpackSlot != null ? selectedBackpackSlot.consumable : null;
        }

        public bool TryConsumeSelectedBackpackItem(CombatInputHandler inputHandler)
        {
            ConsumableSO consumable = GetSelectedConsumable();
            if (consumable == null || inputHandler == null) return false;
            return inputHandler.ConsumeSelectedItem(consumable);
        }

        private void SelectBackpackSlot(BackpackSlotUI slotUI)
        {
            if (selectedBackpackSlot == slotUI) return;

            foreach (BackpackSlotUI other in backpackSlotViews)
                if (other != null) other.SetSelected(other == slotUI);

            selectedBackpackSlot = slotUI;
        }

        public void ToggleBackpackPanel()
        {
            if (backpackPanel == null)
            {
                Debug.LogError($"[{nameof(CombatUIManager)}] Backpack panel is not assigned.");
                return;
            }

            if (backpackPanel.activeSelf) CloseBackpackPanel();
            else OpenBackpackPanel();
        }

        private void RenderBackpackSlots()
        {
            if (backpackPanel == null)
            {
                Debug.LogError($"[{nameof(CombatUIManager)}] Backpack panel is not assigned.");
                return;
            }

            VerticalLayoutGroup slotsLayout = backpackPanel.GetComponentInChildren<VerticalLayoutGroup>(true);
            if (slotsLayout == null)
            {
                Debug.LogError($"[{nameof(CombatUIManager)}] Backpack panel has no " +
                               $"{nameof(VerticalLayoutGroup)} to contain item slots.");
                return;
            }

            if (backpackSlotPrefab == null)
            {
                Debug.LogError($"[{nameof(CombatUIManager)}] Backpack slot prefab is not assigned.");
                return;
            }

            Transform slotsContainer = slotsLayout.transform;
            for (int i = slotsContainer.childCount - 1; i >= 0; i--)
                Destroy(slotsContainer.GetChild(i).gameObject);
            backpackSlotViews.Clear();

            if (PartyBackpack.Instance == null)
            {
                Debug.LogError($"[{nameof(CombatUIManager)}] No {nameof(PartyBackpack)} instance is available.");
                return;
            }

            foreach (BackpackSlot slot in PartyBackpack.Instance.backpackSlots)
            {
                if (slot.consumableSO == null)
                {
                    Debug.LogWarning($"[{nameof(CombatUIManager)}] Skipping a backpack slot with no consumable.");
                    continue;
                }

                GameObject slotObject = Instantiate(backpackSlotPrefab, slotsContainer, false);
                BackpackSlotUI slotUI = slotObject.GetComponent<BackpackSlotUI>();
                if (slotUI == null ||
                    slotUI.consumableIcon == null ||
                    slotUI.consumableNameText == null ||
                    slotUI.quantityText == null ||
                    slotUI.effectText == null)
                {
                    Debug.LogError($"[{nameof(CombatUIManager)}] Backpack slot prefab must have a " +
                                   $"{nameof(BackpackSlotUI)} with all UI fields assigned.");
                    Destroy(slotObject);
                    return;
                }

                slotUI.consumableIcon.sprite = slot.consumableSO.consumableIcon;
                slotUI.quantityText.text = $"x {slot.quantity}";
                slotUI.SetConsumable(slot.consumableSO);
                slotUI.SetSelected(false);

                Button button = slotObject.GetComponent<Button>();
                if (button != null)
                    button.onClick.AddListener(() => SelectBackpackSlot(slotUI));
                else
                    slotObject.AddComponent<Button>().onClick.AddListener(() => SelectBackpackSlot(slotUI));

                backpackSlotViews.Add(slotUI);
            }

            if (backpackSlotViews.Count > 0)
                SelectBackpackSlot(backpackSlotViews[0]);
        }

        // ── Target cursor ─────────────────────────────────────────────────────

        private void HandleTargetChanged(Unit target)
        {
            cursorTarget = target;
            RefreshEnemyBar();

            if (target == null)
            {
                HideInspectionPanel();
            }
            else if (inspectionPanel != null && inspectionPanel.activeSelf)
            {
                ShowInspectionPanel(target);
            }

            if (cursor == null) return;

            if (target == null)
            {
                HideCursor();
                return;
            }

            Vector3 position = GetCursorPosition(target);
            bool wasHidden = !cursor.activeSelf;
            cursor.SetActive(true);

            cursorTween?.Kill();

            // First appearance snaps, so it never slides in from wherever it was last time.
            if (wasHidden || cursorMoveDuration <= 0f)
                cursor.transform.position = position;
            else
                cursorTween = cursor.transform.DOMove(position, cursorMoveDuration)
                    .SetEase(Ease.OutQuad)
                    .SetLink(cursor);
        }

        private void ResetCursorToLivingEnemy()
        {
            Unit target = cursorTarget != null && cursorTarget.IsAlive &&
                        cursorTarget.Team == UNIT_TEAM.Enemy
                ? cursorTarget
                : FindFirstLivingEnemy();

            cursorTarget = target;

            if (cursor != null)
            {
                if (target == null) HideCursor();
                else
                {
                    cursorTween?.Kill();
                    cursor.transform.position = GetCursorPosition(target);
                    cursor.SetActive(true);
                }
            }

            RefreshEnemyBar();
        }

        private Unit FindFirstLivingEnemy()
        {
            if (combat == null) return null;

            Unit firstEnemy = null;
            int firstEnemyPosition = int.MaxValue;

            foreach (Unit unit in combat.Roster)
            {
                if (unit == null || !unit.IsAlive || unit.Team != UNIT_TEAM.Enemy)
                    continue;

                int position = unit.Slot.HasValue
                    ? CombatSlots.RingPosition(UNIT_TEAM.Enemy, unit.Slot.Value)
                    : int.MaxValue;

                if (position >= firstEnemyPosition)
                    continue;

                firstEnemy = unit;
                firstEnemyPosition = position;
            }

            return firstEnemy;
        }

        private void ToggleInspectionPanel(Unit target)
        {
            if (inspectionPanel == null)
            {
                Debug.LogError($"[{nameof(CombatUIManager)}] Inspection panel is not assigned.", this);
                return;
            }

            if (inspectionPanel.activeSelf) HideInspectionPanel();
            else ShowInspectionPanel(target);
        }

        private void ShowInspectionPanel(Unit target)
        {
            if (target == null)
            {
                Debug.LogError($"[{nameof(CombatUIManager)}] Cannot inspect a null unit.", this);
                return;
            }

            if (inspectionPanel == null || unitDetailView == null)
            {
                Debug.LogError($"[{nameof(CombatUIManager)}] Assign the inspection panel and its " +
                               $"{nameof(UnitDetailView)}.", this);
                return;
            }

            // Bind first: if it fails the panel keeps its previous state instead of showing stale data.
            if (unitDetailView.Bind(target, target.Inventory != null ? target.Inventory.ToSnapshot() : null))
                inspectionPanel.SetActive(true);
        }

        private void HideInspectionPanel()
        {
            if (inspectionPanel != null) inspectionPanel.SetActive(false);
        }

        /// <summary>Point above the unit's defense slot, so the cursor stays put while the unit
        /// moves to its attack position. Renderer bounds provide a model-size-aware height offset.</summary>
        private Vector3 GetCursorAnchor(Unit target)
        {
            Bounds bounds = default;
            bool hasBounds = false;

            foreach (Renderer renderer in target.GetComponentsInChildren<Renderer>())
            {
                if (!renderer.enabled) continue;

                if (!hasBounds) { bounds = renderer.bounds; hasBounds = true; }
                else bounds.Encapsulate(renderer.bounds);
            }

            Transform defenseAnchor = GetDefenseAnchor(target);
            Vector3 basePosition = defenseAnchor != null
                ? defenseAnchor.position
                : target.transform.position;

            if (!hasBounds)
                return basePosition + Vector3.up * (1f + cursorHeightPadding);

            float heightAboveUnit = bounds.max.y - target.transform.position.y;
            return basePosition + Vector3.up * (heightAboveUnit + cursorHeightPadding);
        }

        private Transform GetDefenseAnchor(Unit unit)
        {
            if (combat == null || unit == null || unit.Slot is not COMBAT_SLOT slot)
                return null;

            SlotAnchors anchors = unit.Team == UNIT_TEAM.Ally
                ? combat.alliesDefense
                : combat.enemiesDefense;
            return anchors.Get(slot);
        }

        private Vector3 GetCursorPosition(Unit target)
        {
            Vector3 anchor = GetCursorAnchor(target);

            // World-space cursor (any non-UI object): use the anchor as is.
            if (cursor.transform is not RectTransform rect)
                return anchor;

            Camera cam = worldCamera != null ? worldCamera : Camera.main;
            if (cam == null)
            {
                Debug.LogError($"[{nameof(CombatUIManager)}] No camera to place the cursor. " +
                            "Assign worldCamera or tag the CombatStage camera as MainCamera.");
                return rect.position; // stay where it is instead of jumping to garbage coordinates
            }

            Vector2 screenPoint = cam.WorldToScreenPoint(anchor);
            Canvas canvas = rect.GetComponentInParent<Canvas>().rootCanvas;

            if (canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                return screenPoint;

            // Screen Space - Camera / World Space: convert through the canvas plane.
            RectTransformUtility.ScreenPointToWorldPointInRectangle(
                rect.parent as RectTransform, screenPoint, canvas.worldCamera, out Vector3 worldPoint);
            return worldPoint;
        }

        private void HideCursor()
        {
            cursorTween?.Kill();
            if (cursor != null) cursor.SetActive(false);
        }

        private void HandleCombatStart(IReadOnlyList<Unit> roster)
        {
            foreach (UnitHudBar bar in allyBars)
                if (bar != null) Destroy(bar.gameObject);
            allyBars.Clear();

            if (allyBarPrefab == null || allyBarsContainer == null)
            {
                Debug.LogError($"[{nameof(CombatUIManager)}] Assign the ally bar prefab and container.", this);
                return;
            }

            foreach (COMBAT_SLOT slot in SlotDisplayOrder)
                foreach (Unit unit in roster)
                {
                    if (unit.Team != UNIT_TEAM.Ally || unit.Slot != slot) continue;

                    UnitHudBar bar = Instantiate(allyBarPrefab, allyBarsContainer, false);
                    bar.Bind(unit);
                    allyBars.Add(bar);
                }
        }

        private void HandleUnitKilled(Unit unit)
        {
            if (unit == cursorTarget) RefreshEnemyBar();
        }

        /// <summary>The enemy bar exists only during an ally turn, while the cursor is on a living enemy.</summary>
        private void RefreshEnemyBar()
        {
            if (enemyTargetBar == null) return;

            bool show = allyTurnActive && cursorTarget != null &&
                        cursorTarget.IsAlive && cursorTarget.Team == UNIT_TEAM.Enemy;

            if (show) enemyTargetBar.Bind(cursorTarget);
            else enemyTargetBar.Unbind();
        }

        private void HandleSlotChanged(Unit unit, COMBAT_SLOT from, COMBAT_SLOT to)
        {
            if (unit.Team == UNIT_TEAM.Ally) ReorderAllyBars();
        }

        /// <summary>Sorts the ally bars by the current slot of their Unit (Left, Mid, Right).
        /// Ties keep their current order.</summary>
        private void ReorderAllyBars()
        {
            var sorted = allyBars.OrderBy(b => SlotIndex(b.Unit)).ToList(); // stable: ties keep their order
            allyBars.Clear();
            allyBars.AddRange(sorted);

            for (int i = 0; i < allyBars.Count; i++)
                allyBars[i].transform.SetSiblingIndex(i);
        }

        private static int SlotIndex(Unit unit) =>
            unit.Slot.HasValue
                ? System.Array.IndexOf(SlotDisplayOrder, unit.Slot.Value)
                : SlotDisplayOrder.Length;

        // ── Hold indicators ───────────────────────────────────────────────────

        private void HandleHoldStarted(InputAction action, float duration)
        {
            // An ultimate that cannot be cast (not enough SP) shows no charge fill.
            if (activeUltimate != null && !activeUltimate.IsUsable &&
                action == InputManager.Instance.Combat.CastUltimate)
                return;

            Image fill = FillFor(action);
            if (fill == null) return;

            KillHold(fill);
            fill.fillAmount = 0f;
            fill.gameObject.SetActive(true);

            holdTweens[fill] = DOTween.To(() => fill.fillAmount, v => fill.fillAmount = v, 1f, duration)
                .SetEase(Ease.Linear)
                .SetLink(fill.gameObject)
                .OnComplete(() => HideHold(fill));
        }

        private void HandleHoldCanceled(InputAction action)
        {
            Image fill = FillFor(action);
            if (fill != null) HideHold(fill);
        }

        private Image FillFor(InputAction action)
        {
            var input = InputManager.Instance.Combat;

            if (action == input.Flee) return holdFill;

            // The ultimate charges on its own button; the shared fill stays as a fallback.
            if (action == input.CastUltimate)
                return activeUltimate != null ? activeUltimate.HoldFill : holdFill;

            return null;
        }

        private void HideHold(Image fill)
        {
            KillHold(fill);
            fill.fillAmount = 0f;
            fill.gameObject.SetActive(false);
        }

        private void KillHold(Image fill)
        {
            if (holdTweens.Remove(fill, out Tween tween))
                tween.Kill();
        }

        private void HideAllHolds()
        {
            foreach (Image fill in new List<Image>(holdTweens.Keys))
                HideHold(fill);

            // Also covers the shared fill left active in the scene at design time.
            if (holdFill != null) holdFill.gameObject.SetActive(false);
        }

        private void BindUltimateButton(Unit actor, CombatPanelUI panel)
        {
            Debug.Log($"[Ultimate] Bind called for {actor.Name}");
            activeUltimate = null;

            UltimateButtonView button = panel?.ultimateButton;
            if (button == null)
            {
                Debug.LogWarning("[Ultimate] This slot's panel has no Ultimate Button assigned.");
                return;
            }

            ActionSO ultimate = actor.Ultimate;
            Debug.Log($"[Ultimate] {actor.Name} ultimate = {(ultimate != null ? ultimate.actionName : "NULL")}");

            button.gameObject.SetActive(ultimate != null); // no ultimate, no button
            if (ultimate == null) return;

            int cost = actor.GetEffectiveSpCost(ultimate);
            button.Bind(ultimate.actionName, cost.ToString(), ultimate.localizedDescription, actor.SP >= cost);
            activeUltimate = button;
        }

        private void HandleUltimateTapped()
        {
            Debug.Log($"[Ultimate] Tap received. activeUltimate = {(activeUltimate != null ? "set" : "NULL")}");
            if (activeUltimate != null)
                activeUltimate.ToggleDescription();
        }
        
        private void HandleSkillsMenuOpened(Unit actor, IReadOnlyList<ActionSO> skills, int index)
        {
            if (activeUltimate != null)
                activeUltimate.SetSelected(false); 
        }
    }
}