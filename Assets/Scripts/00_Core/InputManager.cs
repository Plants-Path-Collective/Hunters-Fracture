using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.InputSystem;
using InputSystem;

namespace Core
{
    /// <summary>
    /// Singleton that owns the InputSystem_Actions asset and exposes each action map.
    /// Lives on the persistent GameManager GameObject and survives scene loads.
    ///
    /// Usage — subscribe from any system:
    ///   InputManager.Instance.Dungeon.Move.performed += OnMove;
    ///   InputManager.Instance.Combat.BasicAttack.performed += OnAttack;
    ///
    /// Switch maps:
    ///   InputManager.Instance.ChangeActionMap(INPUTACTION_MAP.Combat);
    /// </summary>
    public class InputManager : MonoBehaviour
    {
        // ── Singleton ─────────────────────────────────────────────────────────
        public static InputManager Instance { get; private set; }

        [Header("── Debug ────────────────")]
        [SerializeField] private bool logMapChanges = true;

        // ── Generated asset ───────────────────────────────────────────────────
        public InputSystem_Actions Actions { get; private set; }

        // ── Map shorthands ────────────────────────────────────────────────────
        // UI
        public InputSystem_Actions.UIActions          UI          => Actions.UI;

        // Rewards
        public InputSystem_Actions.RewardsActions     Rewards     => Actions.Rewards;

        // Social
        //   Move            → leftStick / WASD
        //   Interact        → buttonWest (□/X) / E
        //   OpenInventory   → buttonNorth (△/Y) / I
        //   OpenPauseMenu   → touchpad / select / I
        public InputSystem_Actions.SocialActions     Social      => Actions.Social;

        // Dungeon
        //   Move            → leftStick / WASD
        //   Attack          → buttonSouth / Space / Mouse1
        //   Interact        → buttonWest (□/X) / E
        //   OpenInventory   → buttonNorth (△/Y) / Tab
        //   OpenPauseMenu   → touchpad / select / Escape
        public InputSystem_Actions.DungeonActions  Dungeon   => Actions.Dungeon;

        // Dialogue
        //   Move                        → leftStick / WASD
        //   CompleteLineConfirmSelection → advance dialogue / confirm choice
        //   SkipConversation            → Hold to skip
        //   AbandonConversation         → Hold to abandon
        public InputSystem_Actions.DialogueActions    Dialogue    => Actions.Dialogue;

        // Combat
        //   TargetSelection  → navigate targets
        //   MoveinSkillsBackpack → navigate the skills/backpack lists
        //   Skills           → toggle skill selection
        //   ConfirmAction    → use the selected skill
        //   BasicAttack      → attack
        //   Backpack         → toggle item inventory
        //   LeftShoulder     → used combined with RightShoulder to charge Ultimate (5s hold)
        //   RightShoulder    → used combined with LeftShoulder to charge Ultimate (5s hold)
        public InputSystem_Actions.CombatActions      Combat      => Actions.Combat;

        // ── State ─────────────────────────────────────────────────────────────
        public INPUTACTION_MAP CurrentMap { get; private set; } = INPUTACTION_MAP.Empty;

        // ── Lifecycle ─────────────────────────────────────────────────────────
        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);

            Actions = new InputSystem_Actions();
            Actions.Disable();
            Actions.Dungeon.ToggleBeeper.performed += OnToggleBeeper;
            Actions.Social.ToggleBeeper.performed  += OnToggleBeeper;
            Actions.UI.ToggleBeeper.performed      += OnToggleBeeper;
        }

        private void OnDestroy()
        {
            if (Actions != null)
            {
                Actions.Dungeon.ToggleBeeper.performed -= OnToggleBeeper;
                Actions.Social.ToggleBeeper.performed  -= OnToggleBeeper;
                Actions.UI.ToggleBeeper.performed      -= OnToggleBeeper;
            }

            if (Instance == this)
                Instance = null;

            Actions?.Dispose();
            Actions = null;
        }

        private static void OnToggleBeeper(InputAction.CallbackContext context)
        {
            if (UIManager.Instance != null)
                UIManager.Instance.ToggleBeeper();
        }

        private void Start()
        {
            if (Instance == null)
                Debug.Log("[InputManager] Instance is null.");
        }

        // ── Public API ────────────────────────────────────────────────────────

        /// <summary>
        /// Disables every map, then enables only the requested one.
        /// Safe to call multiple times with the same map. The caller parameters are filled in by the
        /// compiler (they only feed the debug log), so existing calls stay unchanged.
        /// </summary>
        public void ChangeActionMap(INPUTACTION_MAP newMap,
            [CallerMemberName] string caller = "", [CallerFilePath] string callerFile = "")
        {
            if (logMapChanges)
                Debug.Log($"[InputManager] ChangeActionMap({newMap}) requested by " +
                        $"{Path.GetFileNameWithoutExtension(callerFile)}.{caller}() — current: {CurrentMap}" +
                        (CurrentMap == newMap ? " → IGNORED (already current)" : ""));

            if (CurrentMap == newMap) return;

            DisableAllMaps();
            CurrentMap = newMap;

            switch (newMap)
            {
                case INPUTACTION_MAP.Empty:       /* all maps disabled */         break;
                case INPUTACTION_MAP.UI:          Actions.UI.Enable();            break;
                case INPUTACTION_MAP.Rewards:     Actions.Rewards.Enable();       break;
                case INPUTACTION_MAP.Social:      Actions.Social.Enable();        break;
                case INPUTACTION_MAP.Dungeon:   Actions.Dungeon.Enable();     break;
                case INPUTACTION_MAP.Dialogue:    Actions.Dialogue.Enable();      break;
                case INPUTACTION_MAP.Combat:      Actions.Combat.Enable();        break;
            }

            if (logMapChanges)
                Debug.Log($"[InputManager] Map is now {CurrentMap}. Actually enabled: {EnabledMapsSummary()}");
        }

        private string EnabledMapsSummary()
        {
            var names = new List<string>();
            if (Actions.UI.enabled) names.Add("UI");
            if (Actions.Rewards.enabled) names.Add("Rewards");
            if (Actions.Social.enabled) names.Add("Social");
            if (Actions.Dungeon.enabled) names.Add("Dungeon");
            if (Actions.Dialogue.enabled) names.Add("Dialogue");
            if (Actions.Combat.enabled) names.Add("Combat");
            return names.Count == 0 ? "none" : string.Join(", ", names);
        }
        
        /// <summary>
        /// Switches to UI map, remembering the previous map so PopUIMap() can restore it.
        /// Useful for opening menus during Social, Dungeon, or Combat.
        /// </summary>
        public void PushUIMap()
        {
            _previousMap = CurrentMap;
            ChangeActionMap(INPUTACTION_MAP.UI);
        }

        /// <summary>
        /// Restores the map that was active before the last PushUIMap() call.
        /// </summary>
        public void PopUIMap()
        {
            ChangeActionMap(_previousMap);
        }

        /// <summary>
        /// Returns the Interact action of the given map, or null if that map has none.
        /// </summary>
        public InputAction GetInteractAction(INPUTACTION_MAP map) => map switch
        {
            INPUTACTION_MAP.Social  => Actions.Social.Interact,
            INPUTACTION_MAP.Dungeon => Actions.Dungeon.Interact,
            _ => null
        };

        // ── Internals ─────────────────────────────────────────────────────────
        private INPUTACTION_MAP _previousMap = INPUTACTION_MAP.Dungeon;

        private void DisableAllMaps()
        {
            Actions.UI.Disable();
            Actions.Rewards.Disable();
            Actions.Social.Disable();
            Actions.Dungeon.Disable();
            Actions.Dialogue.Disable();
            Actions.Combat.Disable();
        }
    }
}