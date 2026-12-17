using System;
using UnityEngine;
using Core.Clock;
using PlantsPathCo.DialogueSystem;

namespace Core.QuestsSystem
{
    /// <summary>Finishes when the player completes a conversation with the listed NPCs.</summary>
    [CreateAssetMenu(fileName = "Condition_Interact_", menuName = "Quests/Conditions/Interact With NPCs")]
    public class InteractConditionSO : QuestConditionSO
    {
        [Serializable]
        public class Entry
        {
            [Tooltip("npcID of the ConversationTrigger.")]
            public int npcID;

            [Tooltip("Played while this NPC still counts. Empty = its usual conversation.")]
            public ConversationSO pendingConversation;

            [Tooltip("Played after it was counted, while the step is still active. Empty = its usual conversation.")]
            public ConversationSO doneConversation;

            [Tooltip("Phases in which talking to this NPC counts. None = any phase.")]
            public DAY_PHASE phases;

            /// <summary>True if talking counts right now. Also true without a GameClock (test scenes).</summary>
            public bool AllowsNow =>
                phases == DAY_PHASE.None || GameClock.Instance == null || GameClock.Instance.IsIn(phases);
        }

        [SerializeField] private Entry[] entries = Array.Empty<Entry>();

        [Tooltip("How many different NPCs are needed. 0 = all of them.")]
        [SerializeField, Min(0)] private int requiredCount;

        public override int Target => requiredCount > 0 ? requiredCount : entries.Length;

        public override int GetCurrent(int counted) => counted;

        // Progress is pushed by QuestManager.CompleteInteraction, so there is nothing to subscribe to.
        public override Action Listen(Action<int> onProgress) => null;

        public Entry Find(int npcID) => Array.Find(entries, e => e.npcID == npcID);
    }
}