using System.IO;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using PlantsPathCo.DialogueSystem;
using Core.TutorialSystem;
using Core.UI.Beeper;
using Core.QuestsSystem;
using Core.ChallengesSystem;

namespace Core
{
    /// <summary>
    /// Persistent owner of every UI element: pause menu, party backpack screen, on-screen logs,
    /// beeper and the end-of-day screen. Game state (pause, combat flag, money) lives in
    /// <see cref="GameManager"/>; this class only reacts to it.
    /// </summary>
    public class UIManager : MonoBehaviour
    {
        public static UIManager Instance { get; private set; }

        [Header("HUD")]
        [Tooltip("Input hints shown while exploring. Hidden while the game is paused.")]
        public GameObject inputsHints;

        [Header("Beeper")]
        [Tooltip("Object with the Beeper component.")]
        [SerializeField] private GameObject beeper;

        [Header("Pause Menu")]
        [Tooltip("Root object of the whole pause menu.")]
        [SerializeField] private GameObject pauseMenu;
        [SerializeField] private GameObject mainPanel;
        [SerializeField] private GameObject optionsPanel;

        /// <summary>True when a pause menu is assigned, so pausing cannot soft-lock the game.</summary>
        public bool CanShowPauseMenu => pauseMenu != null;

        private GameManager gameManager;
        private InputManager inputManager;
        private Beeper beeperController;

        private InputActionReference navigateReference;
        private InputActionReference confirmReference;
        private InputActionReference cancelReference;

        // Logs
        private readonly Dictionary<TMP_Text, List<TimedLogMessage>> timedLogMessages = new();
        private int nextLogMessageId;
        private const float LogMessageDuration = 3f;

        private sealed class TimedLogMessage
        {
            public int id;
            public string message;
        }

        private bool InCombat => gameManager != null && gameManager.isInCombat;

        private bool inConversation;

        private static readonly string[] ProgressSaveFiles = { "quests.json", "challenges.json", "tutorials.json" };

        #region Lifecycle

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
            if (Instance != this) return;

            SetUpBeeper();
            SetUpPauseMenu();
            SubscribeToGameManager();
            SubscribeToInput();
            SubscribeToRunManager();
            SubscribeToDialogueManager();
        }

        private void OnDestroy()
        {
            if (Instance != this) return;

            if (navigateReference != null) Destroy(navigateReference);
            if (confirmReference != null) Destroy(confirmReference);
            if (cancelReference != null) Destroy(cancelReference);

            if (inputManager != null)
                inputManager.UI.CancelBack.performed -= OnPauseMenuCancel;

            if (gameManager != null)
            {
                gameManager.OnPauseChanged -= HandlePauseChanged;
                gameManager.OnCombatStateChanged -= HandleCombatStateChanged;
                gameManager.OnPauseChanged       -= HandlePauseChanged;
                gameManager.OnPauseReasonChanged -= HandlePauseReasonChanged;
            }

            if (RunManager.Instance != null)
                RunManager.Instance.OnEndScreenRequested -= ShowEndOfDayScreen;

            if (DialogueManager.Instance != null)
            {
                DialogueManager.Instance.onConversationStart.RemoveListener(HandleConversationStart);
                DialogueManager.Instance.onConversationEnd.RemoveListener(HandleConversationEnd);
            }

            Instance = null;
        }

        private void SetUpBeeper()
        {
            if (beeper == null) return;

            beeperController = beeper.GetComponent<Beeper>();
            if (beeperController == null)
                Debug.LogError($"[{nameof(UIManager)}] The assigned Beeper object is missing its " +
                               $"{nameof(Beeper)} component.", beeper);
            else
                beeperController.Hide();
        }

        private void SetUpPauseMenu()
        {
            if (pauseMenu == null)
                Debug.LogError($"[{nameof(UIManager)}] Pause menu is not assigned. " +
                               "Assign the Pause Menu object in the Inspector.", this);

            if (mainPanel != null) mainPanel.SetActive(false);
            if (optionsPanel != null) optionsPanel.SetActive(false);
        }

        private void SubscribeToGameManager()
        {
            gameManager = GameManager.Instance;
            if (gameManager == null)
            {
                Debug.LogError($"[{nameof(UIManager)}] {nameof(GameManager)} is not available.", this);
                return;
            }

            gameManager.OnPauseChanged       += HandlePauseChanged;
            gameManager.OnPauseReasonChanged += HandlePauseReasonChanged;
            gameManager.OnCombatStateChanged += HandleCombatStateChanged;
        }

        private void SubscribeToInput()
        {
            // Resolve the sibling singleton after every scene object's Awake has run.
            inputManager = InputManager.Instance;
            if (inputManager == null)
            {
                Debug.LogError($"[{nameof(UIManager)}] {nameof(InputManager)} is not available.", this);
                return;
            }

            navigateReference = InputActionReference.Create(inputManager.Actions.UI.Navigate);
            confirmReference = InputActionReference.Create(inputManager.Actions.UI.Confirm);
            cancelReference = InputActionReference.Create(inputManager.Actions.UI.CancelBack);

            inputManager.UI.CancelBack.performed += OnPauseMenuCancel;
        }

        private void SubscribeToRunManager()
        {
            if (RunManager.Instance == null)
            {
                Debug.LogError("[UIManager] Failed to subscribe to RunManager, instance is null");
                return;
            }
            RunManager.Instance.OnEndScreenRequested += ShowEndOfDayScreen;
        }

        private void SubscribeToDialogueManager()
        {
            if (DialogueManager.Instance == null)
            {
                Debug.LogError($"[{nameof(UIManager)}] {nameof(DialogueManager)} is not available.", this);
                return;
            }

            DialogueManager.Instance.onConversationStart.AddListener(HandleConversationStart);
            DialogueManager.Instance.onConversationEnd.AddListener(HandleConversationEnd);
        }

        #endregion

        #region End of day

        private void ShowEndOfDayScreen(END_CYCLE_REASONS reason)
        {
            // TODO: animate change of day, then come back to prev day and Merna vc plays repeting cycle
            InputManager.Instance.ChangeActionMap(INPUTACTION_MAP.UI);
        }

        /// <summary>Hook this to the Continue button's OnClick.</summary>
        public void OnContinuePressed() => RunManager.Instance.ConfirmEndOfDay();

        #endregion

        #region Pause menu
        
        private void HandlePauseChanged(bool isPaused) => UpdateInputHints();

        private void HandlePauseReasonChanged(PAUSE_REASON reason, bool isPaused)
        {
            if (reason != PAUSE_REASON.Menu || pauseMenu == null) return;

            if (isPaused)
            {
                pauseMenu.SetActive(true);
                ClosePauseMenuPanel();
                ConfigurePauseMenuInputModule();
                SelectFirstPauseMenuControl();
            }
            else
            {
                pauseMenu.SetActive(false);
            }
        }

        private void HandleCombatStateChanged(bool inCombat)
        {
            UpdateInputHints();
        }
        
        private void OnPauseMenuCancel(InputAction.CallbackContext context) => HandlePauseMenuCancel();

        private void HandlePauseMenuCancel()
        {
            if (beeperController != null && beeperController.IsVisible)
            {
                beeperController.Back();
                return;
            }

            if (gameManager == null || !gameManager.IsPausedBy(PAUSE_REASON.Menu))
                return;

            if (mainPanel != null && mainPanel.activeSelf)
            {
                ClosePauseMenuPanel();
                SelectFirstPauseMenuControl();
                return;
            }

            gameManager.TogglePauseMenu();
        }

        /// <summary>Resume button / back action: closes the innermost open panel, then the menu.</summary>
        public void Resume() => HandlePauseMenuCancel();

        public void OpenOptions()
        {
            SetPauseMenuPanelActive(optionsPanel, nameof(optionsPanel));
        }

        private void SetPauseMenuPanelActive(GameObject panel, string panelName)
        {
            if (panel == null)
            {
                Debug.LogError($"[{nameof(UIManager)}] {panelName} is not assigned.", this);
                return;
            }

            if (mainPanel == null)
            {
                Debug.LogError($"[{nameof(UIManager)}] {nameof(mainPanel)} is not assigned.", this);
                return;
            }

            mainPanel.SetActive(true);
            panel.SetActive(true);
            SelectFirstControl(panel);
        }

        private void ClosePauseMenuPanel()
        {
            if (optionsPanel != null) optionsPanel.SetActive(false);
            if (mainPanel != null) mainPanel.SetActive(false);
        }

        public void ConfigurePauseMenuInputModule()
        {
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null)
            {
                Debug.LogError($"[{nameof(UIManager)}] Cannot configure pause-menu navigation: " +
                               $"{nameof(EventSystem)}.current is null.", this);
                return;
            }

            InputSystemUIInputModule uiInputModule =
                eventSystem.GetComponent<InputSystemUIInputModule>();
            if (uiInputModule == null)
            {
                Debug.LogError($"[{nameof(UIManager)}] The {nameof(EventSystem)} has no " +
                               $"{nameof(InputSystemUIInputModule)}.", this);
                return;
            }

            uiInputModule.enabled = false;
            uiInputModule.move = navigateReference;
            uiInputModule.submit = confirmReference;
            uiInputModule.cancel = cancelReference;
            uiInputModule.enabled = true;
        }

        private void SelectFirstPauseMenuControl()
        {
            if (pauseMenu == null)
                return;

            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null)
            {
                Debug.LogError($"[{nameof(UIManager)}] Cannot select a pause-menu control: " +
                               $"{nameof(EventSystem)}.current is null.", this);
                return;
            }

            Selectable[] controls = pauseMenu.GetComponentsInChildren<Selectable>();
            foreach (Selectable control in controls)
            {
                if (control == null || !control.isActiveAndEnabled || !control.IsInteractable())
                    continue;

                if (mainPanel != null &&
                    (control.transform == mainPanel.transform ||
                     control.transform.IsChildOf(mainPanel.transform)))
                    continue;

                eventSystem.SetSelectedGameObject(control.gameObject);
                return;
            }

            Debug.LogWarning($"[{nameof(UIManager)}] Pause menu sidebar has no active, interactable " +
                             $"{nameof(Selectable)} to focus for gamepad navigation.", this);
        }

        private void SelectFirstControl(GameObject selectionRoot)
        {
            if (selectionRoot == null)
                return;

            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null)
            {
                Debug.LogError($"[{nameof(UIManager)}] Cannot select a pause-menu control: " +
                               $"{nameof(EventSystem)}.current is null.", this);
                return;
            }

            Selectable[] controls = selectionRoot.GetComponentsInChildren<Selectable>();
            foreach (Selectable control in controls)
            {
                if (control == null || !control.isActiveAndEnabled || !control.IsInteractable())
                    continue;

                eventSystem.SetSelectedGameObject(control.gameObject);
                return;
            }

            Debug.LogWarning($"[{nameof(UIManager)}] Panel '{selectionRoot.name}' has no active, " +
                             $"interactable {nameof(Selectable)} to focus for gamepad navigation.", this);
        }

        #endregion

        #region Beeper

        public void ToggleBeeper()
        {
            if (gameManager == null || inputManager == null) return;

            if (beeperController == null)
            {
                Debug.LogError($"[{nameof(UIManager)}] Beeper is not assigned or does not have a " +
                            $"{nameof(Beeper)} component.", this);
                return;
            }

            if (beeperController.IsVisible) { CloseBeeper(); return; }

            if (gameManager.isInCombat || gameManager.paused) return;
            if (inputManager.CurrentMap != INPUTACTION_MAP.Dungeon &&
                inputManager.CurrentMap != INPUTACTION_MAP.Social) return;

            OpenBeeper();
        }

        private void OpenBeeper()
        {
            if (!gameManager.SetPaused(PAUSE_REASON.Beeper, true)) return;
            ConfigurePauseMenuInputModule();   // EventSystem → UI map actions (map is already pushed)
            beeperController.Show();
        }

        private void CloseBeeper()
        {
            beeperController.Close();          // no-op if it already closed itself
            gameManager.SetPaused(PAUSE_REASON.Beeper, false);
        }

        #endregion

        #region Logs

        public void ShowCombatLog(string message)
        {
            Scene combatScene = SceneManager.GetSceneByName("CombatStage");
            TMP_Text combatLogText = FindLogTextInScene(combatScene);
            AppendTimedLog(combatLogText, message, "CombatStage scene");
        }

        private void AppendTimedLog(TMP_Text text, string message, string sceneDescription)
        {
            if (text == null)
            {
                Debug.LogError($"[{nameof(UIManager)}] Could not find a TMP text on a GameObject " +
                               $"named '[Log Text]' in the {sceneDescription}.");
                return;
            }

            if (!timedLogMessages.TryGetValue(text, out List<TimedLogMessage> messages))
            {
                messages = new List<TimedLogMessage>();
                timedLogMessages.Add(text, messages);
            }

            TimedLogMessage entry = new()
            {
                id = nextLogMessageId++,
                message = message ?? string.Empty
            };
            messages.Add(entry);
            UpdateTimedLogText(text, messages);
            StartCoroutine(ExpireLogMessage(text, entry.id));
        }

        private IEnumerator ExpireLogMessage(TMP_Text text, int messageId)
        {
            yield return new WaitForSecondsRealtime(LogMessageDuration);

            if (text == null || !timedLogMessages.TryGetValue(text, out List<TimedLogMessage> messages))
                yield break;

            messages.RemoveAll(entry => entry.id == messageId);
            if (messages.Count == 0)
            {
                timedLogMessages.Remove(text);
                text.text = string.Empty;
                yield break;
            }

            UpdateTimedLogText(text, messages);
        }

        private static void UpdateTimedLogText(TMP_Text text, List<TimedLogMessage> messages)
        {
            text.text = string.Join("\n", messages.ConvertAll(entry => entry.message));
        }

        private static TMP_Text FindLogTextInScene(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
                return null;

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
                    if (text.gameObject.name == "[Log Text]")
                        return text;
            }

            return null;
        }

        #endregion

        #region INPUT HINTS
        private void HandleConversationStart(ConversationSO conversation)
        {
            inConversation = true;
            UpdateInputHints();
        }

        private void HandleConversationEnd(ConversationSO conversation)
        {
            inConversation = false;
            UpdateInputHints();
        }

        /// <summary>
        /// Centraliza la visibilidad de las pistas de input. Se ocultan durante pausa,
        /// combate o conversación; en cualquier otro caso se muestran.
        /// </summary>
        private void UpdateInputHints()
        {
            if (inputsHints == null) return;

            bool shouldShow = gameManager != null
                        && !gameManager.paused
                        && !InCombat
                        && !inConversation;

            inputsHints.SetActive(shouldShow);
        }

        public void ToggleinputHints()
        {
            if (inputsHints.activeSelf)
            {
                inputsHints.SetActive(false);
            }
            else
            {
                inputsHints.SetActive(true);
            }
        }

        #endregion
    
        /// <summary>
        /// Wipes quest, challenge and tutorial progress, then deletes their save files.
        /// Temporary tool until the real save system exists. Assign it to a button, ideally behind a confirmation.
        /// </summary>
        public void ResetAllProgress()
        {
            // Live managers hold their state in memory and would write it back on quit,
            // so they are cleared first and the files are deleted afterwards.
            if (TutorialManager.Instance != null)
                TutorialManager.Instance.ResetProgress();

            if (QuestManager.Instance != null)
                QuestManager.Instance.BeginRun(); // Clears quest states and objective progress.

            if (ChallengeManager.Instance != null)
                ChallengeManager.Instance.ResetAllProgress(); // TO ADD: must also clear Lifetime progress and unlock keys.

            DeleteProgressFiles();

            Debug.Log("[UIManager] Player progress reset.");
        }

        private static void DeleteProgressFiles()
        {
            foreach (string fileName in ProgressSaveFiles)
            {
                string path = Path.Combine(Application.persistentDataPath, fileName);

                // Also remove leftovers from interrupted writes and unreadable files.
                foreach (string suffix in new[] { "", ".tmp", ".corrupt" })
                {
                    try
                    {
                        if (File.Exists(path + suffix)) File.Delete(path + suffix);
                    }
                    catch (System.Exception e)
                    {
                        Debug.LogWarning($"[UIManager] Could not delete '{path + suffix}': {e.Message}");
                    }
                }
            }
        }
    }
}