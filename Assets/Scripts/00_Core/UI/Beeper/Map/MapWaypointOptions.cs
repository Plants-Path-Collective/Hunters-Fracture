using UnityEngine;

namespace Core.UI.Beeper
{
    /// <summary>
    /// Optional. Put it on an NPC or shop (next to its ConversationTrigger) to change how it appears on the map.
    /// Without it: shown once the player has met it, or while it has a quest to give or receive.
    /// </summary>
    public class MapWaypointOptions : MonoBehaviour
    {
        [Tooltip("Never shown on the map.")]
        [SerializeField] private bool hideFromMap;

        [Tooltip("Shown from the start, before the player meets it (e.g. the main shops).")]
        [SerializeField] private bool visibleBeforeMeeting;

        public bool HideFromMap => hideFromMap;
        public bool VisibleBeforeMeeting => visibleBeforeMeeting;
    }
}