using System.Collections.Generic;
using UnityEngine;

namespace Core.UI.Beeper
{
    /// <summary>
    /// One per map scene. Gives the Beeper's MapViewer everything it needs from the 3D scene:
    /// the camera, the orbit center and limits, the area objects and the markers.
    /// </summary>
    public class MapSceneRoot : MonoBehaviour
    {
        public static MapSceneRoot Instance { get; private set; }

        [Header("References")]
        [Tooltip("Renders into the Beeper's RenderTexture. Leave its Target Texture empty; the viewer sets it.")]
        [SerializeField] private Camera mapCamera;
        [Tooltip("Point the camera orbits around, usually the center of the model.")]
        [SerializeField] private Transform pivot;
        [Tooltip("Parent of the MapMarker objects. Empty = this object.")]
        [SerializeField] private Transform markersRoot;

        [Header("World mapping")]
        [Tooltip("Map-space transform for the social scene's origin (0,0,0). Its position, rotation and scale turn " +
                 "social positions into map positions. Assign a transform at the map origin (usually MarkersRoot), " +
                 "not a parent transform at a different world position.")]
        [SerializeField] private Transform worldOrigin;
        [Tooltip("Lifts the waypoint icons above the model, in map units.")]
        [SerializeField] private float waypointLift = 0.5f;

        [Header("Areas")]
        [Tooltip("areaID (SocialAreaRender) > object with that area's renderers.")]
        [SerializeField] private SerializableDictionary<string, GameObject> areas = new();

        [Header("Orbit")]
        [SerializeField] private float startYaw = 30f;
        [SerializeField, Range(5f, 89f)] private float startPitch = 50f;
        [SerializeField, Min(0.1f)] private float startDistance = 20f;
        [SerializeField, Min(0.1f)] private float minDistance = 8f;
        [SerializeField, Min(0.1f)] private float maxDistance = 40f;
        [SerializeField, Range(5f, 89f)] private float minPitch = 20f;
        [SerializeField, Range(5f, 89f)] private float maxPitch = 85f;

        private MapMarker[] markers = System.Array.Empty<MapMarker>();

        public bool HasWorldMapping => worldOrigin != null;

        /// <summary>Converts a position of the social scene into the map scene.</summary>
        public Vector3 WorldToMap(Vector3 world) =>
            worldOrigin.TransformPoint(world) + Vector3.up * waypointLift;

        public Camera Camera => mapCamera;
        public Transform Pivot => pivot;
        public IReadOnlyDictionary<string, GameObject> Areas => areas;
        public IReadOnlyList<MapMarker> Markers => markers;
        public float StartYaw => startYaw;
        public float StartPitch => startPitch;
        public float StartDistance => startDistance;
        public float MinDistance => minDistance;
        public float MaxDistance => Mathf.Max(maxDistance, minDistance + 0.01f);
        public float MinPitch => minPitch;
        public float MaxPitch => Mathf.Max(maxPitch, minPitch);

        private void Awake()
        {
            Instance = this;

            if (mapCamera == null || pivot == null)
            {
                Debug.LogError("[MapSceneRoot] Assign the camera and the pivot.", this);
                return;
            }

            // Off until the viewer gives it a RenderTexture; otherwise it would draw to the screen.
            mapCamera.enabled = false;

            // A second listener only produces console warnings.
            if (mapCamera.TryGetComponent(out AudioListener listener)) listener.enabled = false;

            Transform root = markersRoot != null ? markersRoot : transform;
            markers = root.GetComponentsInChildren<MapMarker>(true);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }
    }
}