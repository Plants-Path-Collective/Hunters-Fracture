using UnityEngine;
using PlantsPathCo.DialogueSystem;

namespace Core.QuestsSystem
{
    /// <summary>
    /// Picks the quest conversation for the NPC on this GameObject.
    /// A quest conversation slot that is empty is skipped, so the NPC falls back to its regular conversation.
    /// </summary>
    [RequireComponent(typeof(ConversationTrigger))]
    public class NpcQuestGiver : MonoBehaviour, IConversationOverride
    {

        private ConversationTrigger trigger;
        private QuestManager manager;

        private void Awake() => trigger = GetComponent<ConversationTrigger>();

        private void OnEnable() => Bind();

        private void Start() => Bind();

        private void OnDisable()
        {
            if (manager != null) manager.OnQuestChanged -= HandleQuestChanged;
            manager = null;
            if (trigger != null) trigger.SetRequest(false);
        }

        /// <summary>True if the next conversation offers a quest or turns one in.</summary>
        public bool HasQuestAction =>
            TryFind(out _, out SLOT slot) && (slot == SLOT.Offer || slot == SLOT.TurnIn);

        /// <summary>True if this NPC has a quest to offer or receive, but not in the current phase.</summary>
        public bool IsWaitingForPhase
        {
            get
            {
                if (!isActiveAndEnabled || !Bind()) return false;

                foreach (QuestSO quest in manager.Quests)
                {
                    if (quest == null) continue;
                    QUEST_STATE state = manager.GetState(quest);

                    if (state == QUEST_STATE.ReadyToTurnIn && quest.EffectiveTurnInNpcID == trigger.NpcID
                        && !QuestManager.InTurnInWindow(quest) && HasLines(quest.turnInConversation))
                        return true;

                    if (state == QUEST_STATE.Available && quest.giverNpcID == trigger.NpcID
                        && !QuestManager.InOfferWindow(quest) && HasLines(quest.offerConversation))
                        return true;
                }

                return false;
            }
        }

        public bool TryGetConversation(out ConversationSO conversation) =>
            TryFind(out conversation, out _);

        private bool TryFind(out ConversationSO conversation, out SLOT found)
        {
            conversation = null;
            found = default;
            if (!isActiveAndEnabled || !Bind()) return false;

            foreach (SLOT slot in System.Enum.GetValues(typeof(SLOT)))
            {
                foreach (QuestSO quest in manager.Quests)
                {
                    ConversationSO candidate = Pick(quest, slot);
                    if (!HasLines(candidate)) continue;

                    conversation = candidate;
                    found = slot;
                    return true;
                }
            }

            return false;
        }

        private ConversationSO Pick(QuestSO quest, SLOT slot)
        {
            if (quest == null) return null;

            QUEST_STATE state = manager.GetState(quest);
            bool isGiver = quest.giverNpcID == trigger.NpcID;
            bool isTurnIn = quest.EffectiveTurnInNpcID == trigger.NpcID;

            switch (slot)
            {
                case SLOT.TurnIn:
                    return state == QUEST_STATE.ReadyToTurnIn && isTurnIn && QuestManager.InTurnInWindow(quest)
                        ? quest.turnInConversation : null;
                case SLOT.Expired:
                    return state == QUEST_STATE.Expired && isTurnIn ? quest.expiredConversation : null;
                case SLOT.Offer:
                    return state == QUEST_STATE.Available && isGiver && QuestManager.InOfferWindow(quest)
                        ? quest.offerConversation : null;
                case SLOT.InProgress:
                    return (state == QUEST_STATE.Active || state == QUEST_STATE.ReadyToTurnIn) && isGiver
                        ? quest.inProgressConversation : null;
                case SLOT.Completed:
                    if (state != QUEST_STATE.Completed) return null;

                    if (isTurnIn && HasLines(quest.completedConversation_TurnInNPC))
                        return quest.completedConversation_TurnInNPC;

                    if (isGiver && HasLines(quest.completedConversation_GiverNPC))
                        return quest.completedConversation_GiverNPC;

                    return null;
            }

            return null;
        }

        private static bool HasLines(ConversationSO conversation) =>
            conversation != null && conversation.lines != null && conversation.lines.Length > 0;

        private bool Bind()
        {
            if (manager != null) return true;

            manager = QuestManager.Instance;
            if (manager == null) return false;

            manager.OnQuestChanged += HandleQuestChanged;
            RefreshRequest();
            return true;
        }

        private void HandleQuestChanged(QuestSO quest) => RefreshRequest();

        // While this NPC has a pending quest, the regular conversation index must not advance.
        private void RefreshRequest()
        {
            if (trigger == null || manager == null) return;

            bool pending = false;
            foreach (QuestSO quest in manager.Quests)
            {
                if (quest == null || (quest.giverNpcID != trigger.NpcID && quest.EffectiveTurnInNpcID != trigger.NpcID))
                    continue;

                QUEST_STATE state = manager.GetState(quest);
                if (state == QUEST_STATE.Active || state == QUEST_STATE.ReadyToTurnIn)
                {
                    pending = true;
                    break;
                }
            }

            trigger.SetRequest(pending);
        }
    }
}