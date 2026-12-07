using UnityEngine;
using Core.CombatSystem;
using Core.CombatSystem.Units;

namespace Core.TutorialSystem
{
    /// <summary>
    /// Translates CombatController events into tutorial signals.
    /// Lives in CombatStage, so it dies with the combat and never leaves stale subscriptions.
    /// </summary>
    public class CombatTutorialReporter : MonoBehaviour
    {
        private const string CombatEndBlockReason = "combat_end";

        [Header("References")]
        [Tooltip("Controller of this CombatStage whose events are translated.")]
        [SerializeField] private CombatController combatController;

        private void OnEnable()
        {
            if (combatController == null)
            {
                Debug.LogWarning($"[{nameof(CombatTutorialReporter)}] No CombatController assigned.", this);
                return;
            }

            combatController.OnTurnStart += HandleTurnStart;
            combatController.OnCombatEnd += HandleCombatEnd;
        }

        private void OnDisable()
        {
            // Release first: the stage may be unloaded while the end-of-combat block is active.
            TutorialManager.Instance?.SetBlocked(CombatEndBlockReason, false);

            if (combatController == null) return;

            combatController.OnTurnStart -= HandleTurnStart;
            combatController.OnCombatEnd -= HandleCombatEnd;
        }

        // Start instead of OnCombatStart: the reporter existing means a combat just began,
        // and it cannot miss an event raised before this component subscribed.
        private void Start() => TutorialSignals.Raise("combat_started");

        private void HandleTurnStart(Unit unit)
        {
            if (unit != null && unit.Team == UNIT_TEAM.Ally)
                TutorialSignals.Raise("combat_ally_turn");
        }

        private void HandleCombatEnd(COMBAT_OUTCOME outcome) =>
            TutorialManager.Instance?.SetBlocked(CombatEndBlockReason, true);
    }
}