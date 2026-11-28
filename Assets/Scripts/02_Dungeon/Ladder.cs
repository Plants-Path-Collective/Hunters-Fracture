using UnityEngine;
using UnityEngine.InputSystem;
using Core;
using Core.CombatSystem.Units;
using Dungeon;

namespace World
{
    /// <summary>
    /// Takes the player to the next dungeon floor. Same flow as EmergencyExit: it listens to the
    /// Dungeon map's Interact action and saves the party to GameManager before loading. It also
    /// raises the floor in GameManager; the destination is the Dungeon scene itself, where
    /// DungeonSceneSetter activates a random variant of that floor. One instance per floor.
    /// </summary>
    public class Ladder : SceneDoor
    {
        private bool subscribed;

        private void OnEnable() => Subscribe();

        // InputManager may not exist yet in OnEnable if the scene starts before the persistent objects.
        private void Start() => Subscribe();

        protected override void OnDisable()
        {
            base.OnDisable();
            Unsubscribe();
        }

        private void Subscribe()
        {
            if (subscribed || InputManager.Instance == null) return;

            InputManager.Instance.Dungeon.Interact.performed += OnInteractPerformed;
            subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!subscribed) return;

            if (InputManager.Instance != null)
                InputManager.Instance.Dungeon.Interact.performed -= OnInteractPerformed;

            subscribed = false;
        }

        // SceneDoor.Interact() ignores the call unless the player is in range,
        // the door is not already loading, and the Dungeon map is active.
        private void OnInteractPerformed(InputAction.CallbackContext context) => Interact();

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