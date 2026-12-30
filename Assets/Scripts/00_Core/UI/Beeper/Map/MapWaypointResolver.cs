using System;
using System.Collections.Generic;
using Core.Clock;
using Core.QuestsSystem;
using PlantsPathCo.DialogueSystem;
using UnityEngine;
using World;

namespace Core.UI.Beeper
{
    /// <summary>
    /// Decides which NPC and shop waypoints the map shows right now, from the scene's ConversationTriggers.
    /// It reads serialized data only (routines, quests), so NPCs switched off by SocialAreaRender still count.
    /// The map is only visible while the game is paused, so it is evaluated once each time it opens.
    /// </summary>
    public static class MapWaypointResolver
    {
        public struct Waypoint
        {
            /// <summary>Position in the social scene. The map converts it to its own space.</summary>
            public Vector3 worldPosition;
            public MAP_MARKER_TYPE type;
            public int npcID;
        }

        private static readonly DAY_PHASE[] Phases = { DAY_PHASE.Morning, DAY_PHASE.Afternoon, DAY_PHASE.Night };

        public static List<Waypoint> Resolve(bool log = false)
        {
            var waypoints = new List<Waypoint>();
            DAY_PHASE phase = GameClock.Instance != null ? GameClock.Instance.CurrentPhase : DAY_PHASE.None;
            QuestManager quests = QuestManager.Instance;

            ConversationTrigger[] triggers = UnityEngine.Object.FindObjectsByType<ConversationTrigger>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            if (log)
                Debug.Log($"[MapWaypoints] {triggers.Length} ConversationTrigger(s) found. Phase: {phase}. " +
                          $"QuestManager: {(quests != null ? "yes" : "NO")}.");

            foreach (ConversationTrigger trigger in triggers)
            {
                string who = $"NPC {trigger.NpcID} '{trigger.name}'";

                trigger.TryGetComponent(out MapWaypointOptions options);
                if (options != null && options.HideFromMap)
                {
                    if (log) Debug.Log($"[MapWaypoints] {who}: hidden by MapWaypointOptions.", trigger);
                    continue;
                }

                // Where it is and whether it is open: its routine entry for the current phase.
                Vector3 position = trigger.transform.position;
                bool available = true;

                if (phase != DAY_PHASE.None && trigger.TryGetComponent(out NPC npc))
                {
                    NpcRoutineEntry entry = ResolveEntry(npc, phase);
                    if (entry != null)
                    {
                        if (entry.destination != null) position = entry.destination.position;
                        available = entry.canInteract; // asleep, busy, shop closed...
                    }
                }

                bool hasQuestTurnIn = quests != null && HasQuestTurnIn(quests, trigger.NpcID);
                if (!available && !hasQuestTurnIn)
                {
                    if (log) Debug.Log($"[MapWaypoints] {who}: hidden, its routine entry for {phase} is not interactable.", trigger);
                    continue;
                }

                bool hasQuest = quests != null && HasQuestAction(quests, trigger.NpcID);
                bool visible = hasQuest
                               || hasQuestTurnIn
                               || NpcMeetTracker.HasMet(trigger.NpcID)
                               || (options != null && options.VisibleBeforeMeeting);
                if (!visible)
                {
                    if (log) Debug.Log($"[MapWaypoints] {who}: hidden, not met yet and no quest to offer or turn in.", trigger);
                    continue;
                }

                MAP_MARKER_TYPE type = hasQuestTurnIn ? MAP_MARKER_TYPE.QuestTurnIn
                    : hasQuest ? MAP_MARKER_TYPE.Quest
                    : trigger.CompareTag("ShopKeeper") ? MAP_MARKER_TYPE.Shop
                    : MAP_MARKER_TYPE.Npc;

                if (log) Debug.Log($"[MapWaypoints] {who}: SHOWN as {type} at world {position}.", trigger);

                waypoints.Add(new Waypoint { worldPosition = position, npcID = trigger.NpcID, type = type });
            }

            return waypoints;
        }

        // An NPC with no entry for this phase keeps doing what it did in the previous one.
        private static NpcRoutineEntry ResolveEntry(NPC npc, DAY_PHASE phase)
        {
            for (int i = Array.IndexOf(Phases, phase); i >= 0; i--)
            {
                NpcRoutineEntry entry = npc.GetEntry(Phases[i]);
                if (entry != null) return entry;
            }

            return null;
        }

        // A quest to offer, to turn in, or a talk step that counts right now.
        private static bool HasQuestAction(QuestManager manager, int npcID)
        {
            foreach (QuestSO quest in manager.Quests)
            {
                if (quest == null) continue;

                QUEST_STATE state = manager.GetState(quest);

                if (state == QUEST_STATE.Available && quest.giverNpcID == npcID
                    && QuestManager.InOfferWindow(quest) && HasLines(quest.offerConversation))
                    return true;

                if (state == QUEST_STATE.ReadyToTurnIn && quest.EffectiveTurnInNpcID == npcID
                    && QuestManager.InTurnInWindow(quest) && HasLines(quest.turnInConversation))
                    return true;
            }

            manager.GetInteraction(npcID, out _, out bool pending);
            return pending;
        }

        private static bool HasQuestTurnIn(QuestManager manager, int npcID)
        {
            foreach (QuestSO quest in manager.Quests)
            {
                if (quest == null || quest.EffectiveTurnInNpcID != npcID) continue;

                QUEST_STATE state = manager.GetState(quest);
                if (state == QUEST_STATE.Active || state == QUEST_STATE.ReadyToTurnIn)
                    return true;
            }

            return false;
        }

        private static bool HasLines(ConversationSO conversation) =>
            conversation != null && conversation.lines != null && conversation.lines.Length > 0;
    }
}