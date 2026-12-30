using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.Localization;
using Core;
using Core.Clock;
using Core.TutorialSystem;

namespace PlantsPathCo.DialogueSystem
{
    public enum DisplayMode
    {
        TextOnly,
        VoiceOnly,
        Both
    }

    [Serializable]
    public struct DialoguePanel
    {
        [Tooltip("Dialogue panel to show/hide when a conversation starts or ends.")]
        public GameObject panelRoot;

        [Tooltip("Body text to show the dialogue lines/subtitles.")]
        public TextMeshProUGUI dialogueText;
        [Tooltip("Panel that contains the dialogue lines of the conversation.")]
        public GameObject conversationPanel;

        [Tooltip("Panel that contains the different answers to continue a conversation.")]
        public GameObject answerPanel;

        [Tooltip("Texts for the different answers.")]
        public TextMeshProUGUI[] answerLabels;

        [Tooltip("Root object of each answer button (the object to show/hide), same order as answerLabels. " +
        "If left empty, the label object itself is toggled.")]
        public GameObject[] answerButtons;

        [Tooltip("A frame for the illustration of the character who is speaking.")]
        public Image playerPortrait;
        public Image npcPortrait;

        [Tooltip("Text to show the name of the talker.")]
        public TextMeshProUGUI speakerNameText;
    }

    public class DialogueManager : MonoBehaviour
    {
        public static DialogueManager Instance;

        [Tooltip("Typewriter animation for the dialogue text. Optional: if empty, the text appears instantly.")]
        [SerializeField] private DialogueTextAnimator textAnimator;

        [Tooltip("Choose whether to display conversations only in the UI, using voice lines, or using both.")]
        [SerializeField] private DisplayMode displayMode = DisplayMode.Both;
        [Tooltip("Reference to the conversation currently being played. Used internally to track the active dialogue flow.")]
        [SerializeField] private ConversationSO currentConversation;

        private ConversationTrigger currentTrigger;

        [Tooltip("Current line index being played within the active conversation. Resets when changing conversations.")]
        [SerializeField] private int lineIndex;

        [SerializeField] private DialoguePanel dialoguePanel;

        [Tooltip("Audio Source from which the voice lines will be played.")]
        [SerializeField] private AudioSource audioSource;

        [Header("Portrait Highlight")]
        [SerializeField] private Color dimmedPortraitColor = new Color(0.45f, 0.45f, 0.45f, 1f);
        [SerializeField, Range(0.5f, 1f)] private float dimmedPortraitScale = 0.95f;
        [SerializeField] private float highlightDuration = 0.2f;

        // NPC currently on stage. Only Npc-side lines change it, so player lines keep the same NPC.
        private SpeakerSO currentNpc;

        [Header("Input Actions (up to 4)")]
        [SerializeField] private InputActionReference[] choiceInputs = new InputActionReference[4];

        [Header("Events")]
        public UnityEvent<ConversationSO> onConversationStart;
        public UnityEvent<ConversationSO> onConversationEnd;
        public UnityEvent<DialogueLine> onLineDisplayed;
        public UnityEvent<AnswerOption, int> onChoiceSelected;

        private Coroutine runningCoroutine;
        private INPUTACTION_MAP? mapBeforeDialogue;
        private bool clockPausedByDialogue;
        private bool advanceRequested;
        private bool skipping;
        private bool suspended;
        private bool aborted;

        private struct Request
        {
            public ConversationSO conversation;
            public ConversationTrigger trigger;
            public bool canAbandon;
            public Action<bool> onFinished;
        }

        // Conversations waiting for the current one to finish
        private readonly Queue<Request> queue = new();
        private bool canAbandonCurrent = true;
        private Action<bool> currentOnFinished;

        // Answer picked with a button click; consumed by WaitForAnswer. -1 = none.
        private int clickedChoice = -1;
        private bool awaitingAnswer;

        // Cache of currently active answer LocalizedStrings, in the same order as line.answers,
        // so we can map an input index back to the correct AnswerOption/nextConversation.
        private int[] activeAnswerIndices = new int[4];

        public bool IsTalking => runningCoroutine != null;

        /// <summary>Holds the running conversation and hides the panel while another screen is open.</summary>
        public bool Suspend()
        {
            if (runningCoroutine == null || suspended) return false;

            suspended = true;
            advanceRequested = false;
            skipping = false;
            if (dialoguePanel.panelRoot != null) dialoguePanel.panelRoot.SetActive(false);
            return true;
        }

        /// <summary>Continues a suspended conversation, or closes it if <paramref name="keepTalking"/> is false.</summary>
        public void Resume(bool keepTalking = true)
        {
            if (!suspended) return;

            suspended = false;
            advanceRequested = false;
            skipping = false;

            if (!keepTalking) aborted = true; // PlayConversation closes it
            else if (dialoguePanel.panelRoot != null) dialoguePanel.panelRoot.SetActive(true);
        }

        private void Awake()
        {
            if (Instance == null)
                Instance = this;
            else
                Destroy(this);

            if (textAnimator == null && dialoguePanel.dialogueText != null)
                textAnimator = dialoguePanel.dialogueText.GetComponent<DialogueTextAnimator>();
        }

        private void OnEnable()
        {
            foreach (var input in choiceInputs)
                if (input != null) input.action.Enable();
        }

        private void OnDisable()
        {
            TutorialManager.Instance?.SetBlocked("dialogue", false);
            
            foreach (var input in choiceInputs)
                if (input != null) input.action.Disable();

            if (clockPausedByDialogue)
            {
                GameClock.ReleasePause(CLOCK_PAUSE_REASON.Dialogue);
                clockPausedByDialogue = false;
            }

            UnsubscribeDialogueInput();
            queue.Clear();
        }

        /// <summary>
        /// Switches to the Dialogue map and pauses the clock. Safe to call while a conversation is already
        /// running: the map to restore and the pause are captured only once.
        /// </summary>
        private void EnterDialogueState()
        {
            InputManager input = InputManager.Instance;

            // Capture the map only on the first entry, and never capture Dialogue itself.
            if (mapBeforeDialogue == null && input.CurrentMap != INPUTACTION_MAP.Dialogue)
                mapBeforeDialogue = input.CurrentMap;

            input.ChangeActionMap(INPUTACTION_MAP.Dialogue);

            if (!clockPausedByDialogue)
            {
                GameClock.RequestPause(CLOCK_PAUSE_REASON.Dialogue);
                clockPausedByDialogue = true;
            }
        }

        /// <summary>Restores the map that was active before the conversation and resumes the clock.</summary>
        private void ExitDialogueState()
        {
            if (InputManager.Instance != null)
            {
                // Fallback keeps the player controllable if the previous map was never captured.
                InputManager.Instance.ChangeActionMap(mapBeforeDialogue ?? INPUTACTION_MAP.Dungeon);
            }
            mapBeforeDialogue = null;

            if (clockPausedByDialogue)
            {
                GameClock.ReleasePause(CLOCK_PAUSE_REASON.Dialogue);
                clockPausedByDialogue = false;
            }
        }

        /// <summary>Función para empezar una conversación, requiere de un ConversationSO.</summary>
        public void StartConversation(ConversationSO conversation, ConversationTrigger trigger)
        {
            var request = new Request { conversation = conversation, trigger = trigger, canAbandon = true };
            if (!IsValid(conversation)) return;

            // Locked and code-played conversations are never replaced
            if (IsTalking && (!canAbandonCurrent || currentOnFinished != null)) queue.Enqueue(request);
            else Begin(request);
        }

        /// <summary>
        /// Plays a conversation that does not come from an NPC. If another one is running, it is queued.
        /// </summary>
        /// <param name="conversation">Conversation to play.</param>
        /// <param name="canAbandon">If false, the player cannot abandon or skip it, and answers never time out.</param>
        /// <param name="onFinished">Called when it ends; true if it was completed.</param>
        /// <returns>True if the conversation was started or queued.</returns>
        public bool Play(ConversationSO conversation, bool canAbandon = false, Action<bool> onFinished = null)
        {
            if (!IsValid(conversation)) return false;

            var request = new Request { conversation = conversation, canAbandon = canAbandon, onFinished = onFinished };

            if (IsTalking) queue.Enqueue(request);
            else Begin(request);
            return true;
        }

        private static bool IsValid(ConversationSO conversation) =>
            conversation != null && conversation.lines != null && conversation.lines.Length > 0;

        private void Begin(Request request)
        {
            ConversationSO conversation = request.conversation;
            ConversationTrigger trigger = request.trigger;

            if (runningCoroutine != null)
                StopCoroutine(runningCoroutine);

            canAbandonCurrent = request.canAbandon;
            currentOnFinished = request.onFinished;

            currentConversation = conversation;
            currentTrigger = trigger;
            lineIndex = 0;
            currentNpc = null;
            suspended = false;
            aborted = false;


            EnterDialogueState();

            SubscribeDialogueInput();
            skipping = false;
            advanceRequested = false;

            // Panel stays hidden until the first line is fully resolved (see PlayLine).
            if (dialoguePanel.dialogueText != null)
                dialoguePanel.dialogueText.text = string.Empty;

            HideAnswers();

            onConversationStart?.Invoke(conversation);

            TutorialManager.Instance?.SetBlocked("dialogue", true);
            TutorialSignals.Raise("conversation_started");

            runningCoroutine = StartCoroutine(PlayConversation());
        }

        /// <summary>Method to stop a conversation.</summary>
        public void StopConversation()
        {
            if (runningCoroutine != null)
                StopCoroutine(runningCoroutine);
            EndConversation(false);
        }

        private IEnumerator PlayConversation()
        {
            while (currentConversation != null && lineIndex < currentConversation.lines.Length)
            {
                DialogueLine line = currentConversation.lines[lineIndex];
                yield return PlayLine(line);
                RunActions(line.actions);
                while (suspended) yield return null;
                if (aborted) break;

                if (line.HasAnswers())
                {
                    skipping = false;          // never auto-skip a decision
                    advanceRequested = false;
                    ConversationSO next = null;
                    ApplyPortraits(DialogueSide.Player, false);
                    yield return WaitForAnswer(line, result => next = result);
                    if (aborted) break;

                    if (next != null)
                    {
                        currentConversation = next;
                        lineIndex = 0;
                        continue;
                    }
                    break;
                }

                lineIndex++;
            }

            EndConversation(!aborted);
        }

        // Resolves a LocalizedString against the currently selected Locale.
        // Blocks the coroutine (not the whole game) until the string/table is loaded.
        private IEnumerator ResolveLocalizedString(LocalizedString localizedString, Action<string> onResolved)
        {
            if (localizedString == null || localizedString.IsEmpty)
            {
                onResolved(string.Empty);
                yield break;
            }

            var op = localizedString.GetLocalizedStringAsync();
            yield return op;
            onResolved(op.Result);
        }

        // Resolves a LocalizedAudioClip against the currently selected Locale.
        // Returns null if the field is empty (no voice line configured for this line/locale),
        // which is a perfectly valid state — voice lines are optional.
        private IEnumerator ResolveLocalizedAudioClip(LocalizedAudioClip localizedAudioClip, Action<AudioClip> onResolved)
        {
            if (localizedAudioClip == null || localizedAudioClip.IsEmpty)
            {
                onResolved(null);
                yield break;
            }

            var op = localizedAudioClip.LoadAssetAsync();
            yield return op;
            onResolved(op.Result);
        }

        private IEnumerator PlayLine(DialogueLine line)
        {
            // 1. Resolve everything. Nothing touches the UI yet.
            string speakerName = null;
            if (line.speaker != null && dialoguePanel.speakerNameText != null)
                yield return ResolveLocalizedString(line.speaker.speakerName, result => speakerName = result);

            string text = string.Empty;
            yield return ResolveLocalizedString(line.dialogueText, result => text = result);

            bool showText = (displayMode == DisplayMode.TextOnly || displayMode == DisplayMode.Both);
            bool playVoice = (displayMode == DisplayMode.VoiceOnly || displayMode == DisplayMode.Both);

            AudioClip clip = null;
            if (playVoice)
                yield return ResolveLocalizedAudioClip(line.voiceLine, result => clip = result);

            // 2. Apply to the UI and reveal the panel.
            ApplyLine(line, speakerName);

            // The panel must be active before the animator builds the TMP mesh (TMP can't
            // generate geometry on an inactive object). No placeholder shows, because the text
            // was cleared in StartConversation and the animator hides it on the same frame.
            ShowPanel();

            if (showText && dialoguePanel.dialogueText != null)
            {
                if (textAnimator != null) textAnimator.Play(text);
                else dialoguePanel.dialogueText.text = text;
            }

            // 3. Wait for the line
            if (playVoice && audioSource != null && clip != null)
            {
                audioSource.clip = clip;
                audioSource.Play();
                yield return WaitForLine(clip.length);
                audioSource.Stop();
            }
            else if (showText)
            {
                float duration = Mathf.Max(2f, text.Length * 0.06f);
                yield return WaitForLine(duration);
            }
            else
            {
                yield return null;
            }

            onLineDisplayed?.Invoke(line);
        }

        private IEnumerator WaitForAnswer(DialogueLine line, Action<ConversationSO> callback)
        {
            clickedChoice = -1;                                  
            yield return ShowAnswers(line);

            // Skip one frame so the press that ended the line can't also pick an answer.
            yield return null;

            awaitingAnswer = true;                                
            float timer = 0f;
            int chosenIndex = -1;

            // Locked conversations wait for the player's decision
            while (!canAbandonCurrent || timer < line.answerTimeout)
            {
                if (clickedChoice >= 0)
                {
                    if (IsAnswerActive(line, clickedChoice))
                    {
                        chosenIndex = clickedChoice;
                        break;
                    }
                    clickedChoice = -1;
                }

                for (int i = 0; i < choiceInputs.Length; i++)
                {
                    if (choiceInputs[i] != null &&
                        IsAnswerActive(line, i) &&
                        choiceInputs[i].action.WasPressedThisFrame())
                    {
                        chosenIndex = i;
                        break;
                    }
                }
                if (chosenIndex >= 0) break;

                timer += Time.deltaTime;
                yield return null;
            }

            awaitingAnswer = false;                               // NEW
            clickedChoice = -1;                                   // NEW
            HideAnswers();

            if (chosenIndex >= 0 && chosenIndex < line.answers.Length)
            {
                AnswerOption chosen = line.answers[chosenIndex];
                onChoiceSelected?.Invoke(chosen, chosenIndex);
                RunActions(chosen);
                while (suspended) yield return null;
                callback(chosen.nextConversation);
            }
            else
            {
                callback(line.noResponseConversation);
            }
        }

        private void RunActions(AnswerOption option) => RunActions(option.actions);

        private void RunActions(DialogueActionSO[] actions)
        {
            if (actions == null) return;

            foreach (DialogueActionSO action in actions)
            {
                if (action != null) action.Execute(currentTrigger);
            }
        }

        private void ApplyLine(DialogueLine line, string resolvedName)
        {
            // Evaluated before ShowPanel(): on the first line the highlight is set instantly.
            bool instant = dialoguePanel.panelRoot != null && !dialoguePanel.panelRoot.activeSelf;

            // Only Npc-side lines change which NPC is on stage; player and narrator lines keep it.
            if (line.speaker != null && line.side == DialogueSide.Npc)
                currentNpc = line.speaker;

            ApplyPortraits(line.side, instant);

            if (dialoguePanel.speakerNameText != null && resolvedName != null)
                dialoguePanel.speakerNameText.text = resolvedName;
        }

        private void ApplyPortraits(DialogueSide side, bool instant)
        {
            SetPortrait(dialoguePanel.npcPortrait, currentNpc != null ? currentNpc.portrait : null);
            SetPortrait(dialoguePanel.playerPortrait, currentNpc != null ? currentNpc.playerPortrait : null);

            SetHighlight(dialoguePanel.npcPortrait, side == DialogueSide.Npc, instant);
            SetHighlight(dialoguePanel.playerPortrait, side == DialogueSide.Player, instant);
        }

        private static void SetPortrait(Image image, Sprite sprite)
        {
            if (image == null) return;
            image.sprite = sprite;
            image.gameObject.SetActive(sprite != null); // No sprite, no portrait (or its frame).
        }

        private void SetHighlight(Image image, bool highlighted, bool instant)
        {
            if (image == null) return;

            Color color = highlighted ? Color.white : dimmedPortraitColor;
            float scale = highlighted ? 1f : dimmedPortraitScale;

            image.DOKill();
            image.rectTransform.DOKill();

            if (instant || highlightDuration <= 0f)
            {
                image.color = color;
                image.rectTransform.localScale = Vector3.one * scale;
                return;
            }

            image.DOColor(color, highlightDuration).SetUpdate(true);
            image.rectTransform.DOScale(scale, highlightDuration).SetUpdate(true);
        }

        private void ShowPanel()
        {
            if (dialoguePanel.panelRoot != null && !dialoguePanel.panelRoot.activeSelf)
                dialoguePanel.panelRoot.SetActive(true);
                dialoguePanel.conversationPanel.SetActive(true);
        }

        private IEnumerator ShowAnswers(DialogueLine line)
        {
            if (dialoguePanel.answerPanel == null) yield break;

            if (dialoguePanel.answerLabels == null)
            {
                dialoguePanel.conversationPanel.SetActive(false);
                dialoguePanel.answerPanel.SetActive(true);
                yield break;
            }

            if (dialoguePanel.conversationPanel != null)
                dialoguePanel.conversationPanel.SetActive(false);

            int slots = dialoguePanel.answerLabels.Length;
            bool[] active = new bool[slots];
            string[] texts = new string[slots];

            // 1. Count and resolve every answer while the panel is still hidden.
            for (int i = 0; i < slots; i++)
            {
                active[i] = IsAnswerActive(line, i);
                if (!active[i]) continue;

                string resolved = string.Empty;
                yield return ResolveLocalizedString(line.answers[i].answerText, result => resolved = result);
                texts[i] = resolved;
            }

            // 2. Configure every slot in the same frame, no waiting in between.
            for (int i = 0; i < slots; i++)
            {
                GameObject root = GetAnswerRoot(i);
                if (root != null) root.SetActive(active[i]);

                var label = dialoguePanel.answerLabels[i];
                if (!active[i] || label == null) continue;

                label.gameObject.SetActive(true);
                label.text = texts[i];
            }

            // 3. Reveal the panel last, already showing the final state.
            dialoguePanel.answerPanel.SetActive(true);
        }

        private void HideAnswers()
        {
            if (dialoguePanel.answerPanel != null)
                dialoguePanel.answerPanel.SetActive(false);
        }

        private void EndConversation(bool completed)
        {
            if (audioSource != null) audioSource.Stop();
            UnsubscribeDialogueInput();
            skipping = false;
            advanceRequested = false;
            suspended = false;

            awaitingAnswer = false;
            clickedChoice = -1;
            HideAnswers();

            if (dialoguePanel.dialogueText != null)
                dialoguePanel.dialogueText.text = string.Empty;

            if (dialoguePanel.panelRoot != null)
                dialoguePanel.panelRoot.SetActive(false);

            if (currentTrigger != null)
            {
                currentTrigger.playing = false;
                if (!completed) currentTrigger.DiscardQuestInteraction(); // abandoned: it doesn't count
                currentTrigger.AdvanceConversation();
            }

            onConversationEnd?.Invoke(currentConversation);

            TutorialManager.Instance?.SetBlocked("dialogue", false);

            currentConversation = null;
            currentTrigger = null;
            runningCoroutine = null;
            canAbandonCurrent = true;

            Action<bool> finished = currentOnFinished;
            currentOnFinished = null;
            finished?.Invoke(completed);

            // The callback may have started a new conversation already
            if (runningCoroutine != null) return;

            // Stay in dialogue state between queued conversations
            if (queue.Count > 0)
                Begin(queue.Dequeue());
            else if (mapBeforeDialogue != null || clockPausedByDialogue)
                ExitDialogueState();
        }

        private void SubscribeDialogueInput()
        {
            if (InputManager.Instance == null) return;
            UnsubscribeDialogueInput(); // idempotent: StartConversation can be called mid-conversation

            var d = InputManager.Instance.Dialogue;
            d.CompleteLineConfirmSelection.performed += OnAdvance;
            d.SkipConversation.performed += OnSkipPerformed;   // hold completed
            d.SkipConversation.canceled += OnSkipCanceled;     // released
            d.AbandonConversation.performed += OnAbandon;      // hold completed
        }

        private void UnsubscribeDialogueInput()
        {
            if (InputManager.Instance == null || InputManager.Instance.Actions == null) return;

            var d = InputManager.Instance.Dialogue;
            d.CompleteLineConfirmSelection.performed -= OnAdvance;
            d.SkipConversation.performed -= OnSkipPerformed;
            d.SkipConversation.canceled -= OnSkipCanceled;
            d.AbandonConversation.performed -= OnAbandon;
        }

        private void OnAdvance(InputAction.CallbackContext ctx) => advanceRequested = true;
        private void OnSkipPerformed(InputAction.CallbackContext ctx) => skipping = canAbandonCurrent;
        private void OnSkipCanceled(InputAction.CallbackContext ctx) => skipping = false;
        private void OnAbandon(InputAction.CallbackContext ctx)
        {
            if (!suspended && canAbandonCurrent) StopConversation();
        }

        // Waits for the line to end. First advance press while typing completes the text;
        // the next press (or auto-advance, or skip) moves on.
        private IEnumerator WaitForLine(float seconds)
        {
            advanceRequested = false;
            float t = 0f;

            while (true)
            {
                bool revealing = textAnimator != null && textAnimator.IsRevealing;

                if (skipping)
                    break;

                if (advanceRequested)
                {
                    advanceRequested = false;

                    if (revealing)
                        textAnimator.Complete();   // first press: finish the text
                    else
                        break;                     // second press: next line
                }
                else if (t >= seconds && !revealing)
                {
                    break;                         // auto-advance
                }

                t += Time.deltaTime;
                yield return null;
            }

            if (textAnimator != null) textAnimator.Complete(); // never leave a half-animated line behind
            advanceRequested = false;
        }

        private static bool IsAnswerActive(DialogueLine line, int i) =>
            line.answers != null &&
            i < line.answers.Length &&
            line.answers[i].answerText != null &&
            !line.answers[i].answerText.IsEmpty;

        private GameObject GetAnswerRoot(int i)
        {
            var buttons = dialoguePanel.answerButtons;
            if (buttons != null && i < buttons.Length && buttons[i] != null)
                return buttons[i];

            var label = dialoguePanel.answerLabels[i];
            return label != null ? label.gameObject : null;
        }

        /// <summary>
        /// Picks an answer by slot index (0-based, same order as DialogueLine.answers).
        /// Called by the answer buttons, or usable from a Button's OnClick in the Inspector.
        /// Ignored when no answer is being awaited.
        /// </summary>
        public void SelectAnswer(int index)
        {
            if (!awaitingAnswer) return;
            clickedChoice = index;
        }

        /// <summary>Hooks each button in dialoguePanel.answerButtons to SelectAnswer with its slot index.</summary>
        private void WireAnswerButtons()
        {
            GameObject[] buttons = dialoguePanel.answerButtons;
            if (buttons == null) return;

            for (int i = 0; i < buttons.Length; i++)
            {
                if (buttons[i] == null) continue;

                Button button = buttons[i].GetComponent<Button>();
                if (button == null) button = buttons[i].GetComponentInChildren<Button>(true);
                if (button == null) continue;

                int index = i; // Captured copy, otherwise every button would report the last index.
                button.onClick.AddListener(() => SelectAnswer(index));
            }
        }
    }
}