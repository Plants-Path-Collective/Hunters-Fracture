using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Core.CombatSystem;
using Core.CombatSystem.Backpack;
using Core.ChallengesSystem;
using Core.CombatSystem.Units;
using Core.QuestsSystem;
using Core.TutorialSystem;
using TMPro;

namespace Core.UI.Beeper
{
    /// <summary>
    /// Pause-menu-like overlay (view only). Owns its panels, a back-stack to navigate between them,
    /// the backpack list and the "use consumable on a party member" flow.
    /// Pausing and input-map switching are handled by <see cref="GameManager"/> / UIManager;
    /// this class raises <see cref="CloseRequested"/> when the player backs out of the last panel.
    /// </summary>
    public class Beeper : MonoBehaviour
    {
        [SerializeField] private GameObject beeperVisuals;

        [Header("Juice (Placeholder)")]
        [SerializeField, Min(0f)] private float introDuration = 0.35f;
        [SerializeField, Min(0f)] private float outroDuration = 0.35f;
        [SerializeField] private float hiddenPositionY = -1080f;

        [Header("Selection")]
        [Tooltip("Side-menu control focused when the beeper opens (the Options button).")]
        [SerializeField] private Selectable defaultSelection;

        [Header("Navigation")]
        [Tooltip("Button below the mini slots (opens the party panel).")]
        [SerializeField] private Selectable searchAlliesButton;
        [Tooltip("Control the Left arrow goes to from the allies box (e.g. the Backpack icon in the side menu).")]
        [SerializeField] private Selectable alliesLeftTarget;

        [Header("--- Panels ---")]
        [Tooltip("Content area. Hidden while no panel is open; the side menu lives outside of it.")]
        [SerializeField] private GameObject mainPanel;
        [Space(10)]
        [SerializeField] private GameObject questsPanel;
        [SerializeField] private GameObject calendarPanel;
        [SerializeField] private GameObject mapsPanel;
        [SerializeField] private GameObject backpackPanel;
        [SerializeField] private GameObject wikiPanel;
        [SerializeField] private GameObject unitPanel;
        [SerializeField] private GameObject partyPanel;
        [SerializeField] private GameObject achievementsPanel;

        [Header("--- Mini Panels ---")]
        [SerializeField] private GameObject hunterAssociationLogo;
        [Space(10)]
        [SerializeField] private GameObject questsMiniPanel;
        [SerializeField] private GameObject calendarMiniPanel;
        [SerializeField] private GameObject mapMiniPanel;
        [SerializeField] private GameObject wikiMiniPanel;
        [SerializeField] private GameObject unitMiniPanel;
        [SerializeField] private GameObject partyMiniPanel;
        [SerializeField] private GameObject achievementsMiniPanel;

        [Header("--- Maps ---")]
        [Tooltip("MapViewer on the Maps panel.")]
        [SerializeField] private MapViewer mapViewer;

        [Header("Quests")]
        [Tooltip("Button with a TMP_Text label. One per quest.")]
        [SerializeField] private Button questRowPrefab;
        [SerializeField] private Transform activeQuestsContainer;
        [SerializeField] private Transform completedQuestsContainer;
        [Tooltip("Optional. Heading + box of each list; hidden while that list is empty.")]
        [SerializeField] private GameObject activeQuestsSection;
        [SerializeField] private GameObject completedQuestsSection;

        [Header("Challenges")]
        [Tooltip("Button with a ChallengeCardView. One per challenge.")]
        [SerializeField] private ChallengeCardView challengeCardPrefab;
        [Tooltip("Content (or the ScrollRect) with a GridLayoutGroup.")]
        [SerializeField] private Transform challengesContainer;
        [Tooltip("Icon of a hidden challenge that is not completed yet. Empty = no icon.")]
        [SerializeField] private Sprite hiddenChallengeIcon;

        [Header("Backpack")]
        [SerializeField] private GameObject backpackSlotPrefab;

        [Header("Unit")]
        [Tooltip("On the unit details panel (unitPanel).")]
        [SerializeField] private UnitDetailView unitDetailView;
        [Tooltip("Container of the 'Allies nearby' list. Must be OUTSIDE mainPanel so it stays visible.")]
        [SerializeField] private Transform unitSlotsContainer;
        [SerializeField] private MiniPartySlot miniPartySlotPrefab;

        private AllyParty subscribedParty;

        // Quests
        private readonly Dictionary<QuestSO, Button> questRows = new();
        private QuestSO selectedQuest;

        // Challenges
        private readonly Dictionary<ChallengeSO, ChallengeCardView> challengeCards = new();
        private ChallengeSO selectedChallenge;
        private ChallengeManager subscribedChallenges;
        private ChallengeMiniPanelView challengeMiniView;
        private QuestManager subscribedQuests;
        private QuestMiniPanelView questMiniView;
        private GameObject[] allMiniPanels;
        private MapLegendView mapLegendView;

        private readonly List<MiniPartySlot> unitSlotViews = new();
        private int unitIndex;

        /// <summary>True while the beeper is on screen (or animating in).</summary>
        public bool IsVisible => isVisible;

        // Private References
        private RectTransform visualsRect;
        private Tween positionTween;
        private bool isVisible;

        // Panel navigation
        private GameObject[] allPanels;
        private readonly Stack<GameObject> panelStack = new();
        private GameObject menuSelection;

        // Backpack
        private readonly List<BackpackSlotUI> backpackSlotViews = new();
        private int backpackIndex;
        private bool selectingConsumableTarget;
        private ConsumableSO consumableBeingUsed;
        private PartyOverview partyOverview;

        /// <summary>Raised when Back() runs out of panels. UIManager closes the beeper and releases the pause.</summary>
        public event System.Action CloseRequested;

        #region Lifecycle

        private void Awake()
        {
            allPanels = new[]
            {
                questsPanel, calendarPanel, mapsPanel,
                wikiPanel, unitPanel, partyPanel, backpackPanel, achievementsPanel
            };

            allMiniPanels = new[]
            {
                questsMiniPanel, calendarMiniPanel, wikiMiniPanel,
                unitMiniPanel, partyMiniPanel, achievementsMiniPanel, mapMiniPanel
            };

            if (questsMiniPanel != null)
                questMiniView = questsMiniPanel.GetComponent<QuestMiniPanelView>();

            if (achievementsMiniPanel != null)
                challengeMiniView = achievementsMiniPanel.GetComponent<ChallengeMiniPanelView>();

            if (mapMiniPanel != null)
                mapLegendView = mapMiniPanel.GetComponent<MapLegendView>();

            if (mapViewer != null)
                mapViewer.Opened += ShowMapLegend;

            if (beeperVisuals == null)
            {
                Debug.LogError($"[Beeper] Beeper visuals are not assigned.", this);
                return;
            }

            visualsRect = beeperVisuals.GetComponent<RectTransform>();
            if (visualsRect == null)
                Debug.LogError($"[Beeper] Beeper visuals must have a " +
                               $"{nameof(RectTransform)}.", beeperVisuals);
        }

        private void OnDisable()
        {
            // Safety net: if the object gets disabled while open, don't leave the game frozen.
            if (isVisible)
            {
                Hide();
                CloseRequested?.Invoke();
            }
        }

        #endregion

        #region Show / hide

        public void Show()
        {
            if (!ValidateVisuals() || isVisible) return;

            isVisible = true;
            ResetContent();

            positionTween?.Kill();
            beeperVisuals.SetActive(true);
            SubscribeToParty();
            SubscribeToQuests();
            SubscribeToChallenges();
            SetVisualsY(hiddenPositionY);
            SelectMenuControl();

            positionTween = DOTween.To(() => visualsRect.anchoredPosition.y, SetVisualsY, 0f, introDuration)
                .SetEase(Ease.OutCubic).SetUpdate(true).SetTarget(this).SetLink(gameObject)
                .OnComplete(() => positionTween = null);

            TutorialSignals.Raise("beeper_opened");
        }

        /// <summary>Instant hide with no pause/input side effects (used on startup and teardown).</summary>
        public void Hide()
        {
            if (!ValidateVisuals()) return;

            positionTween?.Kill();
            UnsubscribeFromParty();
            UnsubscribeFromQuests();
            UnsubscribeFromChallenges();
            positionTween = null;
            isVisible = false;

            ResetContent();
            SetVisualsY(hiddenPositionY);
            beeperVisuals.SetActive(false);
        }

        /// <summary>
        /// Goes one step back: cancels target selection, closes the innermost panel,
        /// and finally closes the beeper itself. Hook this to the UI cancel/back action.
        /// </summary>
        /// <returns>True if the input was consumed.</returns>
        public bool Back()
        {
            if (!isVisible)
                return false;

            if (selectingConsumableTarget)
                EndConsumableTargetSelection();

            if (panelStack.Count > 0 && panelStack.Peek() == partyPanel)
            {
                PartyOverview overview = partyPanel.GetComponentInChildren<PartyOverview>(true);
                if (overview != null && overview.TryCancelPick())
                    return true;
            }

            if (panelStack.Count == 0)
            {
                CloseRequested?.Invoke();
                return true;
            }

            panelStack.Pop().SetActive(false);

            if (panelStack.Count > 0)
                ShowPanel(panelStack.Peek());
            else
                CloseContent();

            return true;
        }

        /// <summary>Animated close. Pause and input are released by UIManager, not here.</summary>
        public void Close()
        {
            if (!isVisible || !ValidateVisuals()) return;

            isVisible = false;
            ResetContent();

            positionTween?.Kill();
            positionTween = DOTween.To(() => visualsRect.anchoredPosition.y, SetVisualsY, hiddenPositionY, outroDuration)
                .SetEase(Ease.InCubic).SetUpdate(true).SetTarget(this).SetLink(gameObject)
                .OnComplete(() =>
                {
                    positionTween = null;
                    if (!isVisible) beeperVisuals.SetActive(false);
                });
        }

        #endregion

        #region Panels

        // Side-menu buttons: replace whatever is open.
        public void OpenMissions() => OpenPanel(questsPanel, nameof(questsPanel));
        public void OpenCalendar() => OpenPanel(calendarPanel, nameof(calendarPanel));
        public void OpenMaps() => OpenPanel(mapsPanel, nameof(mapsPanel));
        public void OpenBackpack()
        {
            backpackIndex = 0;
            OpenPanel(backpackPanel, nameof(backpackPanel));
        }
        public void OpenWiki() => OpenPanel(wikiPanel, nameof(wikiPanel));
        public void OpenUnit()
        {
            unitIndex = 0;
            OpenPanel(unitPanel, nameof(unitPanel));
        }
        public void OpenParty() => OpenPanel(partyPanel, nameof(partyPanel));
        public void OpenAchievements() => OpenPanel(achievementsPanel, nameof(achievementsPanel));

        /// <summary>Opens a panel from the side menu, replacing the current one.</summary>
        private void OpenPanel(GameObject panel, string panelName)
        {
            if (!ValidatePanel(panel, panelName))
                return;

            if (selectingConsumableTarget)
                EndConsumableTargetSelection();

            RememberMenuSelection();
            panelStack.Clear();
            panelStack.Push(panel);
            ShowPanel(panel);
            TutorialSignals.Raise($"beeper_app_opened:{panelName}");
        }

        /// <summary>Opens a panel on top of the current one; <see cref="Back"/> returns to it.</summary>
        private void PushPanel(GameObject panel, string panelName)
        {
            if (!ValidatePanel(panel, panelName))
                return;

            if (panelStack.Count > 0 && panelStack.Peek() == panel)
            {
                ShowPanel(panel);
                TutorialSignals.Raise($"beeper_app_opened:{panelName}");
                return;
            }

            RememberMenuSelection();
            panelStack.Push(panel);
            ShowPanel(panel);
        }

        private void ShowPanel(GameObject panel)
        {
            mainPanel.SetActive(true);
            foreach (GameObject candidate in allPanels)
            {
                if (candidate != null && candidate != panel)
                    candidate.SetActive(false);
            }

            panel.SetActive(true);

            // A section replaces the association logo; its mini panel opens when an item is picked.
            HideMiniPanels();
            SetLogoVisible(false);

            if (panel == questsPanel)
            {
                RenderQuestList();
                ScrollToTop(activeQuestsContainer);
                ScrollToTop(completedQuestsContainer);
                if (questRows.Count == 0)
                {
                    SelectMenuControl();
                    return;
                }
            }

            if (panel == achievementsPanel)
            {
                RenderChallenges();
                ScrollToTop(challengesContainer);
                if (challengeCards.Count == 0)
                {
                    SelectMenuControl();
                    return;
                }
            }

            if (panel == mapsPanel && mapViewer != null && mapViewer.FocusTarget != null)
            {
                // The map takes the sticks; the focus target keeps them from moving the UI selection.
                EventSystem.current?.SetSelectedGameObject(mapViewer.FocusTarget.gameObject);
                return;
            }

            if (panel == backpackPanel)
            {
                RenderBackpackSlots();
                if (backpackSlotViews.Count == 0)
                    SelectMenuControl();
                return;
            }

            if (panel == unitPanel)
                return;   // read-only details: focus stays on the mini slot that opened it

            SelectFirstControl(panel);
        }

        private void CloseContent()
        {
            foreach (GameObject candidate in allPanels)
            {
                if (candidate != null)
                    candidate.SetActive(false);
            }

            if (mainPanel != null)
                mainPanel.SetActive(false);

            selectedQuest = null;
            selectedChallenge = null;
            HideMiniPanels();
            SetLogoVisible(true);

            RestoreMenuSelection();
        }

        /// <summary>Clears every transient state without touching selection.</summary>
        private void ResetContent()
        {
            if (selectingConsumableTarget)
                EndConsumableTargetSelection();

            panelStack.Clear();
            menuSelection = null;
            backpackIndex = 0;
            selectedQuest = null;
            selectedChallenge = null;
            HideMiniPanels();
            SetLogoVisible(true);

            if (allPanels != null)
            {
                foreach (GameObject candidate in allPanels)
                {
                    if (candidate != null)
                        candidate.SetActive(false);
                }
            }

            if (mainPanel != null)
                mainPanel.SetActive(false);
        }

        private bool ValidatePanel(GameObject panel, string panelName)
        {
            if (mainPanel == null)
            {
                Debug.LogError($"[Beeper] {nameof(mainPanel)} is not assigned.", this);
                return false;
            }

            if (panel == null)
            {
                Debug.LogError($"[Beeper] {panelName} is not assigned.", this);
                return false;
            }

            return true;
        }

        private void RememberMenuSelection()
        {
            if (panelStack.Count > 0 || EventSystem.current == null)
                return;

            menuSelection = EventSystem.current.currentSelectedGameObject;
        }

        private void RestoreMenuSelection()
        {
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem != null && menuSelection != null && menuSelection.activeInHierarchy)
            {
                eventSystem.SetSelectedGameObject(menuSelection);
                return;
            }

            SelectMenuControl();
        }

        /// <summary>Focuses the first side-menu control (anything outside the content area).</summary>
        private void SelectMenuControl()
        {
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null || beeperVisuals == null)
                return;

            if (defaultSelection != null && defaultSelection.isActiveAndEnabled &&
                defaultSelection.IsInteractable())
            {
                eventSystem.SetSelectedGameObject(defaultSelection.gameObject);
                return;
            }

            foreach (Selectable control in beeperVisuals.GetComponentsInChildren<Selectable>())
            {
                if (control == null || !control.isActiveAndEnabled || !control.IsInteractable())
                    continue;

                if (mainPanel != null && control.transform.IsChildOf(mainPanel.transform))
                    continue;

                eventSystem.SetSelectedGameObject(control.gameObject);
                return;
            }

            Debug.LogWarning($"[Beeper] The side menu has no active, interactable " +
                             $"{nameof(Selectable)} to focus.", this);
        }

        private void SelectFirstControl(GameObject selectionRoot)
        {
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null || selectionRoot == null)
                return;

            foreach (Selectable control in selectionRoot.GetComponentsInChildren<Selectable>())
            {
                if (control == null || !control.isActiveAndEnabled || !control.IsInteractable())
                    continue;

                eventSystem.SetSelectedGameObject(control.gameObject);
                return;
            }

            Debug.LogWarning($"[Beeper] Panel '{selectionRoot.name}' has no active, " +
                             $"interactable {nameof(Selectable)} to focus.", this);
        }

        #endregion

        #region Mini panels

        private void HideMiniPanels()
        {
            if (allMiniPanels == null) return;

            foreach (GameObject miniPanel in allMiniPanels)
            {
                if (miniPanel != null)
                    miniPanel.SetActive(false);
            }
        }

        private void SetLogoVisible(bool visible)
        {
            if (hunterAssociationLogo != null)
                hunterAssociationLogo.SetActive(visible);
        }

        private static void ScrollToTop(Transform container)
        {
            ScrollRect scroll = container != null ? container.GetComponentInParent<ScrollRect>() : null;
            if (scroll == null) return;

            Canvas.ForceUpdateCanvases();
            scroll.verticalNormalizedPosition = 1f;
        }

        private static Transform ResolveContent(Transform container)
        {
            ScrollRect scroll = container.GetComponent<ScrollRect>();
            Transform content = scroll != null && scroll.content != null ? scroll.content : container;

            if (content.GetComponent<LayoutGroup>() == null)
                Debug.LogWarning($"[Beeper] '{content.name}' needs a VerticalLayoutGroup, or the rows will stack on top of each other.", content);

            return content;
        }

        private static void ClearChildren(Transform container)
        {
            // Detach first: Destroy is deferred and the old children would still count in the layout.
            for (int i = container.childCount - 1; i >= 0; i--)
            {
                Transform child = container.GetChild(i);
                child.SetParent(null, false);
                Destroy(child.gameObject);
            }
        }

        private static string Localized(UnityEngine.Localization.LocalizedString text) =>
            text == null || text.IsEmpty ? string.Empty : text.GetLocalizedString();

        #endregion

        #region Quests

        private void SubscribeToQuests()
        {
            UnsubscribeFromQuests();

            subscribedQuests = QuestManager.Instance;
            if (subscribedQuests != null)
                subscribedQuests.OnQuestChanged += HandleQuestChanged;
        }

        private void UnsubscribeFromQuests()
        {
            if (subscribedQuests != null)
                subscribedQuests.OnQuestChanged -= HandleQuestChanged;
            subscribedQuests = null;
        }

        private void HandleQuestChanged(QuestSO quest)
        {
            if (questsPanel != null && questsPanel.activeInHierarchy)
                RenderQuestList();
        }

        /// <summary>Active (incl. ready to turn in) and completed quests. Expired and unavailable ones are not listed.</summary>
        private void RenderQuestList()
        {
            QuestManager manager = QuestManager.Instance;
            if (manager == null || questRowPrefab == null ||
                activeQuestsContainer == null || completedQuestsContainer == null)
            {
                Debug.LogError($"[Beeper] Quest list needs a QuestManager, the row prefab and both containers.", this);
                return;
            }

            // Accepts either the ScrollRect object or its Content. Clearing the ScrollRect object
            // would destroy its Viewport and Content.
            Transform activeParent = ResolveContent(activeQuestsContainer);
            Transform completedParent = ResolveContent(completedQuestsContainer);

            QuestSO reselect = selectedQuest;
            ClearChildren(activeParent);
            ClearChildren(completedParent);
            questRows.Clear();

            int activeCount = 0, completedCount = 0;
            foreach (QuestSO quest in manager.Quests)
            {
                if (quest == null) continue;

                QUEST_STATE state = manager.GetState(quest);
                Transform parent;
                if (state == QUEST_STATE.Active || state == QUEST_STATE.ReadyToTurnIn)
                {
                    parent = activeParent;
                    activeCount++;
                }
                else if (state == QUEST_STATE.Completed)
                {
                    parent = completedParent;
                    completedCount++;
                }
                else continue;

                Button row = Instantiate(questRowPrefab, parent, false);
                TMP_Text label = row.GetComponentInChildren<TMP_Text>(true);
                if (label != null) label.text = Localized(quest.title);

                QuestSO captured = quest;
                row.onClick.AddListener(() => ShowQuestDetails(captured));
                questRows[quest] = row;
            }

            if (activeQuestsSection != null) activeQuestsSection.SetActive(activeCount > 0);
            if (completedQuestsSection != null) completedQuestsSection.SetActive(completedCount > 0);

            // The list was rebuilt while open (a quest changed): keep focus and details on the same quest.
            if (reselect != null && questRows.TryGetValue(reselect, out Button row2))
            {
                EventSystem.current?.SetSelectedGameObject(row2.gameObject);
                ShowQuestDetails(reselect);
            }
            else
            {
                selectedQuest = null;
                if (questsMiniPanel != null) questsMiniPanel.SetActive(false);
            }
        }

        private void ShowQuestDetails(QuestSO quest)
        {
            if (quest == null) return;

            if (questMiniView == null)
            {
                Debug.LogError($"[Beeper] {nameof(questsMiniPanel)} needs a {nameof(QuestMiniPanelView)}.", this);
                return;
            }

            selectedQuest = quest;
            questMiniView.Show(Localized(quest.title), BuildQuestSteps(quest));
            questsMiniPanel.SetActive(true);
        }

        /// <summary>Completed steps, the current one and (once every step is done) the turn-in. Never future steps.</summary>
        private static List<QuestMiniPanelView.StepLine> BuildQuestSteps(QuestSO quest)
        {
            var lines = new List<QuestMiniPanelView.StepLine>();
            QuestManager manager = QuestManager.Instance;
            if (manager == null) return lines;

            QUEST_STATE state = manager.GetState(quest);
            bool completed = state == QUEST_STATE.Completed;
            bool allStepsDone = completed || state == QUEST_STATE.ReadyToTurnIn;

            int current = allStepsDone
                ? quest.steps.Count
                : Mathf.Clamp(manager.GetStepIndex(quest), 0, quest.steps.Count);

            for (int i = 0; i < current; i++)
                AddLine(lines, Localized(quest.steps[i].description), done: true);

            if (!allStepsDone && current < quest.steps.Count)
            {
                string text = Localized(quest.steps[current].description);
                if (manager.TryGetCurrentStep(quest, out _, out int count, out int target) && target > 1)
                    text += $" ({count}/{target})";

                AddLine(lines, text, done: false);
            }

            if (allStepsDone)
                AddLine(lines, Localized(quest.turnInDescription), done: completed);

            return lines;
        }

        private static void AddLine(List<QuestMiniPanelView.StepLine> lines, string text, bool done)
        {
            if (string.IsNullOrEmpty(text)) return; // an unwritten description would only leave a blank row
            lines.Add(new QuestMiniPanelView.StepLine { text = text, done = done });
        }

        #endregion

        #region Challenges

        private void SubscribeToChallenges()
        {
            UnsubscribeFromChallenges();

            subscribedChallenges = ChallengeManager.Instance;
            if (subscribedChallenges == null) return;

            subscribedChallenges.OnProgressChanged += HandleChallengeProgress;
            subscribedChallenges.OnChallengeCompleted += HandleChallengeCompleted;
        }

        private void UnsubscribeFromChallenges()
        {
            if (subscribedChallenges != null)
            {
                subscribedChallenges.OnProgressChanged -= HandleChallengeProgress;
                subscribedChallenges.OnChallengeCompleted -= HandleChallengeCompleted;
            }
            subscribedChallenges = null;
        }

        private void HandleChallengeProgress(ChallengeSO challenge, int current, int target) =>
            RefreshChallenge(challenge);

        private void HandleChallengeCompleted(ChallengeSO challenge) => RefreshChallenge(challenge);

        // Only matters while the panel is open (e.g. the debug reset button).
        private void RefreshChallenge(ChallengeSO challenge)
        {
            if (achievementsPanel == null || !achievementsPanel.activeInHierarchy) return;
            if (!challengeCards.TryGetValue(challenge, out ChallengeCardView card)) return;

            card.SetData(BuildChallengeCard(challenge));
            if (selectedChallenge == challenge) ShowChallengeDetails(challenge);
        }

        private void RenderChallenges()
        {
            ChallengeManager manager = ChallengeManager.Instance;
            if (manager == null || manager.Catalog == null || challengeCardPrefab == null || challengesContainer == null)
            {
                Debug.LogError("[Beeper] Challenges need a ChallengeManager with a catalog, the card prefab and the container.", this);
                return;
            }

            Transform content = ResolveContent(challengesContainer);
            ChallengeSO reselect = selectedChallenge;
            ClearChildren(content);
            challengeCards.Clear();

            foreach (ChallengeSO challenge in manager.Catalog.Challenges)
            {
                if (challenge == null) continue;

                ChallengeCardView card = Instantiate(challengeCardPrefab, content, false);
                card.SetData(BuildChallengeCard(challenge));

                ChallengeSO captured = challenge;
                card.SetOnClick(() => ShowChallengeDetails(captured));
                challengeCards[challenge] = card;
            }

            // Rebuilt while open: keep focus and details on the same challenge.
            if (reselect != null && challengeCards.TryGetValue(reselect, out ChallengeCardView again))
            {
                EventSystem.current?.SetSelectedGameObject(again.gameObject);
                ShowChallengeDetails(reselect);
            }
            else
            {
                selectedChallenge = null;
                if (achievementsMiniPanel != null) achievementsMiniPanel.SetActive(false);
            }
        }

        private ChallengeCardView.Data BuildChallengeCard(ChallengeSO challenge)
        {
            ChallengeManager manager = ChallengeManager.Instance;
            (int current, int target) = manager.GetProgress(challenge);
            bool completed = manager.IsCompleted(challenge.challengeID);
            bool locked = challenge.hidden && !completed;

            return new ChallengeCardView.Data
            {
                name = locked ? HiddenText : Localized(challenge.challengeName),
                icon = locked ? hiddenChallengeIcon : challenge.icon,
                current = current,
                target = target,
                completed = completed,
                showProgress = !locked
            };
        }

        private const string HiddenText = "???";

        private void ShowChallengeDetails(ChallengeSO challenge)
        {
            if (challenge == null) return;

            if (challengeMiniView == null)
            {
                Debug.LogError($"[Beeper] {nameof(achievementsMiniPanel)} needs a {nameof(ChallengeMiniPanelView)}.", this);
                return;
            }

            bool completed = ChallengeManager.Instance.IsCompleted(challenge.challengeID);
            bool locked = challenge.hidden && !completed;

            var rewards = new List<string>();
            if (locked)
                rewards.Add(HiddenText);
            else
            {
                foreach (ChallengeRewardSO reward in challenge.rewards)
                {
                    if (reward == null) continue;

                    string line = reward.Describe();
#if UNITY_EDITOR
                    // Makes a reward type without Describe() easy to spot while developing.
                    if (string.IsNullOrEmpty(line)) line = $"({reward.name})";
#endif
                    if (!string.IsNullOrEmpty(line)) rewards.Add(line);
                }
            }

            selectedChallenge = challenge;

            // Activate first: an inactive layout is never calculated.
            achievementsMiniPanel.SetActive(true);
            challengeMiniView.Show(
                locked ? HiddenText : Localized(challenge.challengeName),
                locked ? HiddenText : Localized(challenge.description),
                locked ? hiddenChallengeIcon : challenge.icon,
                rewards);
        }

        #endregion

        #region Maps

        private void OnDestroy()
        {
            if (mapViewer != null) mapViewer.Opened -= ShowMapLegend;
        }

        // The legend is the Maps mini panel: it opens with the map and lists the marker types it contains.
        private void ShowMapLegend()
        {
            if (mapLegendView == null)
            {
                Debug.LogError($"[Beeper] {nameof(mapMiniPanel)} needs a {nameof(MapLegendView)}.", this);
                return;
            }

            var lines = new List<MapLegendView.Line>();
            foreach (MapViewer.MarkerTypeInfo info in mapViewer.GetLegend())
                lines.Add(new MapLegendView.Line { icon = info.icon, name = Localized(info.name) });

            // Activate first: an inactive layout is never calculated.
            mapMiniPanel.SetActive(true);
            mapLegendView.Show(lines);
        }

        #endregion

        #region Backpack

        private void RenderBackpackSlots()
        {
            if (backpackPanel == null || backpackSlotPrefab == null)
            {
                Debug.LogError($"[Beeper] Backpack panel or slot prefab is not assigned.", this);
                return;
            }

            VerticalLayoutGroup slotsLayout = backpackPanel.GetComponentInChildren<VerticalLayoutGroup>(true);
            if (slotsLayout == null)
            {
                Debug.LogError($"[Beeper] Backpack panel has no {nameof(GridLayoutGroup)} " +
                               "to contain item slots.", backpackPanel);
                return;
            }

            if (PartyBackpack.Instance == null)
            {
                Debug.LogError($"[Beeper] No {nameof(PartyBackpack)} instance is available.", this);
                return;
            }

            Transform slotsContainer = slotsLayout.transform;
            foreach (BackpackSlotUI view in backpackSlotViews)
            {
                if (view != null)
                    view.Selected -= HandleBackpackSlotSelected;
            }

            for (int i = slotsContainer.childCount - 1; i >= 0; i--)
            {
                // Detach first: Destroy is deferred and the old slots would still count in the layout.
                Transform child = slotsContainer.GetChild(i);
                child.SetParent(null, false);
                Destroy(child.gameObject);
            }

            backpackSlotViews.Clear();

            foreach (BackpackSlot slot in PartyBackpack.Instance.backpackSlots)
            {
                if (slot.consumableSO == null)
                {
                    Debug.LogWarning($"[Beeper] Skipping a backpack slot with no consumable.", this);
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
                    Debug.LogError($"[Beeper] Backpack slot prefab must have a " +
                                   $"{nameof(BackpackSlotUI)} with all UI fields assigned.", this);
                    Destroy(slotObject);
                    return;
                }

                slotUI.consumableIcon.sprite = slot.consumableSO.consumableIcon;
                slotUI.quantityText.text = $"x {slot.quantity}";
                slotUI.SetConsumable(slot.consumableSO);
                slotUI.SetSelected(false);
                slotUI.Selected += HandleBackpackSlotSelected;

                Button button = slotObject.GetComponent<Button>();
                if (button == null)
                    button = slotObject.AddComponent<Button>();
                button.onClick.AddListener(() => HandleBackpackSlotConfirmed(slotUI));

                backpackSlotViews.Add(slotUI);
            }

            ConfigureBackpackSlotNavigation();

            if (backpackSlotViews.Count > 0)
            {
                backpackIndex = Mathf.Clamp(backpackIndex, 0, backpackSlotViews.Count - 1);
                SelectBackpackSlot(backpackSlotViews[backpackIndex]);
            }
        }

        private void HandleBackpackSlotSelected(BackpackSlotUI slotUI)
        {
            int index = backpackSlotViews.IndexOf(slotUI);
            if (index >= 0)
                backpackIndex = index;

            foreach (BackpackSlotUI other in backpackSlotViews)
            {
                if (other != null && other != slotUI)
                    other.SetSelected(false);
            }
        }

        private void SelectBackpackSlot(BackpackSlotUI slotUI)
        {
            if (slotUI == null) return;
            HandleBackpackSlotSelected(slotUI);

            EventSystem eventSystem = EventSystem.current;
            if (eventSystem != null && slotUI.gameObject.activeInHierarchy &&
                eventSystem.currentSelectedGameObject != slotUI.gameObject)
                eventSystem.SetSelectedGameObject(slotUI.gameObject);
        }

        private void HandleBackpackSlotConfirmed(BackpackSlotUI slotUI)
        {
            SelectBackpackSlot(slotUI);
            BeginConsumableTargetSelection(slotUI.consumable);
        }

        private void ConfigureBackpackSlotNavigation()
        {
            int count = backpackSlotViews.Count;
            for (int i = 0; i < count; i++)
            {
                Button button = backpackSlotViews[i].GetComponent<Button>();
                if (button == null) continue;

                Navigation navigation = button.navigation;
                navigation.mode = Navigation.Mode.Explicit;
                navigation.selectOnUp = backpackSlotViews[(i + count - 1) % count].GetComponent<Button>();
                navigation.selectOnDown = backpackSlotViews[(i + 1) % count].GetComponent<Button>();
                button.navigation = navigation;
            }
        }

        #endregion

        #region Consumable target selection

        private void BeginConsumableTargetSelection(ConsumableSO consumable)
        {
            if (consumable == null)
            {
                Debug.LogWarning($"[Beeper] Cannot use a null consumable.", this);
                return;
            }

            GameManager gameManager = GameManager.Instance;
            if (gameManager != null && gameManager.isInCombat)
            {
                Debug.LogWarning($"[Beeper] Use the combat backpack to consume items during combat.", this);
                return;
            }

            if (!ValidatePanel(partyPanel, nameof(partyPanel)))
                return;

            PartyOverview overview = partyPanel.GetComponentInChildren<PartyOverview>(true);
            if (overview == null)
            {
                Debug.LogError($"[Beeper] Party panel has no {nameof(PartyOverview)} component.", partyPanel);
                return;
            }

            partyOverview = overview;
            consumableBeingUsed = consumable;
            selectingConsumableTarget = true;

            // Party goes on top of the backpack, so Back() returns to the backpack.
            PushPanel(partyPanel, nameof(partyPanel));
            partyOverview.BeginConsumableTargetSelection(UseConsumableOnPartyMember);
            SelectFirstControl(partyPanel);
        }

        private void UseConsumableOnPartyMember(Core.CombatSystem.Units.PartyMemberData member)
        {
            GameManager gameManager = GameManager.Instance;
            bool used = gameManager != null && gameManager.TryUseConsumable(consumableBeingUsed, member);

            if (used && partyOverview != null)
                partyOverview.Refresh();

            // Back() ends the selection and re-renders the backpack with the new quantities.
            Back();
        }

        private void EndConsumableTargetSelection()
        {
            if (partyOverview != null)
                partyOverview.CancelConsumableTargetSelection();

            selectingConsumableTarget = false;
            consumableBeingUsed = null;
            partyOverview = null;
        }

        #endregion

        #region Unit

        private void SubscribeToParty()
        {
            UnsubscribeFromParty();

            subscribedParty = GameManager.Instance != null ? GameManager.Instance.party : null;
            if (subscribedParty == null)
            {
                Debug.LogError($"[Beeper] {nameof(GameManager)} has no party.", this);
                return;
            }

            subscribedParty.OnChanged += RenderUnitSlots;   // the party panel can reorder units while we're open
            RenderUnitSlots();
        }

        private void UnsubscribeFromParty()
        {
            if (subscribedParty != null)
                subscribedParty.OnChanged -= RenderUnitSlots;
            subscribedParty = null;
        }

        private void RenderUnitSlots()
        {
            if (unitSlotsContainer == null || miniPartySlotPrefab == null)
            {
                Debug.LogError($"[Beeper] Unit slots container or mini slot prefab is not assigned.", this);
                return;
            }

            // Detach first: Destroy is deferred and the old slots would still count in the layout.
            for (int i = unitSlotsContainer.childCount - 1; i >= 0; i--)
            {
                Transform child = unitSlotsContainer.GetChild(i);
                child.SetParent(null, false);
                Destroy(child.gameObject);
            }

            if (subscribedParty == null) return;

            int activeCount = Mathf.Min(subscribedParty.Members.Count, AllyParty.MaxMembers);
            for (int i = 0; i < activeCount; i++)
            {
                PartyMemberData member = subscribedParty.GetMember(i);   // null = empty combat slot
                if (member == null) continue;

                COMBAT_SLOT? combatSlot = null;
                if (CombatSlots.TryFromIndex(i, out COMBAT_SLOT resolved))
                    combatSlot = resolved;

                MiniPartySlot miniSlot = Instantiate(miniPartySlotPrefab, unitSlotsContainer, false);
                miniSlot.Bind(member, combatSlot, HandleUnitSlotPressed);
            }

            ConfigureUnitSlotNavigation();
        }

        private void HandleUnitSlotPressed(MiniPartySlot slot)
        {
            if (unitDetailView == null || !unitDetailView.Bind(slot.Member, slot.Slot))
                return;

            OpenPanel(unitPanel, nameof(unitPanel));
        }

        private void ConfigureUnitSlotNavigation()
        {
            // Column order = hierarchy order: left slot, mid slot, right slot, then Search.
            List<Selectable> column = new();
            foreach (Transform child in unitSlotsContainer)
                if (child.TryGetComponent(out Selectable slot) && slot.IsInteractable())
                    column.Add(slot);

            if (searchAlliesButton != null && searchAlliesButton.IsInteractable())
                column.Add(searchAlliesButton);

            if (column.Count == 0) return;

            for (int i = 0; i < column.Count; i++)
            {
                Navigation navigation = column[i].navigation;
                navigation.mode = Navigation.Mode.Explicit;

                // Wraps like the backpack: Up from the first slot reaches Search, Down from Search goes back.
                navigation.selectOnUp    = column.Count > 1 ? column[(i + column.Count - 1) % column.Count] : null;
                navigation.selectOnDown  = column.Count > 1 ? column[(i + 1) % column.Count] : null;
                navigation.selectOnLeft  = alliesLeftTarget;
                navigation.selectOnRight = null;

                column[i].navigation = navigation;
            }
        }

        #endregion

        #region Helpers

        private bool ValidateVisuals()
        {
            if (beeperVisuals == null)
            {
                Debug.LogError($"[Beeper] Beeper visuals are not assigned.", this);
                return false;
            }

            if (visualsRect == null)
            {
                Debug.LogError($"[Beeper] Beeper visuals must have a " +
                               $"{nameof(RectTransform)}.", beeperVisuals);
                return false;
            }

            return true;
        }

        private void SetVisualsY(float y)
        {
            Vector2 position = visualsRect.anchoredPosition;
            position.y = y;
            visualsRect.anchoredPosition = position;
        }

        #endregion
    }
}