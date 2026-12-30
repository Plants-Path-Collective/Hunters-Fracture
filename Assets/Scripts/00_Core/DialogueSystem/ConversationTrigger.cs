using UnityEngine;
using UnityEngine.Localization;
using PlantsPathCo.DialogueSystem;
using Player;
using Core.Shop;
using Core.QuestsSystem;
using World;

[RequireComponent(typeof(Collider))]
public class ConversationTrigger : MonoBehaviour, IPlayerInteractable
{
    public ShopCatalogSO shopCatalog;
    [ReadOnly] public bool playing;
    
    [Header("NPC")]
    [SerializeField] private int npcID;

    [Header("Conversation")]
    [SerializeField] private ConversationSO[] conversations;

    [Tooltip("Bloquea el avance del índice mientras exista una misión pendiente.")]
    [SerializeField] private bool request;

    [Tooltip("Indice de la conversación a reproducir.")]
    [ReadOnly] [SerializeField] private int conversationIndex;

    /// <summary>Stable NPC identifier, shared with the quest system.</summary>
    public int NpcID => npcID;

    private string SaveKey => $"NPC_{npcID}_Conversation";
    private bool playerInRange;

    // Optional providers (e.g. NpcQuestGiver, NPC routine) that can replace the regular conversation.
    // Sorted by IConversationOverride.Priority, highest first.
    private IConversationOverride[] conversationOverrides;
    private bool playingOverride;
    private bool countsForQuest;

    // Optional routine: can block the interaction (asleep, walking, shop closed).
    private NPC npc;
    private NpcQuestGiver questGiver;

    public Transform InteractionPoint => transform;
    public bool CanInteract
    {
        get
        {
            if (!playerInRange || (npc != null && !npc.CanInteract)) return false;
            RefreshState();
            return hasSomething || isBlocked;
        }
    }

    public bool IsBlocked
    {
        get { RefreshState(); return isBlocked; }
    }

    // Cached per frame: the hint system asks several times and the quest lookup allocates.
    private int stateFrame = -1;
    private bool hasSomething;
    private bool isBlocked;
    private bool isQuestRelated;

    [Header("Input Hint")]
    [SerializeField] private LocalizedString hintLabel;
    [Tooltip("Shown while there is a quest to accept or progress. Empty = always use Hint Label.")]
    [SerializeField] private LocalizedString questHintLabel;
    [SerializeField, Range(1, 10)] private int hintPriority = 5;

    public LocalizedString HintLabel
    {
        get
        {
            RefreshState();
            return isQuestRelated && questHintLabel != null && !questHintLabel.IsEmpty
                ? questHintLabel
                : hintLabel;
        }
    }
    public int HintPriority => hintPriority;

    private ShopStage shopStage;

    private void Awake()
    {
        conversationIndex = PlayerPrefs.GetInt(SaveKey, 0);

        conversationOverrides = GetComponents<IConversationOverride>();
        System.Array.Sort(conversationOverrides, (a, b) => b.Priority.CompareTo(a.Priority));

        npc = GetComponent<NPC>();
        questGiver = GetComponent<NpcQuestGiver>();
        shopStage = GetComponentInChildren<ShopStage>();
    }

    private void OnTriggerEnter(Collider other)
    {
        if (!other.CompareTag("Player"))
            return;

        playerInRange = true;
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.CompareTag("Player"))
            playerInRange = false;
    }

    private void RefreshState()
    {
        if (stateFrame == Time.frameCount) return;
        stateFrame = Time.frameCount;

        if (gameObject.CompareTag("ShopKeeper"))
        {
            hasSomething = true;
            isBlocked = false;
            isQuestRelated = false;
            return;
        }

        hasSomething = TryResolveConversation(out _, out _, out _, out bool questStep);
        bool waiting = (questGiver != null && questGiver.IsWaitingForPhase)
            || (QuestManager.Instance != null && QuestManager.Instance.IsTalkWaitingForPhase(npcID));
        isBlocked = !hasSomething && waiting;
        isQuestRelated = isBlocked || questStep || (questGiver != null && questGiver.HasQuestAction);
    }

    // Priority: quest step, then overrides (quest giver, routine), then the regular conversations.
    private bool TryResolveConversation(out ConversationSO conversation, out bool isOverride,
        out bool pending, out bool questStep)
    {
        conversation = null;
        pending = false;

        if (QuestManager.Instance != null)
            QuestManager.Instance.GetInteraction(npcID, out conversation, out pending);

        questStep = conversation != null;
        isOverride = questStep;

        if (!isOverride)
        {
            foreach (IConversationOverride provider in conversationOverrides)
            {
                if (!provider.TryGetConversation(out ConversationSO overridden))
                    continue;

                conversation = overridden;
                isOverride = true;
                break;
            }
        }

        if (!isOverride && conversations != null && conversations.Length > 0)
            conversation = conversations[Mathf.Clamp(conversationIndex, 0, conversations.Length - 1)];

        return conversation != null && conversation.lines != null && conversation.lines.Length > 0;
    }

    public void Interact()
    {
        if (!playerInRange || playing || !CanInteract)
            return;

        if (gameObject.CompareTag("ShopKeeper"))
        {
            ShopController.Instance.Open(shopCatalog, shopStage);
            NpcMeetTracker.MarkMet(npcID);
            return;
        }

        if (!TryResolveConversation(out ConversationSO conversation, out bool isOverride, out bool pending, out _))
        {
            Debug.LogWarning($"[{nameof(ConversationTrigger)}] No valid conversation configured for '{name}'.", this);
            return;
        }

        if (DialogueManager.Instance == null)
        {
            Debug.LogError($"[{nameof(ConversationTrigger)}] No DialogueManager found; cannot start conversation.", this);
            return;
        }

        DialogueManager.Instance.StartConversation(conversation, this);
        NpcMeetTracker.MarkMet(npcID);
        playingOverride = isOverride;
        countsForQuest = pending;
        playing = true;
    }

    public void AdvanceConversation()
    {
        if (countsForQuest)
        {
            countsForQuest = false;
            if (QuestManager.Instance != null) QuestManager.Instance.CompleteInteraction(npcID);
        }

        // Override conversations (quests, routine) never move the regular index.
        if (playingOverride)
        {
            playingOverride = false;
            return;
        }

        if (request || conversations == null)
            return;

        if (conversationIndex < conversations.Length - 1)
        {
            conversationIndex++;

            PlayerPrefs.SetInt(SaveKey, conversationIndex);
            PlayerPrefs.Save();
        }
    }

    public void DiscardQuestInteraction() => countsForQuest = false;

    public void SetRequest(bool value)
    {
        request = value;
    }

    public void ResetConversation()
    {
        conversationIndex = 0;
        PlayerPrefs.DeleteKey(SaveKey);
    }
}