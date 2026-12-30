using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using Core;
using Core.Shop;
using Core.UI.Hints;

namespace Player
{
    [RequireComponent(typeof(NavMeshAgent))]
    public class PlayerController : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Movement")]
        [SerializeField] private float moveSpeed    = 5f;
        [SerializeField] private float acceleration = 10f;
        [SerializeField] private float deceleration = 15f;

        [Header("Rotation")]
        [SerializeField] private float rotationSpeed = 720f;

        [Header("Camera")]
        [SerializeField] private CinemachineBrain cinemachineBrain;
        [Tooltip("Social scene only: how many degrees the held input must change before movement adopts the current camera angle.")]
        [SerializeField, Range(5f, 90f)] private float basisRefreshAngle = 30f;

        [Header("Visuals")]
        [SerializeField] private GameObject modelRoot;
        [SerializeField] private GameObject weaponRoot;


        // ── Private state ─────────────────────────────────────────────────────

        private NavMeshAgent _agent;
        private Animator     _animator;

        private Vector2 _rawInput;
        private Vector3 _velocity;
        private float   _currentSpeed;
        private readonly Dictionary<IPlayerInteractable, int> _nearbyInteractables = new();
        private InputAction _socialMoveAction;
        private InputAction _dungeonMoveAction;
        private IPlayerInteractable _holding;
        private InteractionHintSource _hintSource;
        private float _holdTimer;
        private bool _inputUnavailableWarningLogged;

        // Camera axes captured when the current input direction started
        private Vector3 _basisForward;
        private Vector3 _basisRight;
        private Vector2 _basisInput;
        private bool    _hasBasis;
        private bool    _keepBasisWhileHeld;

        private static readonly int AnimMoveSpeed = Animator.StringToHash("MoveSpeed");

        // ── Lifecycle ─────────────────────────────────────────────────────────

        private void Awake()
        {
            _agent    = GetComponent<NavMeshAgent>();
            _animator = GetComponent<Animator>();
            _hintSource = GetComponent<InteractionHintSource>();

            // We drive rotation ourselves (camera-relative facing); the agent should only
            // constrain position to the NavMesh, never auto-rotate or auto-path on its own.
            _agent.updateRotation = false;
            _agent.updatePosition = true;

            if (cinemachineBrain == null)
                cinemachineBrain = Camera.main.GetComponent<CinemachineBrain>();

            if (cinemachineBrain == null)
                Debug.LogError("[PlayerController] No CinemachineBrain found. " +
                               "Make sure the main camera has a CinemachineBrain component.");
        }

        private void OnEnable()
        {
            TrySubscribeToInput();
            ShopController.Toggled += HandleShopToggled;
        }

        private void Start()
        {
            TrySubscribeToInput();
            ShopController.Toggled += HandleShopToggled;
        }

        private void OnDisable()
        {
            if (_socialMoveAction != null) UnsubscribeFromMove(_socialMoveAction);
            if (_dungeonMoveAction != null) UnsubscribeFromMove(_dungeonMoveAction);
            ResetHold();

            _socialMoveAction = null;
            _dungeonMoveAction = null;

            // Limpiar input al deshabilitarse para no heredar estado sucio
            _rawInput = Vector2.zero;
            _hasBasis = false;
            _nearbyInteractables.Clear();

            if (_hintSource != null) _hintSource.SetTarget(null);
            ShopController.Toggled -= HandleShopToggled;
        }

        private bool TrySubscribeToInput()
        {
            if (_socialMoveAction != null) return true;

            InputManager input = InputManager.Instance;
            if (input == null || input.Actions == null)
            {
                if (!_inputUnavailableWarningLogged)
                {
                    Debug.LogWarning($"[{nameof(PlayerController)}] Waiting for InputManager before subscribing to player input.", this);
                    _inputUnavailableWarningLogged = true;
                }

                return false;
            }

            _socialMoveAction = input.Social.Move;
            _dungeonMoveAction = input.Dungeon.Move;

            SubscribeToMove(_socialMoveAction);
            SubscribeToMove(_dungeonMoveAction);
            _inputUnavailableWarningLogged = false;
            return true;
        }

        private void SubscribeToMove(InputAction move)
        {
            move.performed += OnMovePerformed;
            move.canceled  += OnMoveCanceled;
            move.started   += OnMovePerformed;
        }

        private void UnsubscribeFromMove(InputAction move)
        {
            move.performed -= OnMovePerformed;
            move.canceled  -= OnMoveCanceled;
            move.started   -= OnMovePerformed;
        }

        private void OnTriggerEnter(Collider other)
        {
            #if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[{nameof(PlayerController)}] Trigger enter: '{other.name}' (tag: {other.tag}).", this);
            #endif
            
            UpdateNearbyInteractables(other, true);
        }

        private void OnTriggerExit(Collider other)
        {
            #if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[{nameof(PlayerController)}] Trigger exit: '{other.name}' (tag: {other.tag}).", this);
            #endif

            UpdateNearbyInteractables(other, false);
        }

        private void UpdateNearbyInteractables(Collider other, bool entering)
        {
            foreach (MonoBehaviour component in other.GetComponentsInParent<MonoBehaviour>())
            {
                if (component is not IPlayerInteractable interactable) continue;

                if (entering)
                {
                    _nearbyInteractables.TryGetValue(interactable, out int count);
                    _nearbyInteractables[interactable] = count + 1;
                    Debug.Log($"[{nameof(PlayerController)}] Registered nearby interactable '{component.name}'.", this);
                }
                else if (_nearbyInteractables.TryGetValue(interactable, out int count))
                {
                    if (count <= 1)
                        _nearbyInteractables.Remove(interactable);
                    else
                        _nearbyInteractables[interactable] = count - 1;

                    Debug.Log($"[{nameof(PlayerController)}] Unregistered nearby interactable '{component.name}'.", this);
                }
            }
        }

        // ── Interaction ───────────────────────────────────────────────────────

        private void UpdateInteraction()
        {
            IPlayerInteractable focused = FindNearest();
            if (_hintSource != null) _hintSource.SetTarget(focused); // null hides the hint

            InputManager input = InputManager.Instance;
            InputAction action = input != null ? input.GetInteractAction(input.CurrentMap) : null;
            if (action == null) { ResetHold(); return; }

            if (action.WasPressedThisFrame())
            {
                ResetHold();
                _holding = focused;
            }

            if (_holding == null) return;

            // Released, or walked closer to something else.
            if (!action.IsPressed() || focused != _holding) { ResetHold(); return; }

            _holdTimer += Time.deltaTime;
            float duration = _holding.HoldDuration;
            float progress = duration <= 0f ? 1f : Mathf.Clamp01(_holdTimer / duration);
            _holding.OnHoldProgress(progress);

            if (progress < 1f) return;

            IPlayerInteractable target = _holding;
            ResetHold(); // fires once per press
            target.Interact();
        }
        private IPlayerInteractable FindNearest()
        {
            IPlayerInteractable nearest = null;
            float nearestDistance = float.MaxValue;

            foreach (IPlayerInteractable interactable in _nearbyInteractables.Keys)
            {
                if (interactable is Object obj && obj == null) continue; // destroyed
                if (!interactable.CanInteract) continue;

                Transform point = interactable.InteractionPoint;
                if (point == null) continue;

                float distance = (point.position - transform.position).sqrMagnitude;
                if (distance >= nearestDistance) continue;

                nearest = interactable;
                nearestDistance = distance;
            }

            return nearest;
        }

        private void ResetHold()
        {
            if (_holding != null && !(_holding is Object obj && obj == null))
                _holding.OnHoldProgress(0f);

            _holding = null;
            _holdTimer = 0f;
        }

        private void Update()
        {
            if (_socialMoveAction == null)
                TrySubscribeToInput();

            UpdateInteraction();
            MoveAndRotate(GetCameraRelativeDirection(_rawInput));
            DriveAnimator();
        }

        // ── Input handlers ────────────────────────────────────────────────────

        private void OnMovePerformed(InputAction.CallbackContext ctx)
        {
            _rawInput = ctx.ReadValue<Vector2>();
            _keepBasisWhileHeld = ctx.action == _socialMoveAction;
        }

        private void OnMoveCanceled(InputAction.CallbackContext ctx)
            => _rawInput = Vector2.zero;

        // ── Movement ──────────────────────────────────────────────────────────

        private Vector3 GetCameraRelativeDirection(Vector2 input)
        {
            if (input.sqrMagnitude < 0.001f)
            {
                // Released: the next press uses whatever camera is active then
                _hasBasis = false;
                return Vector3.zero;
            }

            bool inputChanged = _hasBasis && Vector2.Angle(_basisInput, input) > basisRefreshAngle;

            if (!_hasBasis || !_keepBasisWhileHeld || inputChanged)
                CaptureCameraBasis(input);

            Vector2 clampedInput = Vector2.ClampMagnitude(input, 1f);
            return (_basisForward * clampedInput.y + _basisRight * clampedInput.x).normalized;
        }

        private void CaptureCameraBasis(Vector2 input)
        {
            Transform cameraTransform = cinemachineBrain.OutputCamera.transform;

            _basisForward = cameraTransform.forward;
            _basisRight   = cameraTransform.right;
            _basisForward.y = 0f;
            _basisRight.y   = 0f;
            _basisForward.Normalize();
            _basisRight.Normalize();

            _basisInput = input;
            _hasBasis   = true;
        }

        private void MoveAndRotate(Vector3 worldDirection)
        {
            Vector3 targetVelocity = worldDirection * moveSpeed;
            float   rate           = worldDirection.sqrMagnitude > 0.001f ? acceleration : deceleration;

            _velocity     = Vector3.MoveTowards(_velocity, targetVelocity, rate * Time.deltaTime);
            _currentSpeed = _velocity.magnitude;

            // Agent.Move applies a relative offset while constraining the result to the
            // NavMesh — same call shape as CharacterController.Move() had, but the surface
            // (and what counts as "walkable") is now whatever's baked into the NavMesh.
            _agent.Move(_velocity * Time.deltaTime);

            if (_velocity.sqrMagnitude > 0.01f)
            {
                Quaternion targetRotation = Quaternion.LookRotation(_velocity, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(
                    transform.rotation, targetRotation, rotationSpeed * Time.deltaTime);
            }
        }

        // ── Animator ──────────────────────────────────────────────────────────

        private void DriveAnimator()
        {
            if (_animator == null) return;
            _animator.SetFloat(AnimMoveSpeed, _currentSpeed / moveSpeed, 0.1f, Time.deltaTime);
        }

        private void SetModelVisible(bool visible)
        {
            if (modelRoot != null) modelRoot.SetActive(visible);
            if (weaponRoot != null) weaponRoot.SetActive(visible);
        }
        
        private void HandleShopToggled(bool isOpen) 
        {
            Debug.Log($"[Player] Shop open={isOpen}, model={modelRoot}, weapon={weaponRoot}", this);
            SetModelVisible(!isOpen);
        }
    }
}