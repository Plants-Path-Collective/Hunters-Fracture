using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Core;
using Core.Clock;
using Core.Render;
using PlantsPathCo.DialogueSystem;

namespace World
{
    /// <summary>What the NPC does once it has reached its destination.</summary>
    public enum NPC_ACTIVITY { Idle, Work, Sit, Sleep }

    /// <summary>Whether the NPC is moving towards its destination or already there.</summary>
    public enum NPC_STATE { Settled, Walking }

    /// <summary>One line of an NPC's day: where to be, what to do and what to say during the given phases.</summary>
    [Serializable]
    public class NpcRoutineEntry
    {
        [Tooltip("Phases in which this entry is active. Several phases can share one entry (no walking in between).")]
        public DAY_PHASE phases;

        [Tooltip("Scene anchor the NPC walks to. Its rotation is the facing when the NPC arrives. Empty = stay where it is.")]
        public Transform destination;

        public NPC_ACTIVITY activity;

        [Tooltip("Short text for the future routine UI (e.g. 'Sweeping the square').")]
        public string description;

        [Tooltip("If false the player cannot interact with the NPC during this entry (asleep, busy...). Shops also close.")]
        public bool canInteract = true;

        [Tooltip("Optional phase conversation. Replaces the regular conversation while this entry is active, " +
                 "but quests keep priority. Empty = regular conversation.")]
        public ConversationSO conversation;
    }

    /// <summary>
    /// Daily routine of an NPC. Reads <see cref="GameClock"/>, walks to the destination of the current phase
    /// with the NavMeshAgent, drives the Animator and provides the phase conversation to the ConversationTrigger.
    /// State is always derived from the current phase, so loading, JumpTo and console tests work without special cases.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent), typeof(ConversationTrigger))]
    public class NPC : MonoBehaviour, IConversationOverride
    {
        private static readonly List<NPC> all = new List<NPC>();

        /// <summary>Every enabled NPC. Meant for the future routine UI.</summary>
        public static IReadOnlyList<NPC> All => all;

        [Header("Routine")]
        [SerializeField] private List<NpcRoutineEntry> routine = new List<NpcRoutineEntry>();

        [Header("Movement")]
        [Tooltip("If both the NPC and its destination are farther than this from the player, the NPC teleports instead of walking. " +
                 "0 = disabled (default): SocialAreaRender already switches off the content of far areas, so walking is cheap.")]
        [SerializeField, Min(0f)] private float snapDistanceFromPlayer = 0f;

        [Tooltip("Safety net: if the walk takes longer than this (stuck, blocked path) the NPC teleports.")]
        [SerializeField, Min(1f)] private float maxWalkSeconds = 60f;

        [SerializeField, Min(0.05f)] private float arrivalTolerance = 0.15f;
        [SerializeField, Min(0f)] private float turnSpeed = 360f;

        [Tooltip("Stops walking while the clock is paused (dialogues, menus...).")]
        [SerializeField] private bool freezeWhileClockPaused = true;

        [Tooltip("If true the player can talk to the NPC while it is walking.")]
        [SerializeField] private bool allowTalkWhileWalking;

        [Header("Animation")]
        [Tooltip("Found in children if empty.")]
        [SerializeField] private Animator animator;
        [Tooltip("Float parameter: current walking speed.")]
        [SerializeField] private string speedParameter = "Speed";
        [Tooltip("Int parameter: NPC_ACTIVITY as number (0 Idle, 1 Work, 2 Sit, 3 Sleep).")]
        [SerializeField] private string activityParameter = "Activity";

        /// <summary>Raised when the NPC picks a new routine entry (before walking). Args: npc, new entry.</summary>
        public event Action<NPC, NpcRoutineEntry> OnRoutineChanged;

        /// <summary>Raised when the NPC finishes walking (or teleports) and settles. Args: npc, entry.</summary>
        public event Action<NPC, NpcRoutineEntry> OnSettled;

        public int NpcID => trigger != null ? trigger.NpcID : -1;
        public IReadOnlyList<NpcRoutineEntry> Routine => routine;

        /// <summary>Entry the NPC is currently following (or walking towards). Null if the schedule is empty.</summary>
        public NpcRoutineEntry Entry { get; private set; }

        public NPC_STATE State { get; private set; } = NPC_STATE.Settled;

        /// <summary>What the NPC is actually doing right now. Idle while it walks.</summary>
        public NPC_ACTIVITY Activity => State == NPC_STATE.Settled && Entry != null ? Entry.activity : NPC_ACTIVITY.Idle;

        public Transform Destination => Entry != null ? Entry.destination : null;

        /// <summary>Whether the player can interact right now. Read by ConversationTrigger.</summary>
        public bool CanInteract
        {
            get
            {
                if (Entry != null && !Entry.canInteract) return false;
                return State == NPC_STATE.Settled || allowTalkWhileWalking;
            }
        }

        /// <summary>Quests (priority 0) win over the phase conversation.</summary>
        public int Priority => -10;

        /// <summary>Returns the entry that applies to a single phase, or null if none covers it. Used by the UI too.</summary>
        public NpcRoutineEntry GetEntry(DAY_PHASE phase)
        {
            foreach (NpcRoutineEntry entry in routine)
            {
                if (entry != null && (entry.phases & phase) != 0) return entry;
            }

            return null;
        }

        public bool TryGetConversation(out ConversationSO conversation)
        {
            conversation = null;
            if (Entry == null || State != NPC_STATE.Settled) return false;

            ConversationSO candidate = Entry.conversation;
            if (candidate == null || candidate.lines == null || candidate.lines.Length == 0) return false;

            conversation = candidate;
            return true;
        }

        private NavMeshAgent agent;
        private ConversationTrigger trigger;
        private GameClock clock;
        private Transform player;
        private float walkTimer;
        private bool aligning;

        private int speedHash;
        private int activityHash;
        private bool hasSpeed;
        private bool hasActivity;

        private void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            trigger = GetComponent<ConversationTrigger>();
            if (animator == null) animator = GetComponentInChildren<Animator>();

            CacheAnimatorParameters();
        }

        // SocialAreaRender deactivates the whole area content (this NPC included) when the player is not in
        // that area or a neighbor. While disabled the NPC misses phase changes, so nothing is kept: on enable it
        // is placed straight at the anchor of the current phase, as if it had been following its routine all along.
        private void OnEnable()
        {
            all.Add(this);
            TryBindClock();
        }

        private void OnDisable()
        {
            all.Remove(this);

            if (clock != null) clock.OnPhaseChanged -= HandlePhaseChanged;
            clock = null;

            // Forget the old state so the next enable re-applies the current phase from scratch.
            Entry = null;
            State = NPC_STATE.Settled;
            aligning = false;
            walkTimer = 0f;
        }

        private void Start()
        {
            TryBindClock();
            if (Entry != null) MoveToDestinationArea(Entry.destination);
        }

        private void Update()
        {
            // The clock can be missing at Start (scenes loaded without persistent objects): keep trying.
            if (clock == null) TryBindClock();

            UpdateWalking();
            UpdateFacing();
            UpdateAnimator();
        }

        private bool TryBindClock()
        {
            if (clock != null) return true;

            clock = GameClock.Instance;
            if (clock == null) return false;

            clock.OnPhaseChanged += HandlePhaseChanged;

            // Initial state (also after loading or re-enabling): place the NPC, never animate a walk from nowhere.
            ApplyPhase(clock.CurrentPhase, snap: true);
            return true;
        }

        private void HandlePhaseChanged(DAY_PHASE previous, DAY_PHASE next) =>
            ApplyPhase(next, snap: false);

        private void ApplyPhase(DAY_PHASE phase, bool snap)
        {
            NpcRoutineEntry next = GetEntry(phase);

            // No entry for this phase: keep doing what we were doing.
            if (next == null || next == Entry) return;

            Entry = next;
            MoveToDestinationArea(next.destination);
            OnRoutineChanged?.Invoke(this, next);

            if (next.destination == null)
            {
                Settle();
                return;
            }

            bool nobodyWatching = IsFarFromPlayer(transform.position) && IsFarFromPlayer(next.destination.position);

            if (snap || nobodyWatching || !agent.isOnNavMesh)
                Warp(next);
            else
                StartWalk(next);
        }

        private void MoveToDestinationArea(Transform destination)
        {
            if (destination == null ||
                !SocialAreaRender.TryGetNpcContainerFor(destination, out Transform container) ||
                transform.parent == container)
                return;

            transform.SetParent(container, true);
        }

        private void StartWalk(NpcRoutineEntry entry)
        {
            State = NPC_STATE.Walking;
            aligning = false;
            walkTimer = 0f;

            agent.isStopped = false;
            agent.SetDestination(entry.destination.position);
        }

        private void UpdateWalking()
        {
            if (State != NPC_STATE.Walking || Entry == null || Entry.destination == null) return;

            if (freezeWhileClockPaused && clock != null && clock.IsPaused)
            {
                agent.isStopped = true;
                return;
            }

            agent.isStopped = false;
            walkTimer += Time.deltaTime;

            bool nobodyWatching = IsFarFromPlayer(transform.position) && IsFarFromPlayer(Entry.destination.position);
            bool pathFailed = !agent.pathPending && agent.pathStatus == NavMeshPathStatus.PathInvalid;

            if (nobodyWatching || pathFailed || walkTimer > maxWalkSeconds)
            {
                Warp(Entry);
                return;
            }

            if (agent.pathPending) return;

            if (agent.remainingDistance <= Mathf.Max(agent.stoppingDistance, arrivalTolerance))
            {
                // Sitting and sleeping need the exact spot (chair, bed); the rest can stay where the agent stopped.
                if (Entry.activity == NPC_ACTIVITY.Sit || Entry.activity == NPC_ACTIVITY.Sleep)
                    agent.Warp(Entry.destination.position);

                Settle();
            }
        }

        private void Warp(NpcRoutineEntry entry)
        {
            Vector3 position = entry.destination.position;
            if (!agent.isOnNavMesh || !agent.Warp(position))
                transform.position = position;

            transform.rotation = entry.destination.rotation;
            Settle(align: false);
        }

        private void Settle(bool align = true)
        {
            State = NPC_STATE.Settled;
            aligning = align && Entry != null && Entry.destination != null;

            if (agent.isOnNavMesh)
            {
                agent.ResetPath();
                agent.isStopped = false;
            }

            OnSettled?.Invoke(this, Entry);
        }

        // Turns smoothly towards the anchor's rotation after arriving, then stops touching the rotation
        // so other scripts (look at player while talking) are not fought.
        private void UpdateFacing()
        {
            if (!aligning || State != NPC_STATE.Settled || Entry == null || Entry.destination == null) return;

            Quaternion target = Entry.destination.rotation;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, target, turnSpeed * Time.deltaTime);

            if (Quaternion.Angle(transform.rotation, target) < 1f) aligning = false;
        }

        private void UpdateAnimator()
        {
            if (animator == null) return;

            if (hasSpeed)
            {
                float speed = State == NPC_STATE.Walking && !agent.isStopped ? agent.velocity.magnitude : 0f;
                animator.SetFloat(speedHash, speed, 0.1f, Time.deltaTime);
            }

            if (hasActivity) animator.SetInteger(activityHash, (int)Activity);
        }

        private bool IsFarFromPlayer(Vector3 point)
        {
            if (snapDistanceFromPlayer <= 0f) return false;

            if (player == null)
            {
                GameObject found = GameObject.FindWithTag("Player");
                if (found != null) player = found.transform;
            }

            // No player (test scenes): treat everything as watched, so NPCs walk instead of teleporting.
            if (player == null) return false;

            return (player.position - point).sqrMagnitude > snapDistanceFromPlayer * snapDistanceFromPlayer;
        }

        private void CacheAnimatorParameters()
        {
            if (animator == null) return;

            speedHash = Animator.StringToHash(speedParameter);
            activityHash = Animator.StringToHash(activityParameter);

            foreach (AnimatorControllerParameter parameter in animator.parameters)
            {
                if (parameter.nameHash == speedHash && parameter.type == AnimatorControllerParameterType.Float) hasSpeed = true;
                if (parameter.nameHash == activityHash && parameter.type == AnimatorControllerParameterType.Int) hasActivity = true;
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.cyan;
            Vector3 previous = transform.position;

            foreach (NpcRoutineEntry entry in routine)
            {
                if (entry == null || entry.destination == null) continue;

                Gizmos.DrawLine(previous, entry.destination.position);
                Gizmos.DrawWireSphere(entry.destination.position, 0.3f);
                previous = entry.destination.position;
            }
        }
    }
}