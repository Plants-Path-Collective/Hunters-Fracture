using UnityEngine;

namespace Core.UI.Beeper
{
    public enum MAP_MARKER_TYPE { Landmark, Shop, Npc, Quest, Dungeon, QuestTurnIn }

    /// <summary>
    /// Place one on an empty object in the map scene, where the icon should appear on the 3D model.
    /// Its icon and name in the legend come from the MapViewer, by type.
    /// </summary>
    public class MapMarker : MonoBehaviour
    {
        [SerializeField] private MAP_MARKER_TYPE type;

        public MAP_MARKER_TYPE Type => type;

        private void OnDrawGizmos()
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(transform.position, 0.3f);
        }
    }
}