using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Core.TutorialSystem
{
    /// <summary>
    /// Persistent Singleton that arms tip triggers, keeps a single-slot priority queue and decides what
    /// reaches <see cref="TipBubbleView"/>. Tips are shown once forever; with <see cref="RepeatEachRun"/>
    /// enabled they reappear once per run. Seen-forever progress is saved; seen-this-run is in memory.
    /// </summary>
    public class TutorialManager : MonoBehaviour
    {
        private const string RepeatPrefsKey = "tutorials.repeatEachRun";

        public static TutorialManager Instance { get; private set; }

        [Header("References")]
        [SerializeField] private TutorialTipCatalog catalog;
        [SerializeField] private TipBubbleView view;

        [Header("Scene names")]
        [ReadOnly][SerializeField] private string socialSceneName = "Social";
        [ReadOnly][SerializeField] private string dungeonSceneName = "Dungeon";
        [ReadOnly][SerializeField] private string combatSceneName = "CombatStage";

        [Tooltip("Seconds a requested tip may wait for its scene context to become valid before it is dropped. " +
                 "Covers the frame gap while an additive scene finishes loading.")]
        [SerializeField, Min(0f)] private float contextGraceSeconds = 0.5f;

        /// <summary>A tip started displaying (including replays).</summary>
        public event Action<TutorialTipSO> OnTipShown;

        /// <summary>A tip was shown for the first time ever and is now permanently seen.</summary>
        public event Action<TutorialTipSO> OnTipUnlocked;

        private readonly HashSet<string> seenForever = new();
        private readonly HashSet<string> seenThisRun = new();
        private readonly Dictionary<string, Action> armed = new();
        private readonly List<TutorialTipSO> pending = new();
        private readonly Dictionary<TutorialTipSO, float> pendingSince = new();
        private readonly HashSet<string> blockReasons = new();

        private ITutorialSaveBackend saveBackend;
        private TutorialTipSO current;
        private bool repeatEachRun;

        /// <summary>Catalog of all tips, for UI that lists them.</summary>
        public TutorialTipCatalog Catalog => catalog;

        /// <summary>Tips seen at least once ever.</summary>
        public IReadOnlyCollection<string> SeenTips => seenForever;

        /// <summary>Whether tips reappear once per run. Persisted as a player setting.</summary>
        public bool RepeatEachRun
        {
            get => repeatEachRun;
            set
            {
                if (repeatEachRun == value) return;

                repeatEachRun = value;
                PlayerPrefs.SetInt(RepeatPrefsKey, value ? 1 : 0);
                PlayerPrefs.Save();
                ReconcileTriggers();
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);

            saveBackend = new JsonTutorialSaveBackend();
            repeatEachRun = PlayerPrefs.GetInt(RepeatPrefsKey, 0) == 1;

            foreach (string id in saveBackend.Load().seenTips)
                seenForever.Add(id);

            if (catalog == null) Debug.LogWarning("[TutorialManager] No catalog assigned.", this);
            if (view == null) Debug.LogWarning("[TutorialManager] No TipBubbleView assigned.", this);
        }

        private void Start() => ReconcileTriggers();

        private void OnDestroy()
        {
            if (Instance != this) return;

            foreach (var cleanup in armed.Values)
                cleanup?.Invoke();
            armed.Clear();
            Instance = null;
        }

        private void Update()
        {
            if (view == null) return;

            var context = GetCurrentContext();

            // A visible tip that no longer fits the scene is cut short.
            if (current != null)
            {
                if ((current.contexts & context) == 0) view.HideNow();
                return;
            }

            if (pending.Count == 0) return;

            // Tips waiting for a scene they are not in are dropped and re-armed.
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                if ((pending[i].contexts & context) != 0) continue;
                if (Time.unscaledTime - pendingSince[pending[i]] < contextGraceSeconds) continue;

                var dropped = pending[i];
                pending.RemoveAt(i);
                pendingSince.Remove(dropped);
                Arm(dropped);
            }

            if (pending.Count == 0) return;

            // Highest priority among the tips not held back by an active blocker.
            TutorialTipSO next = null;
            foreach (var tip in pending)
            {
                if ((tip.contexts & context) == 0 || IsBlockedFor(tip)) continue;
                if (next == null || tip.priority > next.priority) next = tip;
            }

            if (next == null) return;

            pending.Remove(next);
            pendingSince.Remove(next);
            Display(next, false);
        }

        /// <summary>
        /// Requests a tip by ID from code (manual tips, zones, UI). Respects seen state, context and blockers.
        /// </summary>
        /// <returns>True if the tip was queued.</returns>
        public bool Request(string tipID)
        {
            if (catalog == null || !catalog.TryGet(tipID, out var tip)) return false;
            return Enqueue(tip);
        }

        /// <summary>Shows a tip right now, ignoring seen state, context and blockers. Does not mark it as seen.</summary>
        /// <returns>True if the tip exists and was displayed.</returns>
        public bool Replay(string tipID)
        {
            if (view == null || catalog == null || !catalog.TryGet(tipID, out var tip)) return false;

            Display(tip, true);
            return true;
        }

        /// <summary>Whether the tip has been shown at least once ever.</summary>
        public bool IsSeen(string tipID) => seenForever.Contains(tipID);

        /// <summary>
        /// Holds back new tips while any reason is active (dialogue, fades, game over...).
        /// Same idea as the GameClock pause reasons.
        /// </summary>
        /// <param name="reason">Stable name of the system blocking tips.</param>
        /// <param name="blocked">True to block, false to release.</param>
        public void SetBlocked(string reason, bool blocked)
        {
            if (string.IsNullOrEmpty(reason)) return;

            if (blocked) blockReasons.Add(reason);
            else blockReasons.Remove(reason);
        }

        /// <summary>Starts a new run: clears the per-run seen set and re-arms tips if repeating is enabled.</summary>
        public void BeginRun()
        {
            seenThisRun.Clear();
            ReconcileTriggers();
        }

        /// <summary>Forgets every tip, as if the game had never been played.</summary>
        public void ResetProgress()
        {
            seenForever.Clear();
            seenThisRun.Clear();
            Save();
            ReconcileTriggers();
        }

        /// <summary>Scene context used to filter tips.</summary>
        public TIP_CONTEXT GetCurrentContext()
        {
            if (SceneManager.GetSceneByName(combatSceneName).isLoaded) return TIP_CONTEXT.Combat;

            string active = SceneManager.GetActiveScene().name;
            if (active == dungeonSceneName) return TIP_CONTEXT.Dungeon;
            if (active == socialSceneName) return TIP_CONTEXT.Social;
            return TIP_CONTEXT.None;
        }

        private bool IsEligible(TutorialTipSO tip) =>
            !seenForever.Contains(tip.tipID) || (repeatEachRun && !seenThisRun.Contains(tip.tipID));

        /// <summary>True once every prerequisite is done, i.e. none of them is still due to be shown.</summary>
        private bool PrerequisitesMet(TutorialTipSO tip)
        {
            foreach (var prerequisite in tip.prerequisites)
                if (prerequisite != null && IsEligible(prerequisite)) return false;

            return true;
        }

        private bool IsArmable(TutorialTipSO tip) => IsEligible(tip) && PrerequisitesMet(tip);

        private bool IsBlockedFor(TutorialTipSO tip)
        {
            foreach (string reason in blockReasons)
                if (!tip.allowedBlockReasons.Contains(reason)) return true;

            return false;
        }

        private bool Enqueue(TutorialTipSO tip)
        {
            if (tip == null || tip == current || pending.Contains(tip) || !IsArmable(tip)) return false;

            pending.Add(tip);
            pendingSince[tip] = Time.unscaledTime;
            return true;
        }

        private void Arm(TutorialTipSO tip)
        {
            if (tip == null || tip.trigger == null || string.IsNullOrEmpty(tip.tipID)) return;
            if (armed.ContainsKey(tip.tipID) || !IsArmable(tip)) return;

            var cleanup = tip.trigger.Subscribe(() => OnTriggerFired(tip));
            armed[tip.tipID] = cleanup ?? (() => { });
        }

        private void Disarm(string tipID)
        {
            if (armed.Remove(tipID, out var cleanup))
                cleanup?.Invoke();
        }

        private void OnTriggerFired(TutorialTipSO tip)
        {
            Disarm(tip.tipID);
            Enqueue(tip);
        }

        private void ReconcileTriggers()
        {
            if (catalog == null) return;

            foreach (var tip in catalog.Tips)
            {
                if (tip == null || string.IsNullOrEmpty(tip.tipID)) continue;

                if (IsArmable(tip)) Arm(tip);
                else Disarm(tip.tipID);
            }
        }

        private void Display(TutorialTipSO tip, bool isReplay)
        {
            if (current != null) view.HideNow();

            current = tip;

            if (!isReplay)
            {
                Disarm(tip.tipID);
                MarkSeen(tip);
            }

            view.Show(tip, () =>
            {
                if (current == tip) current = null;
            });
        }

        private void MarkSeen(TutorialTipSO tip)
        {
            seenThisRun.Add(tip.tipID);

            if (seenForever.Add(tip.tipID))
            {
                Save();
                OnTipUnlocked?.Invoke(tip);
            }

            ReconcileTriggers(); // Arms the tips that were waiting on this one.
            OnTipShown?.Invoke(tip);
        }

        private void Save() =>
            saveBackend.Save(new TutorialSaveData { seenTips = new List<string>(seenForever) });
    }
}