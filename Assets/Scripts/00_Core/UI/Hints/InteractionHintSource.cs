using Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Core.UI.Hints
{
    /// <summary>
    /// Put on the player. The interaction detector reports the focused target here.
    /// </summary>
    public class InteractionHintSource : MonoBehaviour
    {
        private IPlayerInteractable _target;
        private Object _targetObject;
        private InputAction _action;

        public void SetTarget(IPlayerInteractable target)
        {
            if (ReferenceEquals(_target, target)) return;

            Clear();
            _target = target;
            _targetObject = target as Object;
        }

        private void Update()
        {
            InputHintHUD hud = InputHintHUD.Instance;
            if (hud == null || _target == null) return;

            if (_targetObject == null) { Clear(); return; }
            if (!_target.CanInteract) { hud.Hide(_targetObject); return; }

            InputAction action = InputManager.Instance.GetInteractAction(InputManager.Instance.CurrentMap);
            if (action == null) return; // the HUD hides the row while its map is disabled

            if (_action != action) hud.Hide(_targetObject);
            _action = action;

            hud.Show(_targetObject, action, _target.HintLabel, _target.HintPriority,
                _target.HintGlyphs, _target.HoldDuration > 0f, _target.HoldProgress,
                _target.IsBlocked);
        }

        private void OnDisable() => Clear();

        private void Clear()
        {
            if (InputHintHUD.Instance != null && !ReferenceEquals(_targetObject, null))
                InputHintHUD.Instance.Hide(_targetObject);

            _target = null;
            _targetObject = null;
            _action = null;
        }
    }
}