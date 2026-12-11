using UnityEngine;
using Core;
using Core.CombatSystem.Units;
using Dungeon;

namespace World
{
    /// <summary>
    /// Takes the player to the next dungeon floor. Same flow as EmergencyExit: it saves the party to GameManager before loading. It also
    /// raises the floor in GameManager; the destination is the Dungeon scene itself, where
    /// DungeonSceneSetter activates a random variant of that floor. One instance per floor.
    /// </summary>
    public class Ladder : SceneDoor
    {
        protected override bool OnBeforeLoad()
        {
            DungeonSceneSetter setter = FindFirstObjectByType<DungeonSceneSetter>();
            if (setter == null || PlayerEntity.Instance == null || GameManager.Instance == null)
            {
                Debug.LogError("[Ladder] DungeonSceneSetter, PlayerEntity or GameManager is missing; not going up.", this);
                return false;
            }

            // The reload rebuilds PlayerEntity from GameManager.party, so save it first.
            AllyParty party = PlayerEntity.Instance.Party;
            GameManager.Instance.SetCurrentParty(party);

            if (!GameManager.Instance.TryAdvanceFloor(setter.FloorCount))
            {
                Debug.LogWarning($"[Ladder] '{name}' is on the last floor: there is no next one.", this);
                return false;
            }

            Debug.Log($"[Ladder] Going up to floor {GameManager.Instance.CurrentFloor}.", this);
            return true;
        }
    }
}