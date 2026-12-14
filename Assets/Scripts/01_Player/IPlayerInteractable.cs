using UnityEngine;

namespace Player
{
    public interface IPlayerInteractable
    {
        Transform InteractionPoint { get; }
        void Interact();

        // Defaults: NPCs and shops stay instant without changing their code.
        float HoldDuration => 0f;
        bool CanInteract => true;
        void OnHoldProgress(float progress) { }
    }
}