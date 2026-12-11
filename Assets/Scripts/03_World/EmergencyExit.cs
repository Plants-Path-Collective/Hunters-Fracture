using UnityEngine;
using Core.CombatSystem.Units;
using Dungeon;

namespace World
{
    /// <summary>
    /// Dungeon exit back to the Social scene. Before loading, it hands the current party (HP/SP and inventories included) from PlayerEntity
    /// to GameManager. The destination spawn is configured with SceneDoor's "Target Spawn Id".
    /// </summary>
    public class EmergencyExit : SceneDoor
    {
        protected override bool OnBeforeLoad()
        {
            if (PlayerEntity.Instance == null || GameManager.Instance == null)
            {
                Debug.LogError("[EmergencyExit] PlayerEntity or GameManager is missing; the party was not saved.", this);
                return false;
            }

            AllyParty party = PlayerEntity.Instance.Party;
            GameManager.Instance.SetCurrentParty(party);
            GameManager.Instance.ResetFloor();
            Debug.Log($"[EmergencyExit] Saved party to GameManager ({party.Count} members).", this);
            return true;
        }
    }
}