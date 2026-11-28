using DG.Tweening;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Components;

namespace World
{
    /// <summary>
    /// Feedback for a <see cref="SceneDoor"/> that refuses to open (e.g. the dungeon entrance outside
    /// its allowed phases). Shakes the icons root and temporarily replaces the prompt text with the
    /// localized denial reason, then restores the original prompt.
    /// Place it on the same GameObject as the SceneDoor.
    /// </summary>
    [RequireComponent(typeof(SceneDoor))]
    public class DoorDeniedFeedback : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("Root of the icons (input icon + hold indicator). It is the object that shakes.")]
        [SerializeField] private RectTransform iconsRoot;

        [SerializeField] private RectTransform canvasRect;

        [Tooltip("Localize String Event of the prompt text below the icon (e.g. 'Enter the sewers').")]
        [SerializeField] private LocalizeStringEvent promptText;

        [Header("Shake")]
        [Tooltip("Duration of the shake in seconds.")]
        [SerializeField] private float shakeDuration = 0.4f;

        [Tooltip("Horizontal shake strength as a fraction of the canvas width (0.06 = 6%).")]
        [Range(0.01f, 0.3f)]
        [SerializeField] private float shakeStrength = 0.06f;

        [Tooltip("How many oscillations the shake has.")]
        [SerializeField] private int shakeVibrato = 20;

        [Header("Message")]
        [Tooltip("Seconds the denial message stays before the original prompt comes back.")]
        [SerializeField] private float messageDuration = 2f;

        private SceneDoor door;
        private LocalizedString defaultPrompt;
        private Vector2 basePosition;
        private Tween shakeTween;
        private Tween restoreTween;
        private float shakeDistance;

        private void Awake()
        {
            door = GetComponent<SceneDoor>();

            if (iconsRoot == null || promptText == null)
            {
                Debug.LogError("[DoorDeniedFeedback] 'iconsRoot' or 'promptText' is not assigned.", this);
                enabled = false;
                return;
            }

            basePosition = iconsRoot.anchoredPosition;
            shakeDistance = canvasRect.rect.width * shakeStrength;
            defaultPrompt = promptText.StringReference;
        }

        private void OnEnable()
        {
            door.onEntryDenied.AddListener(HandleEntryDenied);
            door.onPlayerInRangeChanged.AddListener(HandleRangeChanged);
        }

        private void OnDisable()
        {
            door.onEntryDenied.RemoveListener(HandleEntryDenied);
            door.onPlayerInRangeChanged.RemoveListener(HandleRangeChanged);
            ResetVisuals();
        }

        private void HandleEntryDenied(LocalizedString message)
        {
            // Restart the shake from the resting position if the player spams the action.
            shakeTween?.Kill();
            iconsRoot.anchoredPosition = basePosition;
            shakeTween = iconsRoot
                .DOShakeAnchorPos(shakeDuration, new Vector2(shakeDistance, 0f), shakeVibrato, 0f, false, true)
                .SetUpdate(true);

            if (message == null || message.IsEmpty) return;

            promptText.StringReference = message;

            restoreTween?.Kill();
            restoreTween = DOVirtual.DelayedCall(messageDuration, RestorePrompt).SetUpdate(true);
        }

        private void HandleRangeChanged(bool inRange)
        {
            // Leaving the range cancels everything so the next visit starts clean.
            if (!inRange) ResetVisuals();
        }

        private void RestorePrompt()
        {
            if (promptText != null && defaultPrompt != null)
                promptText.StringReference = defaultPrompt;
        }

        private void ResetVisuals()
        {
            shakeTween?.Kill();
            restoreTween?.Kill();

            if (iconsRoot != null) iconsRoot.anchoredPosition = basePosition;
            RestorePrompt();
        }
    }
}