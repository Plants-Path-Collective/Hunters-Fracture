using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Interactions;
using Core.CombatSystem.Units;
using Core.CombatSystem.SkillSystem;
using Core.CombatSystem.Backpack;
using Core.CombatSystem.StatusSystem;
using Core.UI.Combat;
using InputSystem;
using JetBrains.Annotations;

namespace Core.CombatSystem
{
    /// <summary>
    /// Translates Combat action map input into CombatController / ActionResolver calls.
    /// Lives in CombatStage, so it is destroyed with the scene. It never enables or disables
    /// action maps: CombatTransition (or a SceneSetter) owns that.
    /// </summary>
    /// <remarks>
    /// Target-first flow: Locked (enemy turn / resolving) → Ready (ally's turn). While Ready, a
    /// target is always highlighted from the first frame of the turn; the stick moves it, and an
    /// action hotkey (Basic Attack) is applied to whatever is highlighted. Defend and Flee ignore it.
    /// </remarks>
    [RequireComponent(typeof(CombatController), typeof(ActionResolver))]
    public class CombatInputHandler : MonoBehaviour
    {
        private enum InputState { Locked, Ready }

        [Header("── Target Selection ───────────────────────────")]
        [Tooltip("Flip the stick direction. By default right (D) moves forward along the ring: " +
                "enemies left → right, then allies right → left.")]
        [SerializeField] private bool invertTargetDirection;
        [Tooltip("How far the stick must be pushed before it counts as one step left/right.")]
        [SerializeField, Range(0.1f, 0.9f)] private float stickThreshold = 0.5f;

        [Header("── Backpack ───────────────────────────")]
        [Tooltip("Pause after using an item, so the camera can return to the actor before the turn ends.")]
        [SerializeField, Min(0f)] private float itemTurnEndDelay = 0.8f;

        /// <summary>Fired when the backpack opens (true) or closes (false), with the current actor.</summary>
        public event Action<bool, Unit> OnBackpackToggled;

        /// <summary>Fired when the highlighted target changes. Null = highlight closed.</summary>
        public event Action<Unit> OnTargetChanged;

        /// <summary>A hold-to-confirm action started being held. The float is the hold duration in
        /// seconds (show the charge indicator).</summary>
        public event Action<InputAction, float> OnHoldStarted;

        /// <summary>The hold ended: released early, or finished (hide the charge indicator).</summary>
        public event Action<InputAction> OnHoldCanceled;

        /// <summary>Fired when the player requests inspection of the currently highlighted unit.</summary>
        public event Action<Unit> OnInspectUnit;

        private CombatController combat;
        private ActionResolver resolver;

        private InputState state = InputState.Locked;

        /// <summary>Every living unit of both sides in ring order (see CombatSlots.RingPosition).</summary>
        private List<Unit> targets = new();
        private int targetIndex;
        private int lastTargetDirection;

        /// <summary>Last highlighted ENEMY. The next ally turn starts on it if it is still alive, since
        /// Basic Attack (the most common action) can only hit enemies.</summary>
        private Unit lastEnemyTarget;
        private Unit lastAllyTarget;

        private Unit CurrentTarget =>
            targetIndex >= 0 && targetIndex < targets.Count ? targets[targetIndex] : null;

        /// <summary>An action was attempted on a target it cannot hit (e.g. Basic Attack on an ally).
        /// Hook for UI feedback; the turn is not spent.</summary>
        public event Action<Unit> OnTargetRejected;

        public event Action<Unit, IReadOnlyList<ActionSO>, int> OnSkillsMenuOpened; // actor, skills, highlighted index
        public event Action<int> OnSkillsMenuIndexChanged;
        public event Action OnSkillsMenuClosed;

        /// <summary>The ultimate key was pressed and released before the hold finished (a tap).
        /// Hook for UI that toggles the ultimate description.</summary>
        public event Action OnUltimateTapped;

        private bool skillsOpen;
        private bool ultimateHoldFinished;
        [ReadOnly] public bool backpackOpen;
        private int skillIndex;
        private int lastMenuDirection;

        private void Awake()
        {
            combat = GetComponent<CombatController>();
            resolver = GetComponent<ActionResolver>();
        }

        private void OnEnable()
        {
            if (InputManager.Instance == null)
            {
                Debug.LogError($"[{nameof(CombatInputHandler)}] InputManager.Instance is null. " +
                               "Is the GameManager present in the scene flow?");
                return;
            }

            var input = InputManager.Instance.Combat;

            input.BasicAttack.performed += OnBasicAttack;
            input.Defend.performed += OnDefend;
            input.Skills.performed += OnSkills;
            input.Backpack.performed += OnBackpack;
            input.Flee.performed += OnFlee;
            input.CastUltimate.performed += OnCastUltimate;
            input.MoveinSkillsBackpack.performed += OnMenuNavigate;
            input.MoveinSkillsBackpack.canceled += OnMenuNavigate;
            input.ConfirmAction.performed += OnConfirmAction;
            input.InspectUnit.performed += OnInspectUnitPerformed;

            input.TargetSelection.performed += OnTargetSelection;
            input.TargetSelection.canceled += OnTargetSelection; // resets the edge detection

            // ── Hold feedback ────────────────────────────────────────────
            // Needed only while these actions use the Hold interaction in the asset.
            // No-hold variant: remove "Hold" from them in InputSystem_Actions and delete this
            // block + the region below. The performed subscriptions above work unchanged
            // (they fire on press instead of after the hold).
            foreach (InputAction action in HoldActions(input))
            {
                action.started += OnHoldActionStarted;
                action.canceled += OnHoldActionCanceled;
            }

            combat.OnTurnStart += OnTurnStart;
            combat.OnCombatEnd += OnCombatEnd;
            combat.OnStatusApplied += OnStatusApplied;
            combat.OnFleeAttempt += OnFleeAttempt;
        }

        private void OnDisable()
        {
            if (combat != null)
            {
                combat.OnTurnStart -= OnTurnStart;
                combat.OnCombatEnd -= OnCombatEnd;
                combat.OnStatusApplied -= OnStatusApplied;
                combat.OnFleeAttempt -= OnFleeAttempt;
            }

            // InputManager is DontDestroyOnLoad and can be gone first when the app closes.
            if (InputManager.Instance == null) return;

            var input = InputManager.Instance.Combat;

            input.BasicAttack.performed -= OnBasicAttack;
            input.Defend.performed -= OnDefend;
            input.Skills.performed -= OnSkills;
            input.Backpack.performed -= OnBackpack;
            input.Flee.performed -= OnFlee;
            input.CastUltimate.performed -= OnCastUltimate;
            input.MoveinSkillsBackpack.performed -= OnMenuNavigate;
            input.MoveinSkillsBackpack.canceled -= OnMenuNavigate;
            input.ConfirmAction.performed -= OnConfirmAction;
            input.InspectUnit.performed -= OnInspectUnitPerformed;

            input.TargetSelection.performed -= OnTargetSelection;
            input.TargetSelection.canceled -= OnTargetSelection;

            foreach (InputAction action in HoldActions(input))
            {
                action.started -= OnHoldActionStarted;
                action.canceled -= OnHoldActionCanceled;
            }
        }

        // ── Turn flow ─────────────────────────────────────────────────────────

        private void OnTurnStart(Unit actor)
        {
            if (actor.Team == UNIT_TEAM.Ally)
                OpenTargetSelection(); // target-first: the highlight is up from the start of the turn
            else
                Lock(); // enemy turn: no player input
        }

        private void OnStatusApplied(StatusContext context)
        {
            if (context?.target == null || context.status == null)
                return;

            UIManager.Instance?.ShowCombatLog(
                $"{context.target.Name} is affected by {context.status.statusName}.");
        }

        private void OnFleeAttempt(FleeContext context)
        {
            if (context == null || context.team != UNIT_TEAM.Ally)
                return;

            UIManager.Instance?.ShowCombatLog(context.success
                ? "Escaped combat."
                : "Failed to flee.");
        }

        private void OnCombatEnd(COMBAT_OUTCOME outcome)
        {
            lastAllyTarget = null;
            lastEnemyTarget = null;
            Lock();
        }

        private void Lock()
        {
            CloseSkillsMenu();
            CloseBackpack();

            if (state == InputState.Ready)
                OnTargetChanged?.Invoke(null);


            targets.Clear();
            targetIndex = 0;
            state = InputState.Locked;
        }

        // ── Actions ───────────────────────────────────────────────────────────

        private void OnBasicAttack(InputAction.CallbackContext context)
        {
            Unit target = CurrentTarget;
            if (state == InputState.Locked || target == null) return;

            Unit actor = combat.CurrentActor;

            // The cursor can rest on any unit, but Basic Attack only hits enemies.
            if (target.Team == actor.Team)
            {
                OnTargetRejected?.Invoke(target);
                return;
            }

            // Lock BEFORE calling: EndTurn() runs synchronously inside ResolveAttack(), and the
            // next OnTurnStart (if it is an ally) must be the one that unlocks us again.
            Lock();

            // Invalid target (e.g. died in the meantime): reopen the highlight, keep the turn.
            if (!resolver.ResolveAttack(actor, target))
                OpenTargetSelection();
        }

        private void OnDefend(InputAction.CallbackContext context)
        {
            if (state == InputState.Locked) return;

            Unit actor = combat.CurrentActor;
            Lock(); // same reasoning as OnBasicAttack: Defend() ends the turn synchronously
            if (combat.Defend(actor))
                resolver.PlayDefendSfx(actor);
        }

        private void OnFlee(InputAction.CallbackContext context)
        {
            if (state == InputState.Locked) return;

            Unit actor = combat.CurrentActor;
            Lock(); // success ends the combat and failure ends the turn, both synchronously
            if (combat.Flee(actor))
                resolver.PlayFleeSfx(actor);
        }

        private void OnSkills(InputAction.CallbackContext context)
        {
            if (state == InputState.Locked) return;

            if (skillsOpen) CloseSkillsMenu();
            else OpenSkillsMenu();
        }

        private void OpenSkillsMenu()
        {
            Unit actor = combat.CurrentActor;
            if (actor == null || actor.Skills.Count == 0) return;

            skillsOpen = true;
            skillIndex = 0;
            OnSkillsMenuOpened?.Invoke(actor, actor.Skills, skillIndex);
        }

        private void CloseSkillsMenu()
        {
            if (!skillsOpen) return;

            skillsOpen = false;
            OnSkillsMenuClosed?.Invoke();
        }

        private void CloseBackpack()
        {
            if (!backpackOpen) return;

            backpackOpen = false;
            if (CombatUIManager.Instance != null)
                CombatUIManager.Instance.CloseBackpackPanel();

            OnBackpackToggled?.Invoke(false, combat.CurrentActor);
            OpenTargetSelection();
        }

        private void OnMenuNavigate(InputAction.CallbackContext context)
        {
            // Same edge detection as target selection, on the vertical axis (W/S, stick up/down).
            float y = context.ReadValue<Vector2>().y;
            int direction = y > stickThreshold ? -1 : y < -stickThreshold ? 1 : 0; // up = previous row

            bool isNewStep = direction != 0 && direction != lastMenuDirection;
            lastMenuDirection = direction;

            if (!isNewStep) return;

            if (skillsOpen)
            {
                Unit actor = combat.CurrentActor;
                if (actor == null || actor.Skills.Count == 0) return;

                int count = actor.Skills.Count;
                skillIndex = (skillIndex + direction + count) % count;
                OnSkillsMenuIndexChanged?.Invoke(skillIndex);
                return;
            }

            if (backpackOpen)
            {
                if (CombatUIManager.Instance == null) return;

                int count = PartyBackpack.Instance != null ? PartyBackpack.Instance.backpackSlots.Count : 0;
                if (count <= 0) return;

                int currentIndex = CombatUIManager.Instance.GetSelectedBackpackIndex();
                int nextIndex = (currentIndex + direction + count) % count;
                CombatUIManager.Instance.SelectBackpackSlotIndex(nextIndex);
            }
        }

        private void OnConfirmAction(InputAction.CallbackContext context)
        {
            if (state == InputState.Locked) return;

            if (skillsOpen)
            {
                Unit actor = combat.CurrentActor;
                if (actor == null || skillIndex < 0 || skillIndex >= actor.Skills.Count) return;

                UseSkill(actor.Skills[skillIndex]);
                return;
            }

            if (backpackOpen && CombatUIManager.Instance != null)
            {
                CombatUIManager.Instance.TryConsumeSelectedBackpackItem(this);
            }
        }

        private void OnInspectUnitPerformed(InputAction.CallbackContext context)
        {
            if (state != InputState.Ready || CurrentTarget == null) return;

            OnInspectUnit?.Invoke(CurrentTarget);
        }

        private void UseSkill(ActionSO action)
        {
            Unit actor = combat.CurrentActor;
            Unit target = CurrentTarget;

            int cost = actor.GetEffectiveSpCost(action);
            if (actor.SP < cost)
            {
                Debug.Log($"[{nameof(CombatInputHandler)}] Not enough SP for {action.actionName} ({actor.SP}/{cost}).");
                UIManager.Instance?.ShowCombatLog("Not enough SP to use that skill.");
                return;
            }

            // The cursor can rest on any unit, but each technique accepts its own kind of target.
            if (!resolver.IsValidTarget(actor, action, target))
            {
                OnTargetRejected?.Invoke(target);
                UIManager.Instance?.ShowCombatLog($"Cannot use {action.actionName} on that target.");
                return;
            }

            // Lock BEFORE calling: EndTurn() runs synchronously inside ResolveSkill().
            Lock();

            // Could not be used after all: reopen the highlight, keep the turn.
            if (resolver.ResolveSkill(actor, action, target))
                UIManager.Instance?.ShowCombatLog($"{action.actionName} used.");
            else
                OpenTargetSelection();
        }

        private void OnBackpack(InputAction.CallbackContext context)
        {
            if (state == InputState.Locked) return;

            if (CombatUIManager.Instance == null)
            {
                Debug.LogError($"[{nameof(CombatInputHandler)}] {nameof(CombatUIManager)}.Instance is null.");
                return;
            }

            if (skillsOpen) CloseSkillsMenu();

            if (backpackOpen)
            {
                CloseBackpack();
                return;
            }

            OpenTargetSelection(UNIT_TEAM.Ally);

            backpackOpen = true;
            CombatUIManager.Instance.OpenBackpackPanel();
            OnBackpackToggled?.Invoke(true, combat.CurrentActor);
        }

        public bool ConsumeSelectedItem(ConsumableSO consumable)
        {
            Unit actor = combat.CurrentActor;
            Unit target = CurrentTarget;

            if (state == InputState.Locked || actor == null || consumable == null)
                return false;

            if (target == null || target.Team != UNIT_TEAM.Ally)
            {
                Debug.LogWarning($"[{nameof(CombatInputHandler)}] Cannot consume '{consumable.name}' on a non-ally target.");
                UIManager.Instance?.ShowCombatLog("Cannot use a consumable on that target.");
                return false;
            }

            if (!PartyBackpack.Instance.TryConsume(actor, target, consumable))
            {
                UIManager.Instance?.ShowCombatLog($"Could not use {consumable.consumableName}.");
                return false;
            }

            UIManager.Instance?.ShowCombatLog($"{target.Name} used {consumable.consumableName}.");
            resolver.PlayBackpackSfx(actor);
            Lock(); // closes the backpack, which sends the camera back to the actor
            StartCoroutine(EndTurnAfterItem(actor));
            return true;
        }

        private IEnumerator EndTurnAfterItem(Unit actor)
        {
            yield return new WaitForSeconds(itemTurnEndDelay);

            if (combat.IsCombatActive && combat.CurrentActor == actor)
                combat.EndTurn();
        }

        private void OnCastUltimate(InputAction.CallbackContext context)
        {
            ultimateHoldFinished = true;

            if (state == InputState.Locked) return;

            ActionSO ultimate = combat.CurrentActor.Ultimate;
            if (ultimate == null)
            {
                Debug.Log($"[{nameof(CombatInputHandler)}] {combat.CurrentActor.Name} has no ultimate.");
                return;
            }

            UseSkill(ultimate);
        }

        // ── Target selection ──────────────────────────────────────────────────

        /// <summary>
        /// Builds the ring of living units and highlights one: the previous enemy target if it is
        /// still alive, otherwise the first enemy. Dead allies are left out until a DeadAlly target
        /// type exists (revive skills).
        /// </summary>
        private void OpenTargetSelection(UNIT_TEAM? team = null)
        {
            if (combat.CurrentActor == null) return;

            List<Unit> allies = AliveOf(UNIT_TEAM.Ally);
            List<Unit> enemies = AliveOf(UNIT_TEAM.Enemy);

            switch (team) {
                case UNIT_TEAM.Ally:
                    targets = AliveOf(UNIT_TEAM.Ally);
                    state = InputState.Ready;

                    if (targets.Count == 0)
                    {
                        OnTargetChanged?.Invoke(null);
                        return;
                    }

                    int remembered = lastAllyTarget != null ? targets.IndexOf(lastAllyTarget) : -1;
                    int firstAlly = targets.FindIndex(u => u.Team == UNIT_TEAM.Ally);

                    SetTarget(remembered >= 0 ? remembered : Mathf.Max(0, firstAlly));
                    break;

                case UNIT_TEAM.Enemy:
                    targets = AliveOf(UNIT_TEAM.Enemy);
                    break;

                default:
                    // One flat ring around the arena as seen from the camera: the enemy row left → right, then
                    // the ally row right → left, wrapping back to the first enemy.
                    targets = AliveOf(UNIT_TEAM.Enemy).Concat(AliveOf(UNIT_TEAM.Ally)).ToList();

                    state = InputState.Ready;

                    if (targets.Count == 0)
                    {
                        OnTargetChanged?.Invoke(null);
                        return;
                    }

                    int rememberedEnemy = lastEnemyTarget != null ? targets.IndexOf(lastEnemyTarget) : -1;
                    int firstEnemy = targets.FindIndex(u => u.Team == UNIT_TEAM.Enemy);

                    SetTarget(rememberedEnemy >= 0 ? rememberedEnemy : Mathf.Max(0, firstEnemy));
                    break;
            } 
        }

        private List<Unit> AliveOf(UNIT_TEAM team) =>
            combat.Roster
                .Where(u => u.Team == team && u.IsAlive)
                // Units without a slot (debug-only path) go last instead of silently disappearing.
                .OrderBy(u => u.Slot.HasValue ? CombatSlots.RingPosition(team, u.Slot.Value) : int.MaxValue)
                .ToList();

        private void SetTarget(int index)
        {
            targetIndex = index;
            Unit target = targets[index];

            if (target.Team == UNIT_TEAM.Ally) 
                 lastAllyTarget = target;

            else if (target.Team == UNIT_TEAM.Enemy)
                lastEnemyTarget = target;

            OnTargetChanged?.Invoke(target);
        }

        private void OnTargetSelection(InputAction.CallbackContext context)
        { 
            // Value action: a held stick fires performed repeatedly, so only a fresh push past the
            // threshold counts as one step (edge detection). canceled reads (0,0) and resets it.
            float x = context.ReadValue<Vector2>().x;
            int direction = x > stickThreshold ? 1 : x < -stickThreshold ? -1 : 0;

            bool isNewStep = direction != 0 && direction != lastTargetDirection;
            lastTargetDirection = direction;

            if (!isNewStep || state != InputState.Ready || targets.Count < 2) return;

            if (invertTargetDirection && !backpackOpen) direction = -direction;

            // Wraps around: the row is a ring.
            SetTarget((targetIndex + direction + targets.Count) % targets.Count);
        }

        // ── Hold feedback ─────────────────────────────────────────────────────
        #region HoldFeedback

        private static IEnumerable<InputAction> HoldActions(InputSystem_Actions.CombatActions input)
        {
            yield return input.BasicAttack;
            yield return input.Defend;
            yield return input.Skills;
            yield return input.Backpack;
            yield return input.Flee;
            yield return input.CastUltimate;
        }

        private void OnHoldActionStarted(InputAction.CallbackContext context)
        {
            // Tap
            if (context.action == InputManager.Instance.Combat.CastUltimate)
                    ultimateHoldFinished = false;

            if (state == InputState.Locked) return;
            OnHoldStarted?.Invoke(context.action, GetHoldDuration(context));
        }

        /// <summary>Reads the duration configured in the asset. HoldInteraction.duration is 0 when the
        /// binding does not override it, which means the project-wide default hold time.</summary>
        private static float GetHoldDuration(InputAction.CallbackContext context)
        {
            float duration = context.interaction is HoldInteraction hold ? hold.duration : 0f;

            // Fully qualified on purpose: the generated "InputSystem" namespace shadows the class name.
            return duration > 0f
                ? duration
                : UnityEngine.InputSystem.InputSystem.settings.defaultHoldTime;
        }

        // Fires on early release AND on release after a completed hold: both hide the indicator.
        private void OnHoldActionCanceled(InputAction.CallbackContext context)
        {
            OnHoldCanceled?.Invoke(context.action);

            // Released before the hold finished: a tap.
            if (context.action == InputManager.Instance.Combat.CastUltimate &&
                !ultimateHoldFinished && state != InputState.Locked)
            {
                CloseSkillsMenu(); 
                CloseBackpack();
                OnUltimateTapped?.Invoke();
            }
        }

        #endregion
    }
}