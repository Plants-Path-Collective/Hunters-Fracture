using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Core.CombatSystem.Units;
using Core.CombatSystem.SkillSystem;
using Core.CombatSystem.StatusSystem;
using Core.CombatSystem.ItemSystem;
using FMODUnity;
using FMOD.Studio;
using Core.Audio;

namespace Core.CombatSystem
{
    /// <summary>
    /// Root of a combat encounter. The single point every Unit mutation goes through — nothing
    /// talks to another Unit directly, and nothing outside this class touches TimelineController
    /// directly either (its verbs are relayed here, its OnTimelineChanged is relayed as our own
    /// event). AwaitInput/AISelect/ActionResolver don't exist yet, so EndTurn() currently has to
    /// be called from outside (see ExtendedDebug.CombatDebugHarness).
    /// </summary>
    [RequireComponent(typeof(TimelineController))]
    public class CombatController : MonoBehaviour
    {
        private TimelineController timeline;
        private StatusBuffTracker statuses;
        private List<Unit> roster = new();

        /// <summary>Everyone in this encounter, alive or dead. Distinct from Timeline's queue,
        /// which only tracks turn order for units still waiting their turn.</summary>
        public IReadOnlyList<Unit> Roster => roster;

        public Unit CurrentActor { get; private set; }
        public bool IsCombatActive { get; private set; }

        /// <summary>Read-only pass-through of the Timeline's queue — for UI/debug. Nothing
        /// outside CombatController should ever hold a reference to TimelineController itself.</summary>
        public IReadOnlyList<Unit> UpcomingTurns => timeline.Queue;

        // ── Lifecycle events ─────────────────────────────────────────────────
        public event Action<IReadOnlyList<Unit>> OnCombatStart;
        public event Action<Unit> OnTurnStart;
        public event Action<Unit> OnTurnEnd;
        public event Action<COMBAT_OUTCOME> OnCombatEnd;

        // ── Unit state events ────────────────────────────────────────────────
        public event Action<Unit> OnUnitKilled;
        public event Action<Unit> OnUnitRevived;
        /// <summary>A unit changed slot within its own team. Args: unit, previous slot, new slot.
        /// Hook for the stage positioner and the UI.</summary>
        public event Action<Unit, COMBAT_SLOT, COMBAT_SLOT> OnSlotChanged;

        /// <summary>Allows a handler to prevent damage-caused death by restoring the unit above 0 HP.</summary>
        public event Action<DeathContext> OnBeforeDeath;

        /// <summary>A unit entered (true) or left (false) its alternate form.</summary>
        public event Action<Unit, bool> OnFormChanged;

        // ── Action outcome events ────────────────────────────────────────────
        public event Action<DamageContext> OnBeforeDamage;
        public event Action<DamageContext> OnAfterDamage;
        public event Action<HealContext> OnBeforeHeal;
        public event Action<HealContext> OnAfterHeal;
        public event Action<FleeContext> OnFleeAttempt;

        /// <summary>Fired before a skill pays its cost and runs its effects. Mutable: interceptors
        /// can change effectScale or spCost, or set cancelled.</summary>
        public event Action<ActionContext> OnBeforeAction;
        public event Action<ActionContext> OnAfterAction;

        // ActionResolver raises these through us: events can only be invoked from the declaring class.
        internal void NotifyBeforeAction(ActionContext context) => OnBeforeAction?.Invoke(context);
        internal void NotifyAfterAction(ActionContext context) => OnAfterAction?.Invoke(context);

        // ── Status events ────────────────────────────────────────────────────

        [SerializeField] private IndicatorSO defendingIndicator; 

        public event Action<StatusContext> OnStatusApplied;
        public event Action<StatusContext> OnStatusExpired;

        [Header("--- Victory Rewards ---")]
        [SerializeField] private ItemCatalog rewardCatalog;
        [SerializeField, Min(1)] private int rewardCount = 2;
        [SerializeField] private List<ItemSO> forcedRewards = new();

        /// <summary>A unit lost its turn to a skip-turn status (sleep, freeze). Hook for UI feedback.</summary>
        public event Action<Unit> OnTurnSkipped;
        [Tooltip("Seconds a skipped turn lasts before the next one starts (feedback time).")]
        [SerializeField, Min(0f)] private float skippedTurnDelay = 0.8f;

        // ── Timeline events ────────────────────────────────────────────────

        /// <summary>Relayed straight from TimelineController — nothing outside needs a
        /// reference to it directly.</summary>
        public event Action<Unit, TIMELINE_OPERATION, int> OnTimelineChanged;

        // ── Internal State ──────────────────────────────────────────────────

        // Filled by StartFromSetUp. The CombatSetUp itself is not kept.
        private readonly List<(PartyMemberData data, Unit unit)> partyLinks = new();
        private Action<COMBAT_OUTCOME> onFinished;
        private COMBAT_OUTCOME? finishedOutcome;
        private const int defendingDurationTurns = 2;

        // ── Positioning ─────────────────────────────────────────────────────
        [Header("──────────── Positioning ────────────")]
        public SlotAnchors alliesDefense;
        public SlotAnchors enemiesDefense;
        public SlotAnchors alliesAttack;
        public SlotAnchors enemiesAttack;

        // One-time migration from the old index-based lists. They keep their old serialized names, so
        // the existing scene assignments load here and get copied into the labeled anchors above.
        // Once the scene has been migrated and saved, delete these four fields and the region below.
        [SerializeField, HideInInspector] private List<Transform> alliesDefensePositions;
        [SerializeField, HideInInspector] private List<Transform> enemiesDefensePositions;
        [SerializeField, HideInInspector] private List<Transform> alliesAttackPositions;
        [SerializeField, HideInInspector] private List<Transform> enemiesAttackPositions;

        private EventInstance combatMusic;

        private void Awake()
        {
            timeline = GetComponent<TimelineController>();
            timeline.OnTimelineChanged += (unit, operation, delta) =>
                OnTimelineChanged?.Invoke(unit, operation, delta);

            statuses = new StatusBuffTracker(this);
        }

        private void Start()
        {
            // Runs once per CombatStage load. If nothing is pending (e.g. a debug scene that calls
            // StartCombat by hand), this does nothing.
            CombatSetUp setUp = CombatSetUp.Consume();
            if (setUp != null)
                StartFromSetUp(setUp);

            // NEED TO CHECK WHY THIS THROW ERROR
            combatMusic = RuntimeManager.CreateInstance(FMODEvents.Instance.CombatMusic);
            combatMusic.start();
        }

        /// <summary>
        /// Builds every Unit from the setup (party members as allies, enemy slots as fresh enemies)
        /// and starts the combat. The setup is not stored — after this call it is no longer needed.
        /// </summary>
        public void StartFromSetUp(CombatSetUp setUp)
        {
            var units = new List<Unit>();
            partyLinks.Clear();
            onFinished = setUp.OnFinished;

            IReadOnlyList<PartyMemberData> members = setUp.Party.Members;
            int activeCount = Mathf.Min(members.Count, CombatSlots.MaxPerTeam);
            for (int i = 0; i < activeCount; i++)
            {
                PartyMemberData member = members[i];
                if (member == null) continue;

                if (!CombatSlots.TryFromIndex(i, out COMBAT_SLOT memberSlot))
                {
                    Debug.LogError($"[{nameof(CombatController)}] Party member {i} has no slot " +
                                $"(max {CombatSlots.MaxPerTeam} per team).");
                    continue;
                }

                Unit unit = SpawnUnit(member.definition);
                if (unit == null) continue;

                unit.InitializeFromParty(member);
                unit.Slot = memberSlot;
                units.Add(unit);
                partyLinks.Add((member, unit));
            }

            IReadOnlyList<EnemySlotData> enemies = setUp.Enemies;
            for (int i = 0; i < enemies.Count; i++)
            {
                EnemySlotData enemy = enemies[i];
                if (enemy == null) continue;

                if (!CombatSlots.TryFromIndex(i, out COMBAT_SLOT enemySlot))
                {
                    Debug.LogError($"[{nameof(CombatController)}] Enemy {i} has no slot " +
                                $"(max {CombatSlots.MaxPerTeam} per team).");
                    continue;
                }

                Unit unit = SpawnUnit(enemy.definition);
                if (unit == null) continue;

                unit.InitializeFresh(enemy.definition, enemy.inventorySnapshot);
                unit.Slot = enemySlot;
                units.Add(unit);
            }

            Debug.Log($"[{nameof(CombatController)}] Starting with {units.Count} unit(s) " +
                $"({activeCount} active of {members.Count} party member(s), {enemies.Count} enemy slot(s)).");

            StartCombat(units, setUp.AdvantageTeam);
        }

        /// <summary>Instantiates the combat prefab of a definition, or returns null (with an error) if it has none.</summary>
        private Unit SpawnUnit(UnitDefinitionSO definition)
        {
            if (definition == null || definition.unitPrefab == null)
            {
                Debug.LogError($"[{nameof(CombatController)}] Definition '{(definition != null ? definition.name : "null")}' has no unitPrefab assigned.");
                return null;
            }

            return Instantiate(definition.unitPrefab, transform).GetComponent<Unit>();
        }

        // ── Flow ──────────────────────────────────────────────────────────────

        public void StartCombat(IEnumerable<Unit> units, UNIT_TEAM advantageTeam)
        {
            finishedOutcome = null;
            statuses.Clear();

            roster = units.ToList();
            foreach (Unit unit in roster)
                unit.EnterCombat(this);

            IsCombatActive = true;

            timeline.Initialize(roster, advantageTeam);
            OnCombatStart?.Invoke(roster);

            // Units that arrive with 0 HP (persisted party state) start dead: Kill removes them
            // from the timeline and can end the combat outright if a whole side is already down.
            foreach (Unit unit in roster.Where(u => !u.IsAlive).ToList())
                Kill(unit);

            if (IsCombatActive)
                AdvanceToNextTurn();
        }

        private void AdvanceToNextTurn()
        {
            CurrentActor = timeline.Pop();
            // Defensive: shouldn't happen now that Kill() always removes dead units
            // immediately, but skip over one rather than starting a turn for it if it ever does.
            while (CurrentActor != null && !CurrentActor.IsAlive)
                CurrentActor = timeline.Pop();


            if (CurrentActor == null)
            {
                Debug.LogWarning($"[{nameof(CombatController)}] Timeline is empty — nothing to act.");
                return;
            }

            CurrentActor.ExpireTurnIndicators(false);

            // Tick every unit's Defending countdown once per turn advance — see Unit.TickDefending().
            foreach (Unit unit in roster)
                unit.TickDefending();

            // A sleeping/frozen unit loses its turn. No OnTurnStart: neither the input handler nor the
            // enemy AI act. The turn still closes normally, so its other statuses tick and expire.
            if (statuses.ConsumeSkip(CurrentActor))
            {
                OnTurnSkipped?.Invoke(CurrentActor);
                CurrentActor.NotifyStatusesChanged();
                StartCoroutine(EndSkippedTurn(CurrentActor));
                return;
            }

            OnTurnStart?.Invoke(CurrentActor);
        }

        private IEnumerator EndSkippedTurn(Unit actor)
        {
            yield return new WaitForSeconds(skippedTurnDelay);

            // The combat may have ended while we were waiting.
            if (IsCombatActive && CurrentActor == actor)
                EndTurn();
        }

        /// <summary>
        /// Closes out the current actor's turn. Called from outside for now — normally this
        /// would only fire once an action has fully resolved through ActionResolver.
        /// </summary>
        public void EndTurn()
        {
            if (!IsCombatActive || CurrentActor == null) return;     
            Unit finishedActor = CurrentActor;

            // End-of-turn status effects (burn, SP regen) and the duration countdown. A burn can kill the
            // actor and even end the combat, so check before going on.
            statuses.TickTurnEnd(finishedActor);
            if (!IsCombatActive) return;
            finishedActor.NotifyStatusesChanged();
            finishedActor.ExpireTurnIndicators(true);

            OnTurnEnd?.Invoke(finishedActor);

            // If finishedActor died mid-turn (e.g. reflected damage killed the acting unit),
            // it's already gone from the timeline via Kill()'s Remove call — reinserting it
            // here would put a dead unit back into the queue.
            if (finishedActor.IsAlive && !UpcomingTurns.Contains(finishedActor))
                timeline.Reinsert(finishedActor, endOfTurn: true);

            CurrentActor = null;

            if (TryResolveOutcome(out COMBAT_OUTCOME outcome))
            {
                EndCombat(outcome);
                return;
            }

            AdvanceToNextTurn();
        }

        private void EndCombat(COMBAT_OUTCOME outcome, float closeDelay = 0f)
        {
            IsCombatActive = false;
            finishedOutcome = outcome;
            timeline.Clear();
            OnCombatEnd?.Invoke(outcome);
            combatMusic.stop(FMOD.Studio.STOP_MODE.ALLOWFADEOUT);
            // Detach every item effect so nothing stays subscribed to this controller
            foreach (Unit unit in roster)
                unit.ExitCombat();
        }

        /// <summary>
        /// Final step of an encounter, called once the summary/rewards screens are done (or right
        /// away while autoCloseOnEnd is on). On Victory/Fled it writes HP, SP and inventory back to
        /// the PartyMemberData; then it destroys every Unit and reports the outcome to whoever
        /// started the fight. Safe to call more than once: only the first call after a combat ends
        /// does anything.
        /// </summary>
        public void CloseCombat()
        {
            if (finishedOutcome == null) return;

            COMBAT_OUTCOME outcome = finishedOutcome.Value;
            finishedOutcome = null;

            // Defeat ends the run, so nothing needs to persist.
            if (outcome != COMBAT_OUTCOME.Defeat)
                WriteBackToParty();

            foreach (Unit unit in roster)
                if (unit != null)
                    Destroy(unit.gameObject);

            roster = new List<Unit>();
            CurrentActor = null;
            partyLinks.Clear();

            Action<COMBAT_OUTCOME> callback = onFinished;
            onFinished = null;
            callback?.Invoke(outcome);
        }

        /// <summary>Rolls the items offered after a victory.</summary>
        public List<ItemSO> RollVictoryRewards()
        {
            var result = new List<ItemSO>();

            if (forcedRewards.Count > 0)
            {
                foreach (ItemSO item in forcedRewards)
                    if (item != null) result.Add(item);
                return result;
            }

            if (rewardCatalog == null)
            {
                Debug.LogError($"[{nameof(CombatController)}] No ItemCatalog assigned for victory rewards.", this);
                return result;
            }

            var available = new List<ItemSO>();
            foreach (ItemSO item in rewardCatalog.AllItems)
                if (item != null && rewardCatalog.IsAvailable(item)) available.Add(item);

            if (available.Count == 0) return result;

            var pool = new List<ItemSO>(available);
            for (int i = 0; i < rewardCount && pool.Count > 0; i++)
            {
                int index = UnityEngine.Random.Range(0, pool.Count);
                result.Add(pool[index]);
                pool.RemoveAt(index);
            }

            while (result.Count < rewardCount)
                result.Add(available[UnityEngine.Random.Range(0, available.Count)]);

            return result;
        }

        private void WriteBackToParty()
        {
            foreach ((PartyMemberData data, Unit unit) in partyLinks)
            {
                if (data == null || unit == null) continue;

                // A dead member keeps HP 0: it enters the next combat dead until something revives it.
                data.currentHP = unit.HP;
                data.currentSP = unit.SP;
                data.inventorySnapshot = unit.Inventory.ToSnapshot();
            }
        }

        private bool TryResolveOutcome(out COMBAT_OUTCOME outcome)
        {
            bool anyAllyAlive  = roster.Any(u => u.Team == UNIT_TEAM.Ally  && u.IsAlive);
            bool anyEnemyAlive = roster.Any(u => u.Team == UNIT_TEAM.Enemy && u.IsAlive);

            if (!anyEnemyAlive && anyAllyAlive) { outcome = COMBAT_OUTCOME.Victory; return true; }
            if (!anyAllyAlive)                  { outcome = COMBAT_OUTCOME.Defeat;  return true; }

            outcome = default;
            return false;
        }

        // ── Core verbs: life & death ─────────────────────────────────────────

        /// <summary>Marks a unit dead, pulls it out of the timeline entirely, notifies. No
        /// IsAlive guard here on purpose — DealDamage already sets HP to 0 before calling this,
        /// so checking IsAlive here would always reject exactly the calls that need to go
        /// through. Calling Kill() twice on the same already-dead unit is harmless (Remove is a
        /// no-op, TryResolveOutcome is idempotent) beyond a possible duplicate OnUnitKilled.</summary>
        public void Kill(Unit unit)
        {
            if (!IsCombatActive || unit == null) return;

            unit.HP = 0;
            float deathAnimationDuration = unit.PlayDeathAnimation();
            timeline.Remove(unit);
            statuses.ClearAll(unit);
            unit.NotifyStatusesChanged();
            unit.ClearIndicators();
            OnUnitKilled?.Invoke(unit);

            if (TryResolveOutcome(out COMBAT_OUTCOME outcome))
                EndCombat(outcome, deathAnimationDuration);
        }

        private bool TryPreventDeath(Unit unit)
        {
            var context = new DeathContext { unit = unit };
            OnBeforeDeath?.Invoke(context);
            return context.prevented && unit.HP > 0;
        }

        /// <summary>Gives a unit an empty Fury meter of the given capacity.</summary>
        public void ConfigureFury(Unit unit, int maxFury)
        {
            if (unit == null || maxFury <= 0) return;
            unit.MaxFury = maxFury;
            unit.Fury = 0;
        }

        /// <summary>Adds Fury (negative removes it), clamped to 0..MaxFury.</summary>
        public void AddFury(Unit unit, int amount)
        {
            if (!IsCombatActive || unit == null || !unit.IsAlive || unit.MaxFury <= 0) return;
            unit.Fury += amount;
        }

        /// <summary>Returns false and spends nothing if Fury is insufficient.</summary>
        public bool SpendFury(Unit unit, int amount)
        {
            if (!IsCombatActive || unit == null) return false;
            if (amount <= 0) return true;
            if (unit.Fury < amount) return false;

            unit.Fury -= amount;
            return true;
        }

        /// <summary>Switches a unit into an alternate form: type, stats, kit and HP.</summary>
        public void EnterForm(Unit unit, UnitFormSO form)
        {
            if (!IsCombatActive || unit == null || !unit.IsAlive || form == null || unit.ActiveForm != null) return;

            unit.PreFormHP = unit.HP;
            unit.ActiveForm = form;
            unit.SetUnitType(form.unitType);
            unit.SetKit(form.skills, form.ultimate);
            unit.StatsController.SetForm(form.flatBonuses, form.maxHpFromMaxSp);

            if (form.maxHpFromMaxSp)
                unit.HP = unit.MaxHP;

            if (form.indicator != null) unit.SetIndicator(form.indicator);
            unit.NotifyFormChanged();
            OnFormChanged?.Invoke(unit, true);
        }

        /// <summary>
        /// Leaves the unit's alternate form. Voluntary and FuryDepleted keep the HP percentage;
        /// Downed restores the HP the unit had before the form, reduced by the form's penalty.
        /// </summary>
        public void ExitForm(Unit unit, FORM_EXIT_REASON reason)
        {
            if (!IsCombatActive || unit == null || unit.ActiveForm == null) return;

            UnitFormSO form = unit.ActiveForm;
            float hpFraction = unit.MaxHP > 0 ? (float)unit.HP / unit.MaxHP : 0f;

            unit.ActiveForm = null;
            if (form.indicator != null) unit.ClearIndicator(form.indicator);
            unit.RestoreBaseKit();
            unit.StatsController.ClearForm();
            unit.Fury = 0;

            int restored = reason == FORM_EXIT_REASON.Downed
                ? Mathf.RoundToInt(unit.PreFormHP * (1f - form.downedHpPenalty))
                : Mathf.RoundToInt(hpFraction * unit.MaxHP);

            unit.HP = Mathf.Clamp(restored, 1, unit.MaxHP);
            unit.NotifyFormChanged();
            OnFormChanged?.Invoke(unit, false);
        }

        /// <summary>Revives a dead unit with the given HP, reinserting it at the back of the queue.</summary>
        public void Revive(Unit unit, int hp)
        {
            if (!IsCombatActive || unit == null || unit.IsAlive) return;

            unit.HP = Mathf.Max(1, hp);
            unit.ResetAnimation();
            timeline.Reinsert(unit);
            OnUnitRevived?.Invoke(unit);
        }

        /// <summary>
        /// chance = clamp(0.5 + (avgTeamSpeed − avgOtherTeamSpeed) * 0.02, 0.1, 0.9). On success,
        /// combat ends as Fled. On failure, behaves like any other action — the current actor just
        /// loses this turn via the normal EndTurn() flow. Only the current actor can attempt it.
        /// Returns false (and does nothing) if it's not actor's turn.
        /// </summary>
        public bool Flee(Unit actor)
        {
            if (!IsCombatActive || actor == null || actor != CurrentActor) return false;

            UNIT_TEAM team = actor.Team;
            bool success = UnityEngine.Random.value < CalculateFleeChance(team);
            OnFleeAttempt?.Invoke(new FleeContext { team = team, success = success });

            if (success)
            {
                EndCombat(COMBAT_OUTCOME.Fled);
                return true;
            }

            EndTurn();
            return true;
        }

        private float CalculateFleeChance(UNIT_TEAM team)
        {
            UNIT_TEAM otherTeam = team == UNIT_TEAM.Ally ? UNIT_TEAM.Enemy : UNIT_TEAM.Ally;
            float delta = AverageSpeed(team) - AverageSpeed(otherTeam);
            return Mathf.Clamp(0.5f + delta * 0.02f, 0.1f, 0.9f);
        }

        private float AverageSpeed(UNIT_TEAM team)
        {
            List<Unit> members = roster.Where(u => u.Team == team && u.IsAlive).ToList();
            return members.Count == 0 ? 0f : members.Average(u => u.Speed);
        }

        // ── Action verbs ──────────────────────────────────────────────────────

        /// <summary>
        /// Fires OnBeforeDamage (mutable), applies context.Amount, fires OnAfterDamage. Calls
        /// Kill internally if HP drops to 0 — callers never have to remember to check death.
        /// </summary>
        public int DealDamage(Unit source, Unit target, int amount, UNITY_TYPE damageType, string via)
        {
            if (!IsCombatActive || target == null || !target.IsAlive) return 0;

            var context = new DamageContext
            {
                source = source,
                target = target,
                amount = amount,
                damageType = damageType,
                via = via
            };

            OnBeforeDamage?.Invoke(context);

            // A status such as Bodyshield may have redirected the hit: from here on use the context's target.
            Unit victim = context.target;
            if (victim == null || !victim.IsAlive) return 0;

            int dealt = Mathf.Min(victim.HP, Mathf.Max(0, context.amount));
            victim.HP = Mathf.Max(0, victim.HP - context.amount);
            OnAfterDamage?.Invoke(context);

            if (victim.HP <= 0 && !TryPreventDeath(victim))
                Kill(victim);
            else
                victim.PlayDamageAnimation();

            return dealt;
        }

        /// <summary>Fires OnBeforeHeal (mutable), applies context.Amount clamped to MaxHP, fires OnAfterHeal.</summary>
        public void Heal(Unit source, Unit target, int amount, string via)
        {
            if (!IsCombatActive || target == null || !target.IsAlive) return;

            var context = new HealContext { source = source, target = target, amount = amount, via = via };

            OnBeforeHeal?.Invoke(context);
            target.HP = Mathf.Min(target.MaxHP, target.HP + context.amount);
            OnAfterHeal?.Invoke(context);
        }

        /// <summary>Clamped to 0 — but per spec, the action fails outright if SP isn't enough,
        /// rather than spending a partial amount. Returns false in that case.</summary>
        public bool SpendSP(Unit unit, int amount)
        {
            if (!IsCombatActive || unit == null) return false;
            if (unit.SP < amount) return false;

            unit.SP -= amount;
            return true;
        }

        public void RestoreSP(Unit unit, int amount)
        {
            if (!IsCombatActive || unit == null) return;
            unit.SP = Mathf.Min(unit.MaxSP, unit.SP + amount);
        }

        /// <summary>
        /// Applies Defending (see Unit.SetDefending()/TickDefending() for how long it lasts) and
        /// regenerates SP with the same profile as Atacar. Doesn't touch the timeline: Defender never
        /// advances or delays anyone. Returns false (and does nothing) if it's not unit's turn.
        /// </summary>
        public bool Defend(Unit unit)
        {
            if (!IsCombatActive || unit == null || unit != CurrentActor) return false;

            unit.SetDefending(defendingDurationTurns, defendingIndicator);
            RestoreSP(unit, unit.Definition.RollSPRegen());

            EndTurn();
            return true;
        }

        /// <summary>
        /// Raises a unit's guard for a number of turn advances without ending its turn or restoring SP
        /// (Defend() does both). For skills that "act as Defend".
        /// </summary>
        public void RaiseGuard(Unit unit, int advances)
        {
            if (!IsCombatActive || unit == null || !unit.IsAlive) return;

            unit.SetDefending(Mathf.Max(1, advances), defendingIndicator);
        }

        // ── Status verbs ──────────────────────────────────────────────────────

        /// <summary>
        /// Applies (or refreshes) a status on a living unit. magnitude is a positive number whose meaning
        /// depends on the status (fraction for stat/damage modifiers, amount for burn and SP regen);
        /// duration counts the target's own turns.
        /// </summary>
        public void ApplyStatus(Unit source, Unit target, StatusSO status, float magnitude, int duration)
        {
            if (!IsCombatActive || target == null || !target.IsAlive || status == null) return;
            statuses.Apply(source, target, status, magnitude, duration);
        }

        public void RemoveStatus(Unit target, StatusSO status)
        {
            if (!IsCombatActive || target == null || status == null) return;
            statuses.Remove(target, status);
        }

        /// <summary>Read-only view of a unit's active statuses, for UI/debug.</summary>
        public IReadOnlyList<StatusInstance> GetStatuses(Unit unit) => statuses.GetStatuses(unit);

        // The tracker raises these through us: events can only be invoked from the declaring class.
        internal void NotifyStatusApplied(StatusContext context)
        {
            OnStatusApplied?.Invoke(context);
            if (context.target != null) context.target.NotifyStatusesChanged();
        }
        internal void NotifyStatusExpired(StatusContext context)
        {
            OnStatusExpired?.Invoke(context);
            if (context.target != null) context.target.NotifyStatusesChanged();
        }

        // ── Timeline delegation (nothing outside touches TimelineController directly) ───────

        public void Advance(Unit unit, int n) => timeline.Advance(unit, n);
        public void Delay(Unit unit, int n) =>
            timeline.Delay(unit, n, actorPending: CurrentActor != null && CurrentActor.IsAlive);
        public void MoveToFront(Unit unit) => timeline.MoveToFront(unit);
        public void MoveToBack(Unit unit) => timeline.MoveToBack(unit);
        public void Swap(Unit a, Unit b) => timeline.Swap(a, b);
        public void InsertAfter(Unit unit, Unit after) => timeline.InsertAfter(unit, after);
        public bool GrantExtraTurn(Unit unit) => timeline.GrantExtraTurn(unit);

        // ── Slot verbs ────────────────────────────────────────────────────────

        /// <summary>
        /// Moves a unit to a slot of its own team. Whoever holds that slot (dead or alive) takes the
        /// slot the unit leaves, so slots stay unique per team. Never changes a unit's team.
        /// </summary>
        public void MoveToSlot(Unit unit, COMBAT_SLOT slot)
        {
            if (!IsCombatActive || unit == null || !unit.IsAlive || !unit.Slot.HasValue) return;

            COMBAT_SLOT from = unit.Slot.Value;
            if (from == slot) return;

            // Dead units don't hold a slot: only a living unit can be displaced.
            Unit occupant = roster.FirstOrDefault(u =>
                u != unit && u.IsAlive && u.Team == unit.Team && u.Slot == slot);

            unit.Slot = slot;
            OnSlotChanged?.Invoke(unit, from, slot);

            if (occupant == null) return;

            occupant.Slot = from;
            OnSlotChanged?.Invoke(occupant, slot, from);
        }
    }
}