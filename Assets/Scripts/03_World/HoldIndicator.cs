using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Core;

namespace World
{
    /// <summary>
    /// Radial hold indicator for a <see cref="SceneDoor"/>. Fills while the Interact action is held.
    /// Visibility is handled elsewhere (door events); this only drives fillAmount while the object is active.
    /// </summary>
    public class HoldIndicator : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("Door to follow. Empty = searches in the parents.")]
        [SerializeField] private SceneDoor door;

        [Tooltip("Image with Image Type = Filled. Its fillAmount shows the hold progress.")]
        [SerializeField] private Image fill;

        private InputAction interactAction;

        private void Awake()
        {
            if (door == null) door = GetComponentInParent<SceneDoor>();
            if (door == null) Debug.LogError("[HoldIndicator] No SceneDoor found in the parents.", this);
            if (fill == null) Debug.LogError("[HoldIndicator] 'fill' is not assigned.", this);
        }

        private void OnEnable()
        {
            if (fill != null) fill.fillAmount = 0f;
        }

        private void Update()
        {
            if (fill == null || door == null) return;

            // InputManager may not exist yet when this component wakes up, so resolve it lazily.
            if (interactAction == null && InputManager.Instance != null)
                interactAction = InputManager.Instance.GetInteractAction(door.InteractMap);

            if (interactAction == null) return;

            fill.fillAmount = interactAction.inProgress
                ? interactAction.GetTimeoutCompletionPercentage()
                : 0f;
        }
    }
}