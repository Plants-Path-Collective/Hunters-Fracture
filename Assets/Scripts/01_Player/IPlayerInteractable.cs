using Core.UI.Hints;
using UnityEngine;
using UnityEngine.Localization;

namespace Player
{
    public interface IPlayerInteractable
    {
        Transform InteractionPoint { get; }
        void Interact();

        // Defaults: NPCs and shops stay instant without changing their code.
        float HoldDuration => 0f;
        bool CanInteract => true;
        // Focusable, but it would fail right now: the hint is dimmed and the hold does not fill.
        bool IsBlocked => false;
        void OnHoldProgress(float progress) { }
        float HoldProgress => 0f;

        // Input hint. A null label or glyphs falls back to the generic Interact hint.
        LocalizedString HintLabel => null;
        int HintPriority => 5;
        InputGlyphs HintGlyphs => null;
    }
}