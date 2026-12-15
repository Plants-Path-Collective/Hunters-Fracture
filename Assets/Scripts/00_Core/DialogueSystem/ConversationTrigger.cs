using UnityEngine;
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

    public Transform InteractionPoint => transform;
    public bool CanInteract => npc == null || npc.CanInteract;
    private ShopStage shopStage;

    private void Awake()
    {
        conversationIndex = PlayerPrefs.GetInt(SaveKey, 0);

        conversationOverrides = GetComponents<IConversationOverride>();
        System.Array.Sort(conversationOverrides, (a, b) => b.Priority.CompareTo(a.Priority));

        npc = GetComponent<NPC>();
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

    public void Interact()
    {
        if (!playerInRange || playing || !CanInteract)
            return;

        if (gameObject.CompareTag("ShopKeeper"))
        {
            ShopController.Instance.Open(shopCatalog, shopStage);
            return;
        }

        ConversationSO conversation = null;
        bool pending = false;

        // A quest step that targets this NPC has the highest priority.
        if (QuestManager.Instance != null)
            QuestManager.Instance.GetInteraction(npcID, out conversation, out pending);

        bool isOverride = conversation != null;

        // An override (quests, NPC routine) has priority over the NPC's regular conversations.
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

        if (!isOverride)
        {
            if (conversations == null || conversations.Length == 0)
                return;

            int index = Mathf.Clamp(conversationIndex, 0, conversations.Length - 1);
            conversation = conversations[index];
        }

        if (conversation == null || conversation.lines == null || conversation.lines.Length == 0)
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