using System.Collections.Generic;
using UnityEngine;
using PlantsPathCo.DialogueSystem;
using Core.UI;
using Core.CombatSystem.ItemSystem;

namespace Core.QuestsSystem
{
    /// <summary>Dialogue action: turns in a quest (charges money if the condition says so).</summary>
    [CreateAssetMenu(menuName = "Dialogue System/Dialogue Actions/Turn In Quest", fileName = "TurnInQuest_")]
    public class TurnInQuestActionSO : DialogueActionSO
    {
        [SerializeField] private QuestSO quest;

        public override void Execute(ConversationTrigger source)
        {
            if (QuestManager.Instance == null)
            {
                Debug.LogWarning("[Quests] No QuestManager: quest not turned in.", this);
                return;
            }

            List<ItemSO> items = QuestManager.Instance.GetHandOverItems(quest);
            if (items.Count == 0)
            {
                TurnIn(false);
                return;
            }

            // Check everything else first, so the player never gives an item for nothing.
            if (!QuestManager.Instance.CanTurnIn(quest, out string reason, true))
            {
                Debug.LogWarning($"[Quests] Turn-in failed: {reason}", this);
                return;
            }

            DialogueManager dialogue = DialogueManager.Instance;
            if (dialogue != null) dialogue.Suspend();

            bool opened = ItemAssignationController.TryOpenHandOver(items, handedOver =>
            {
                if (handedOver) TurnIn(true);
                if (dialogue != null) dialogue.Resume(handedOver);
            });

            if (!opened && dialogue != null) dialogue.Resume(false);
        }

        private void TurnIn(bool itemsHandedOver)
        {
            if (!QuestManager.Instance.TryTurnIn(quest, out string reason, itemsHandedOver))
                Debug.LogWarning($"[Quests] Turn-in failed: {reason}", this);
        }
    }
}