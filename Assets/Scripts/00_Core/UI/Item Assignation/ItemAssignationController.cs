using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Interactions;
using UnityEngine.SceneManagement;
using Core.CombatSystem.ItemSystem;
using Core.CombatSystem.Units;
using PlantsPathCo.DialogueSystem;

namespace Core.UI
{
    /// <summary>
    /// Out-of-combat item assignment (chests, shops, quest rewards). Owns the flow: waits for dialogue,
    /// locks the game, loads the stage scene, switches to the UI input map, feeds the session from the
    /// player's input and tells the view what to draw. The rules live in <see cref="ItemAssignmentSession"/>;
    /// the visuals in the view.
    ///
    /// Flow (UI map):
    ///   Items row:      Navigate (left/right) moves the selection, Confirm picks the item up.
    ///   Characters row: Navigate moves between characters, Confirm gives them the item, CancelBack drops it.
    ///   CancelBack on the items row undoes the last assignment (or leaves, if allowed).
    ///   SetItems (hold it in the asset) finishes and closes the panel.
    /// </summary>
    public class ItemAssignationController : MonoBehaviour
    {
        public static ItemAssignationController Instance { get; private set; }

        [Header("--- View ---")]
        [Tooltip("Scene loaded additively while the panel is open; the view is found inside it automatically " +
                 "(no reference to assign). It must be in the Build Settings. If it is already loaded it is reused " +
                 "and left loaded. Leave empty to search the loaded scenes for a view instead.")]
        [SerializeField] private string stageSceneName = "ItemAssignationStage";
        [Tooltip("Optional fallback for a view that lives in this same scene. Not needed with a stage scene: " +
                 "a view in another scene cannot be assigned here, the controller finds it by itself.")]
        [SerializeField] private ItemAssignationView view;

        [Header("--- Sources ---")]
        [SerializeField] private ItemCatalog itemCatalog;

        [Header("--- Behaviour ---")]
        [Tooltip("If true, the player can finish (or leave with Cancel when nothing is assigned) while some " +
                 "items remain unassigned. Those items are returned to the caller. Use it for chests.")]
        [SerializeField] private bool allowLeaveItems;

        [Header("--- Input ---")]
        [SerializeField, Range(0.1f, 0.9f)] private float stickThreshold = 0.5f;

        private ItemAssignationView activeView;
        private ItemAssignmentSession session;
        private Action<List<ItemSO>> onClosed;
        private INPUTACTION_MAP? mapBefore;
        private bool opening;
        private bool handOver;
        private bool isOpen;
        private bool closing;
        private bool stageLoaded;
        private bool frozen;
        private bool holding;
        private float holdStart;
        private float holdDuration;
        private int lastDirection;
        private int lastVertical;
        private int inspectIndex;

        private AssignFocus focus;
        private int hoveredSlot = -1;

        // Input hint pills (rebuilt on every open so rebinding is respected).
        private readonly List<InputHint> hints = new();
        private InputHint navigateHint;
        private InputHint inspectHint;
        private InputHint confirmHint;
        private InputHint backHint;
        private InputHint finishHint;

        private bool UsesStageScene => !string.IsNullOrEmpty(stageSceneName);

        public bool IsOpen => isOpen || opening || closing;

        /// <summary>
        /// Static shortcut for other scripts (chests, shops, dialogue actions).
        /// False if there is no controller in the scene or it cannot open right now.
        /// </summary>
        public static bool TryOpen(IEnumerable<ItemSO> items, Action<List<ItemSO>> closed = null)
        {
            if (Instance == null)
            {
                Debug.LogError($"[{nameof(ItemAssignationController)}] No controller in the scene.");
                return false;
            }

            return Instance.Open(items, closed);
        }

        /// <summary>
        /// Asks the player which party member gives away each item. Opens during a dialogue.
        /// <paramref name="closed"/> gets true if the items were removed, false if cancelled.
        /// </summary>
        public static bool TryOpenHandOver(IReadOnlyList<ItemSO> items, Action<bool> closed)
        {
            if (Instance == null)
            {
                Debug.LogError($"[{nameof(ItemAssignationController)}] No controller in the scene.");
                return false;
            }

            if (!Instance.PartyHas(items))
            {
                Debug.LogWarning($"[{nameof(ItemAssignationController)}] The active party doesn't hold the requested items.");
                return false;
            }

            return Instance.Open(items, leftover => closed?.Invoke(leftover.Count == 0), true);
        }

        private bool PartyHas(IReadOnlyList<ItemSO> items)
        {
            AllyParty party = GameManager.Instance != null ? GameManager.Instance.party : null;
            if (party == null) return false;

            var needed = new Dictionary<ItemSO, int>();
            foreach (ItemSO item in items)
            {
                needed.TryGetValue(item, out int count);
                needed[item] = count + 1;
            }

            foreach (AssignTarget target in BuildTargets(party))
            {
                if (target == null) continue;

                foreach ((ItemSO item, int quantity) in target.GetStacks())
                    if (needed.ContainsKey(item)) needed[item] -= quantity;
            }

            foreach (int missing in needed.Values)
                if (missing > 0) return false;

            return true;
        }

        // ── Lifecycle ─────────────────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
        }

        private void Start()
        {
            if (view != null) view.Hide();
        }

        private void Update()
        {
            if (!holding || activeView == null) return;

            float progress = holdDuration > 0f ? (Time.unscaledTime - holdStart) / holdDuration : 1f;
            activeView.SetHoldProgress(Mathf.Clamp01(progress));
        }

        private void OnDisable()
        {
            UnsubscribeInput();

            Unfreeze();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ── Public API ────────────────────────────────────────────────────────

        /// <summary>
        /// Opens the assignment UI for the active party. If a dialogue is running (e.g. called from a
        /// dialogue action) it waits for it to end, so DialogueManager does not restore the previous
        /// input map on top of this UI.
        /// </summary>
        /// <param name="closed">Receives the items that were NOT assigned (empty = all assigned).</param>
        /// <returns>False if already open, nothing to offer, or there is no party/view.</returns>
        public bool Open(IEnumerable<ItemSO> items, Action<List<ItemSO>> closed = null) => Open(items, closed, false);

        private bool Open(IEnumerable<ItemSO> items, Action<List<ItemSO>> closed, bool isHandOver)
        {
            if (IsOpen) return false;

            if (!UsesStageScene && view == null)
            {
                Debug.LogError($"[{nameof(ItemAssignationController)}] No stage scene or view assigned.", this);
                return false;
            }

            if (GameManager.Instance == null || GameManager.Instance.party == null)
            {
                Debug.LogError($"[{nameof(ItemAssignationController)}] No GameManager.party available.", this);
                return false;
            }

            var list = new List<ItemSO>();
            foreach (ItemSO item in items)
                if (item != null) list.Add(item);

            if (list.Count == 0) return false;

            opening = true;
            handOver = isHandOver;
            StartCoroutine(OpenRoutine(list, closed));
            return true;
        }

        // ── Open / close ──────────────────────────────────────────────────────

        private IEnumerator OpenRoutine(List<ItemSO> items, Action<List<ItemSO>> callback)
        {
            // A hand-over happens in the middle of a (suspended) dialogue, so it doesn't wait.
            while (!handOver && DialogueManager.Instance != null && DialogueManager.Instance.IsTalking)
                yield return null;

            yield return null; // let DialogueManager finish restoring its map and clock

            AllyParty party = GameManager.Instance != null ? GameManager.Instance.party : null;
            InputManager input = InputManager.Instance;
            if (party == null || input == null)
            {
                opening = false;
                callback?.Invoke(new List<ItemSO>(items));
                yield break;
            }

            // Lock the game while the stage loads: no input, clock frozen.
            if (input.CurrentMap != INPUTACTION_MAP.UI) mapBefore = input.CurrentMap;
            input.ChangeActionMap(INPUTACTION_MAP.Empty);
            Freeze();

            activeView = view;
            if (UsesStageScene) yield return LoadStage();

            // Last resort: a view that is already in any loaded scene (e.g. the player's scene).
            if (activeView == null)
                activeView = FindFirstObjectByType<ItemAssignationView>(FindObjectsInactive.Include);

            if (activeView == null)
            {
                yield return UnloadStage();
                RestoreMap();
                Unfreeze();
                opening = false;
                callback?.Invoke(new List<ItemSO>(items));
                yield break;
            }

            // If anything in the view or session throws while opening, give the game back instead of leaving
            // it frozen with the input map empty.
            bool started;
            try
            {
                Begin(items, callback, party);
                started = true;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
                started = false;
            }

            if (started) yield break;

            CleanupFailedOpen();
            yield return UnloadStage();
            RestoreMap();
            Unfreeze();
            opening = false;
            callback?.Invoke(new List<ItemSO>(items));
        }

        private void CleanupFailedOpen()
        {
            UnsubscribeInput();
            holding = false;

            if (session != null)
            {
                session.OnChanged -= Refresh;
                session = null;
            }

            isOpen = false;
            onClosed = null;

            if (activeView == null) return;

            try { activeView.Hide(); }
            catch (Exception exception) { Debug.LogException(exception, this); }
        }

        private IEnumerator LoadStage()
        {
            // Already loaded (opened in the editor, or kept by another system): reuse it and never unload it.
            Scene existing = SceneManager.GetSceneByName(stageSceneName);
            if (existing.IsValid() && existing.isLoaded)
            {
                activeView = FindViewInScene(existing);
                yield break;
            }

            AsyncOperation load = SceneManager.LoadSceneAsync(stageSceneName, LoadSceneMode.Additive);
            if (load == null)
            {
                Debug.LogError($"[{nameof(ItemAssignationController)}] Could not load scene '{stageSceneName}'. " +
                               "Is it in the Build Settings?", this);
                activeView = null;
                yield break;
            }

            stageLoaded = true;
            while (!load.isDone) yield return null;

            activeView = FindViewInScene(SceneManager.GetSceneByName(stageSceneName));
            if (activeView == null)
                Debug.LogError($"[{nameof(ItemAssignationController)}] Scene '{stageSceneName}' has no ItemAssignationView.", this);
        }

        private static ItemAssignationView FindViewInScene(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return null;

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                ItemAssignationView found = root.GetComponentInChildren<ItemAssignationView>(true);
                if (found != null) return found;
            }

            return null;
        }

        private IEnumerator UnloadStage()
        {
            if (UsesStageScene) activeView = null;
            if (!stageLoaded) yield break;

            stageLoaded = false;
            AsyncOperation unload = SceneManager.UnloadSceneAsync(stageSceneName);
            if (unload == null) yield break;

            while (!unload.isDone) yield return null;
        }

        private void Begin(List<ItemSO> items, Action<List<ItemSO>> callback, AllyParty party)
        {
            opening = false;

            session = new ItemAssignmentSession(items, BuildTargets(party), !handOver && allowLeaveItems, handOver);
            session.OnChanged += Refresh;
            onClosed = callback;
            lastDirection = 0;
            lastVertical = 0;
            inspectIndex = 0;
            focus = handOver ? AssignFocus.Characters : AssignFocus.Items;
            hoveredSlot = handOver ? FirstGiverSlot() : FirstTargetSlot();
            BuildHints();

            isOpen = true;
            activeView.Show();
            Refresh();
            ApplyFocus();

            InputManager.Instance.ChangeActionMap(INPUTACTION_MAP.UI);

            SubscribeInput();
        }

        // One target per party slot (left / mid / right); null when the slot has no member.
        private AssignTarget[] BuildTargets(AllyParty party)
        {
            var targets = new AssignTarget[AllyParty.MaxMembers];

            for (int i = 0; i < targets.Length; i++)
            {
                if (i >= party.ActiveCount) continue;

                PartyMemberData member = party.Members[i];
                if (member == null || member.definition == null) continue;

                UnitDefinitionSO definition = member.definition;
                targets[i] = new AssignTarget
                {
                    Name = definition.unitName,
                    portrait = definition.partyPortrait != null ? definition.partyPortrait : definition.portrait,
                    stageModel = definition.stageModel,
                    GetStacks = () => PartyItems.GetStacks(member, itemCatalog),
                    Add = item => PartyItems.Add(member, item),
                    Remove = item => PartyItems.Remove(member, item)
                };
            }

            return targets;
        }

        private void Close(List<ItemSO> leftover)
        {
            if (!isOpen) return;
            isOpen = false;
            closing = true;

            UnsubscribeInput();
            StopHold();

            session.OnChanged -= Refresh;
            session = null;
            focus = AssignFocus.Items;
            hoveredSlot = -1;
            activeView.Hide();

            RestoreMap();

            StartCoroutine(CloseRoutine(leftover));
        }

        private IEnumerator CloseRoutine(List<ItemSO> leftover)
        {
            // Two frames so the camera cut back to the game is applied before the stage disappears.
            yield return null;
            yield return null;

            yield return UnloadStage();

            Unfreeze();
            closing = false;

            Action<List<ItemSO>> callback = onClosed;
            onClosed = null;
            callback?.Invoke(leftover);
        }

        private void RestoreMap()
        {
            if (InputManager.Instance != null)
                InputManager.Instance.ChangeActionMap(mapBefore ?? INPUTACTION_MAP.Dungeon);
            mapBefore = null;
        }

        private void Refresh()
        {
            if (session == null || activeView == null) return;

            activeView.Render(session);
            UpdateHints();
        }

        // Tells the view which row is active and refreshes the hints that depend on it.
        private void ApplyFocus()
        {
            if (session == null || activeView == null) return;

            // The camera follows a character in every focus except the item bar.
            activeView.SetFocus(focus, focus != AssignFocus.Items ? hoveredSlot : -1);
            activeView.SetInspected(focus == AssignFocus.InspectItems ? inspectIndex : -1, InspectedItem());
            UpdateHints();
        }

        // ── Inspecting ────────────────────────────────────────────────────────

        // Visible objects of the hovered character (same list and order the stage draws).
        private int InspectableCount() =>
            hoveredSlot >= 0 ? AssignmentStacks.Visible(session, hoveredSlot).Count : 0;

        private ItemSO InspectedItem()
        {
            if (focus != AssignFocus.InspectItems || hoveredSlot < 0) return null;

            List<(ItemSO item, int quantity)> stacks = AssignmentStacks.Visible(session, hoveredSlot);
            return inspectIndex >= 0 && inspectIndex < stacks.Count ? stacks[inspectIndex].item : null;
        }

        // Item bar -> party (no item in hand).
        private void EnterInspect()
        {
            if (session.IsHandOver || CountTargets() == 0) return;

            if (hoveredSlot < 0 || session.GetTarget(hoveredSlot) == null) hoveredSlot = FirstTargetSlot();

            focus = AssignFocus.Inspect;
            ApplyFocus();
        }

        // Party -> the hovered character's objects.
        private void EnterInspectItems()
        {
            if (InspectableCount() == 0) return;

            inspectIndex = 0;
            focus = AssignFocus.InspectItems;
            ApplyFocus();
        }

        // ── Targets ───────────────────────────────────────────────────────────

        private int FirstTargetSlot()
        {
            for (int i = 0; i < session.SlotCount; i++)
                if (session.GetTarget(i) != null) return i;

            return -1;
        }

        private int FirstGiverSlot()
        {
            for (int i = 0; i < session.SlotCount; i++)
                if (session.CanAssign(i)) return i;

            return FirstTargetSlot();
        }

        private int CountTargets()
        {
            int count = 0;
            for (int i = 0; i < session.SlotCount; i++)
                if (session.GetTarget(i) != null) count++;

            return count;
        }

        // Next occupied slot in that direction; stays put at the ends of the row.
        private int StepTargetSlot(int from, int direction)
        {
            for (int i = from + direction; i >= 0 && i < session.SlotCount; i += direction)
                if (session.GetTarget(i) != null) return i;

            return from;
        }

        // ── Input hints ───────────────────────────────────────────────────────

        private void BuildHints()
        {
            var map = InputManager.Instance.UI;

            hints.Clear();

            navigateHint = new InputHint { key = KeyOf(map.Navigate), label = "Select item", action = map.Navigate, horizontal = true };
            hints.Add(navigateHint);

            inspectHint = new InputHint { key = KeyOf(map.Navigate), label = "Party", action = map.Navigate };
            if (!session.IsHandOver) hints.Add(inspectHint); // vertical glyphs: up/down

            confirmHint = new InputHint { key = KeyOf(map.Confirm), label = "Pick up", action = map.Confirm };
            hints.Add(confirmHint);

            backHint = new InputHint { key = KeyOf(map.CancelBack), label = "Undo", action = map.CancelBack };
            hints.Add(backHint);

            finishHint = new InputHint { key = KeyOf(map.SetItems), label = "Hold to finish", action = map.SetItems };
            if (!session.IsHandOver) hints.Add(finishHint); // a hand-over finishes on the last pick
        }

        // Dims the pills whose action would do nothing right now.
        private void UpdateHints()
        {
            if (session == null || activeView == null) return;

            bool carrying = focus == AssignFocus.Characters;
            bool browsing = focus == AssignFocus.Inspect || focus == AssignFocus.InspectItems;

            switch (focus)
            {
                case AssignFocus.Characters:
                case AssignFocus.Inspect:
                    navigateHint.label = "Select character";
                    navigateHint.enabled = CountTargets() > 1;
                    break;
                case AssignFocus.InspectItems:
                    navigateHint.label = "Select object";
                    navigateHint.enabled = InspectableCount() > 1;
                    break;
                default:
                    navigateHint.label = "Select item";
                    navigateHint.enabled = session.Unassigned.Count > 1;
                    break;
            }

            // Up from the bar opens the party; up again opens the character's objects.
            inspectHint.label = focus == AssignFocus.Inspect ? "Objects" : "Party";
            inspectHint.enabled = focus == AssignFocus.Items ? CountTargets() > 0
                                : focus == AssignFocus.Inspect && InspectableCount() > 0;

            confirmHint.label = carrying ? "Assign" : "Pick up";
            confirmHint.enabled = carrying || (!browsing && session.Unassigned.Count > 0);

            bool canLeave = session.AllowLeave && !session.HasAssignments;
            backHint.label = carrying || browsing ? "Back" : canLeave ? "Leave" : "Undo";
            backHint.enabled = carrying || browsing || session.HasAssignments || session.AllowLeave;

            finishHint.enabled = session.CanConfirm;

            if (session.IsHandOver)
            {
                confirmHint.label = "Give";
                confirmHint.enabled = session.CanAssign(hoveredSlot);
                backHint.label = session.HasAssignments ? "Undo" : "Cancel";
                backHint.enabled = true;
            }

            activeView.SetHints(hints);
        }

        // Binding text as the Input System shows it; only the first one when there are several (keyboard | pad).
        private static string KeyOf(InputAction action)
        {
            string text = action.GetBindingDisplayString(InputBinding.DisplayStringOptions.DontIncludeInteractions);
            int separator = text.IndexOf(" | ", StringComparison.Ordinal);
            return separator >= 0 ? text.Substring(0, separator) : text;
        }

        // ── Actions ───────────────────────────────────────────────────────────

        private void PickUpSelected()
        {
            if (session.Unassigned.Count == 0) return;

            int slot = hoveredSlot >= 0 && session.GetTarget(hoveredSlot) != null ? hoveredSlot : FirstTargetSlot();
            if (slot < 0) return; // nobody to give it to

            hoveredSlot = slot;
            focus = AssignFocus.Characters;
            ApplyFocus();
        }

        private void AssignToHovered()
        {
            if (hoveredSlot < 0) return;

            int before = session.Unassigned.Count;
            session.Assign(hoveredSlot);
            if (session.Unassigned.Count >= before) return; // the session refused it: stay on the characters

            if (session.IsHandOver)
            {
                if (session.Unassigned.Count == 0) { TryFinish(); return; }
                hoveredSlot = FirstGiverSlot();
            }
            else focus = AssignFocus.Items;

            ApplyFocus();
        }

        private void TryFinish()
        {
            if (!isOpen) return;

            if (!session.TryCommit(out List<ItemSO> leftover))
            {
                Debug.Log($"[{nameof(ItemAssignationController)}] Assign every item before continuing.");
                return;
            }

            Close(leftover);
        }

        // Characters row: drop the item. Items row: undo the last assignment, or leave when allowed.
        private void Cancel()
        {
            if (!isOpen) return;

            if (session.IsHandOver)
            {
                if (!session.Undo()) Close(new List<ItemSO>(session.Offered));
                else ApplyFocus();
                return;
            }

            // Browsing: back one level (objects -> party -> item bar).
            if (focus == AssignFocus.InspectItems)
            {
                focus = AssignFocus.Inspect;
                ApplyFocus();
                return;
            }

            if (focus == AssignFocus.Inspect)
            {
                focus = AssignFocus.Items;
                ApplyFocus();
                return;
            }

            if (focus == AssignFocus.Characters)
            {
                focus = AssignFocus.Items;
                ApplyFocus();
                return;
            }

            if (session.Undo()) return;

            if (session.AllowLeave) Close(new List<ItemSO>(session.Offered));
        }

        // ── Input ─────────────────────────────────────────────────────────────

        private void SubscribeInput()
        {
            var input = InputManager.Instance.UI;

            input.Navigate.performed += OnNavigate; // PassThrough: also fires when the value returns to zero

            input.Confirm.performed += OnConfirm;
            input.CancelBack.performed += OnCancel;

            // SetItems: add a Hold interaction in the asset to get the progress bar; as a plain press it finishes at once.
            input.SetItems.started += OnFinishStarted;
            input.SetItems.performed += OnFinishPerformed;
            input.SetItems.canceled += OnFinishCanceled;
        }

        private void UnsubscribeInput()
        {
            if (InputManager.Instance == null) return; // can be gone first when the app closes

            var input = InputManager.Instance.UI;

            input.Navigate.performed -= OnNavigate;

            input.Confirm.performed -= OnConfirm;
            input.CancelBack.performed -= OnCancel;

            input.SetItems.started -= OnFinishStarted;
            input.SetItems.performed -= OnFinishPerformed;
            input.SetItems.canceled -= OnFinishCanceled;
        }

        private void OnNavigate(InputAction.CallbackContext context)
        {
            // Edge detection per axis: a held stick/key fires performed repeatedly, only a fresh push counts.
            // A diagonal counts as its dominant axis.
            Vector2 value = context.ReadValue<Vector2>();

            int horizontal = 0;
            int vertical = 0;
            if (Mathf.Abs(value.x) >= Mathf.Abs(value.y)) horizontal = AxisStep(value.x); // right = next
            else vertical = AxisStep(value.y);                                            // up = +1

            bool newHorizontal = horizontal != 0 && horizontal != lastDirection;
            bool newVertical = vertical != 0 && vertical != lastVertical;
            lastDirection = horizontal;
            lastVertical = vertical;

            if (!isOpen) return;

            if (newHorizontal) NavigateHorizontal(horizontal);
            else if (newVertical) NavigateVertical(vertical);
        }

        private int AxisStep(float value) => value > stickThreshold ? 1 : value < -stickThreshold ? -1 : 0;

        private void NavigateHorizontal(int direction)
        {
            switch (focus)
            {
                case AssignFocus.Items:
                    session.MoveSelection(direction);
                    break;

                case AssignFocus.InspectItems:
                {
                    int index = Mathf.Clamp(inspectIndex + direction, 0, Mathf.Max(0, InspectableCount() - 1));
                    if (index == inspectIndex) break;

                    inspectIndex = index;
                    ApplyFocus();
                    break;
                }

                default: // Characters, Inspect
                {
                    int slot = StepTargetSlot(hoveredSlot, direction);
                    if (slot == hoveredSlot) break;

                    hoveredSlot = slot;
                    inspectIndex = 0;
                    ApplyFocus();
                    break;
                }
            }
        }

        // Up goes deeper (item bar -> party -> objects), down comes back. Not available while carrying or in a hand-over.
        private void NavigateVertical(int direction)
        {
            if (session.IsHandOver) return;

            switch (focus)
            {
                case AssignFocus.Items:
                    if (direction > 0) EnterInspect();
                    break;

                case AssignFocus.Inspect:
                    if (direction > 0)
                    {
                        EnterInspectItems();
                    }
                    else
                    {
                        focus = AssignFocus.Items;
                        ApplyFocus();
                    }
                    break;

                case AssignFocus.InspectItems:
                    if (direction < 0)
                    {
                        focus = AssignFocus.Inspect;
                        ApplyFocus();
                    }
                    break;
            }
        }

        private void OnConfirm(InputAction.CallbackContext context)
        {
            if (!isOpen) return;

            if (focus == AssignFocus.Items) PickUpSelected();
            else if (focus == AssignFocus.Characters) AssignToHovered();
        }

        private void OnCancel(InputAction.CallbackContext context) => Cancel();

        private void OnFinishStarted(InputAction.CallbackContext context)
        {
            if (!isOpen || !session.CanConfirm) return;

            holdDuration = GetHoldDuration(context);
            holdStart = Time.unscaledTime;
            holding = true;
        }

        private void OnFinishPerformed(InputAction.CallbackContext context)
        {
            StopHold();
            TryFinish();
        }

        private void OnFinishCanceled(InputAction.CallbackContext context) => StopHold();

        private void StopHold()
        {
            holding = false;
            if (activeView != null) activeView.SetHoldProgress(0f);
        }

        private static float GetHoldDuration(InputAction.CallbackContext context)
        {
            float duration = context.interaction is HoldInteraction hold ? hold.duration : 0f;

            // Fully qualified on purpose: the generated "InputSystem" namespace shadows the class name.
            return duration > 0f
                ? duration
                : UnityEngine.InputSystem.InputSystem.settings.defaultHoldTime;
        }

        private void Freeze()
        {
            if (frozen || GameManager.Instance == null) return;

            GameManager.Instance.RequestFreeze(this);
            frozen = true;
        }

        private void Unfreeze()
        {
            if (!frozen) return;

            if (GameManager.Instance != null)
                GameManager.Instance.ReleaseFreeze(this);
            frozen = false;
        }
    }
}