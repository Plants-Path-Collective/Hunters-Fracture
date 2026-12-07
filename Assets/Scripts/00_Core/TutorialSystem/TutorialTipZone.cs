using UnityEngine;

namespace Core.TutorialSystem
{
    /// <summary>
    /// Requests a tip when the player enters this trigger volume (e.g. the door of a room).
    /// The tip's own seen state, scene context, blockers and prerequisites still apply,
    /// so walking in and out of the zone never repeats a tip.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class TutorialTipZone : MonoBehaviour
    {
        [Header("Tip")]
        [Tooltip("Tip requested when the player enters. Leave the tip's own Trigger empty: this zone is its trigger.")]
        [SerializeField] private TutorialTipSO tip;

        [Header("Detection")]
        [Tooltip("Tag of the player collider.")]
        [SerializeField] private string playerTag = "Player";

        private void Reset() => GetComponent<Collider>().isTrigger = true;

        private void Awake()
        {
            if (tip == null)
                Debug.LogWarning($"[{nameof(TutorialTipZone)}] No tip assigned.", this);

            if (!GetComponent<Collider>().isTrigger)
                Debug.LogWarning($"[{nameof(TutorialTipZone)}] The collider is not a trigger, so it will never fire.", this);
        }

        private void OnTriggerEnter(Collider other)
        {
            if (tip == null || !other.CompareTag(playerTag)) return;

            TutorialManager.Instance?.Request(tip);
        }

        private void OnDrawGizmos()
        {
            var zoneCollider = GetComponent<Collider>();
            if (zoneCollider == null) return;

            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.6f);
            Gizmos.DrawWireCube(zoneCollider.bounds.center, zoneCollider.bounds.size);
        }
    }
}