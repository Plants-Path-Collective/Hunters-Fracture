using System;
using System.Collections;
using System.Collections.Generic;
using Core.Render;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Localization;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Core.UI.Beeper
{
    public enum MAP_PULSE_STYLE { Breathe, Blink }

    /// <summary>
    /// 3D map viewer. Put it on the Maps panel: when the panel turns on it loads the map scene
    /// additively, draws it into a RenderTexture shown by a RawImage, and unloads everything when the
    /// panel turns off. Orbit and zoom use unscaled time because the game is paused while the Beeper is open.
    /// </summary>
    public class MapViewer : MonoBehaviour
    {
        [Header("Scene")]
        [Tooltip("Map scene. It must be in Build Settings.")]
        [SerializeField] private string mapSceneName = "Map";

        [Header("Display")]
        [SerializeField] private RawImage view;
        [Tooltip("Child of the RawImage that fills it. Markers are placed inside it.")]
        [SerializeField] private RectTransform markerLayer;
        [Tooltip("Selectable on the RawImage with Navigation = None. Keeps the right stick from moving the UI selection.")]
        [SerializeField] private Selectable focusTarget;
        [SerializeField, Range(0.5f, 2f)] private float renderScale = 1f;

        [Header("Markers")]
        [SerializeField] private MapMarkerView markerPrefab;
        [Tooltip("Icon and legend name of each marker type.")]
        [SerializeField] private List<MarkerTypeInfo> markerTypes = new();
        [Tooltip("Logs why each NPC and shop waypoint is shown or hidden, and where it lands. Turn off when done.")]
        [SerializeField] private bool logWaypoints;

        [Header("Controls")]
        [Tooltip("Degrees per pixel of mouse drag.")]
        [SerializeField, Min(0f)] private float mouseRotateSpeed = 0.25f;
        [Tooltip("Degrees per second at full right stick.")]
        [SerializeField, Min(0f)] private float stickRotateSpeed = 120f;
        [Tooltip("Share of the zoom range per mouse wheel notch.")]
        [SerializeField, Range(0.01f, 0.5f)] private float wheelZoomStep = 0.1f;
        [Tooltip("Share of the zoom range per second at full trigger.")]
        [SerializeField, Min(0f)] private float triggerZoomSpeed = 0.6f;
        [Tooltip("Mouse drag: on = the map follows the drag, off = it goes the opposite way.")]
        [SerializeField] private bool invertMouseX = true;
        [SerializeField] private bool invertMouseY;
        [Tooltip("Gamepad right stick vertical axis.")]
        [SerializeField] private bool invertY;
        [Tooltip("Left stick: share of the camera distance moved per second.")]
        [SerializeField, Min(0f)] private float stickPanSpeed = 0.6f;
        [Tooltip("Mouse left drag moves the focus. On = the map goes the opposite way.")]
        [SerializeField] private bool invertMousePan;
        [Tooltip("How far past the model the focus can go.")]
        [SerializeField, Min(0f)] private float panMargin = 2f;
        [SerializeField, Min(1f)] private float smoothing = 12f;

        [Header("Current area")]
        [Tooltip("Breathe: smooth glow in and out. Blink: sharp on and off.")]
        [SerializeField] private MAP_PULSE_STYLE pulseStyle = MAP_PULSE_STYLE.Breathe;
        [Tooltip("Seconds per cycle.")]
        [SerializeField, Min(0.1f)] private float pulsePeriod = 2.5f;
        [Tooltip("Blink only: share of the cycle spent at full brightness.")]
        [SerializeField, Range(0.1f, 0.9f)] private float blinkOnShare = 0.5f;

        [Tooltip("Float property of the shader that drives the glow (Hologram: _Emission_Scale). Empty = unused.")]
        [SerializeField] private string emissionProperty = "_Emission_Scale";
        [Tooltip("Multiplier of the material's own emission at the dimmest and brightest point of the pulse.")]
        [SerializeField] private Vector2 emissionRange = new Vector2(0.5f, 2f);

        [Tooltip("Color property of the shader (Hologram: _Hologram_Color). Empty = unused.")]
        [SerializeField] private string colorProperty = "_Hologram_Color";
        [Tooltip("Multiplier of the material's own color (alpha untouched).")]
        [SerializeField] private Vector2 colorRange = new Vector2(1f, 1.3f);

        [Serializable]
        public class MarkerTypeInfo
        {
            public MAP_MARKER_TYPE type;
            public Sprite icon;
            public LocalizedString name;
        }

        /// <summary>Raised once the map is loaded and drawing. The Beeper shows the legend then.</summary>
        public event Action Opened;

        public Selectable FocusTarget => focusTarget;

        /// <summary>Configured legend entries, in the order of the list above.</summary>
        public List<MarkerTypeInfo> GetLegend()
        {
            var legend = new List<MarkerTypeInfo>();
            foreach (MarkerTypeInfo info in markerTypes)
                if (info != null) legend.Add(info);
            return legend;
        }

        private Sprite GetIcon(MAP_MARKER_TYPE type)
        {
            foreach (MarkerTypeInfo info in markerTypes)
                if (info != null && info.type == type) return info.icon;
            return null;
        }

        // Scene and render state
        private AsyncOperation _loadOp;
        private AsyncOperation _unloadOp;
        private bool _ownsScene;
        private MapSceneRoot _root;
        private Camera _cam;
        private RenderTexture _rt;
        private bool _ready;

        // View state; kept between openings so the map stays where the player left it.
        private float _yaw, _pitch, _distance;
        private float _tYaw, _tPitch, _tDistance;

        private InputAction _rotate;
        private InputAction _zoom;
        private InputAction _pan;

        // The orbit center. Starts under the current area and is moved by panning.
        private Vector3 _focus, _tFocus;
        private Bounds _bounds;
        private bool _hasBounds;
        private bool _dragStartedOnMap;

        private readonly List<(Vector3 position, MapMarkerView view)> _markers = new();
        private struct HighlightTarget
        {
            public Renderer renderer;
            public bool hasEmission;
            public float emission;
            public bool hasColor;
            public Color color;
        }

        private readonly List<HighlightTarget> _highlighted = new();
        private MaterialPropertyBlock _block;
        private int _colorId;
        private int _emissionId;

        private void Awake()
        {
            _colorId = string.IsNullOrEmpty(colorProperty) ? 0 : Shader.PropertyToID(colorProperty);
            _emissionId = string.IsNullOrEmpty(emissionProperty) ? 0 : Shader.PropertyToID(emissionProperty);

            _rotate = new InputAction("MapRotate", InputActionType.Value, expectedControlType: "Vector2");
            _rotate.AddBinding("<Gamepad>/rightStick").WithProcessor("stickDeadzone");
            _rotate.AddBinding("<Mouse>/delta");

            _pan = new InputAction("MapPan", InputActionType.Value, expectedControlType: "Vector2");
            _pan.AddBinding("<Gamepad>/leftStick").WithProcessor("stickDeadzone");
            _pan.AddBinding("<Mouse>/delta");

            _zoom = new InputAction("MapZoom", InputActionType.Value, expectedControlType: "Axis");
            _zoom.AddCompositeBinding("1DAxis")
                .With("Negative", "<Gamepad>/leftTrigger")
                .With("Positive", "<Gamepad>/rightTrigger");
            _zoom.AddBinding("<Mouse>/scroll/y");
        }

        private void OnDestroy()
        {
            _rotate?.Dispose();
            _zoom?.Dispose();
            _pan?.Dispose();
        }

        private void OnEnable() => StartCoroutine(OpenRoutine());
        private void OnDisable() => Close();

        #region Open / close

        private IEnumerator OpenRoutine()
        {
            // A fast close and reopen: let the previous load or unload finish first.
            while ((_loadOp != null && !_loadOp.isDone) || (_unloadOp != null && !_unloadOp.isDone))
                yield return null;

            Scene scene = SceneManager.GetSceneByName(mapSceneName);
            if (!scene.isLoaded)
            {
                _loadOp = SceneManager.LoadSceneAsync(mapSceneName, LoadSceneMode.Additive);
                if (_loadOp == null)
                {
                    Debug.LogError($"[MapViewer] Could not load '{mapSceneName}'. Is it in Build Settings?", this);
                    yield break;
                }

                _ownsScene = true;
                yield return _loadOp;
            }

            _root = MapSceneRoot.Instance;
            if (_root == null || _root.Camera == null)
            {
                Debug.LogError("[MapViewer] The map scene has no MapSceneRoot with a camera.", this);
                yield break;
            }

            Canvas.ForceUpdateCanvases(); // the RawImage needs its real size to pick the texture size
            CreateRenderTexture();

            _cam = _root.Camera;
            _cam.targetTexture = _rt;
            _cam.enabled = true;
            view.texture = _rt;

            InitView();
            BuildMarkers();
            SetupHighlight();
            SocialAreaRender.OnAreaChanged += HandleAreaChanged;

            _rotate.Enable();
            _zoom.Enable();
            _pan.Enable();
            _ready = true;
            Opened?.Invoke();
        }

        private void Close()
        {
            _ready = false;
            _rotate?.Disable();
            _zoom?.Disable();
            _pan?.Disable();
            SocialAreaRender.OnAreaChanged -= HandleAreaChanged;

            ClearHighlight();
            ClearMarkers();

            if (_cam != null)
            {
                _cam.enabled = false;
                _cam.targetTexture = null;
            }
            _cam = null;
            _root = null;

            if (view != null) view.texture = null;
            if (_rt != null)
            {
                _rt.Release();
                Destroy(_rt);
                _rt = null;
            }

            if (!_ownsScene) return;

            // Closed while still loading: unload as soon as it finishes.
            if (_loadOp != null && !_loadOp.isDone) _loadOp.completed += _ => UnloadOwnedScene();
            else UnloadOwnedScene();
        }

        private void UnloadOwnedScene()
        {
            _ownsScene = false;

            Scene scene = SceneManager.GetSceneByName(mapSceneName);
            if (scene.isLoaded) _unloadOp = SceneManager.UnloadSceneAsync(scene);
        }

        private void CreateRenderTexture()
        {
            Vector2 size = view.rectTransform.rect.size;
            float scale = view.canvas != null ? view.canvas.scaleFactor : 1f;

            int width = Mathf.Clamp(Mathf.RoundToInt(size.x * scale * renderScale), 64, 4096);
            int height = Mathf.Clamp(Mathf.RoundToInt(size.y * scale * renderScale), 64, 4096);

            _rt = new RenderTexture(width, height, 24, RenderTextureFormat.Default)
            {
                name = "MapViewRT",
                antiAliasing = 4
            };
            _rt.Create();
        }

        #endregion

        #region Camera

        private void InitView()
        {
            ComputeBounds();
            _tFocus = _focus = GetAreaFocus();

            // Every opening starts from the map's own start values: angle, zoom and focus all reset.
            _tYaw = _root.StartYaw;
            _tPitch = _root.StartPitch;
            _tDistance = _root.StartDistance;

            _tPitch = Mathf.Clamp(_tPitch, _root.MinPitch, _root.MaxPitch);
            _tDistance = Mathf.Clamp(_tDistance, _root.MinDistance, _root.MaxDistance);
            _yaw = _tYaw;
            _pitch = _tPitch;
            _distance = _tDistance;
            ApplyCamera();
        }

        private void LateUpdate()
        {
            if (!_ready) return;

            float dt = Time.unscaledDeltaTime;
            ReadInput(dt);

            float k = 1f - Mathf.Exp(-smoothing * dt);
            _yaw = Mathf.Lerp(_yaw, _tYaw, k);
            _pitch = Mathf.Lerp(_pitch, _tPitch, k);
            _distance = Mathf.Lerp(_distance, _tDistance, k);
            _focus = Vector3.Lerp(_focus, _tFocus, k);

            ApplyCamera();
            UpdateMarkers();
            UpdateHighlight();
        }

        private void ReadInput(float dt)
        {
            Mouse mouse = Mouse.current;
            UpdateDragStart(mouse);

            ReadRotate(dt, mouse);
            ReadPan(dt, mouse);

            float zoom = _zoom.ReadValue<float>();
            if (Mathf.Abs(zoom) > 0.001f)
            {
                float range = _root.MaxDistance - _root.MinDistance;
                float amount = _zoom.activeControl?.device is Mouse
                    ? Mathf.Sign(zoom) * wheelZoomStep
                    : zoom * triggerZoomSpeed * dt;

                _tDistance -= amount * range;
            }

            _tPitch = Mathf.Clamp(_tPitch, _root.MinPitch, _root.MaxPitch);
            _tDistance = Mathf.Clamp(_tDistance, _root.MinDistance, _root.MaxDistance);
            _tFocus = ClampToBounds(_tFocus);
        }

        // A drag only counts if it started on the map, so clicking the side menu never moves it.
        private void UpdateDragStart(Mouse mouse)
        {
            if (mouse == null) return;

            if (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame)
                _dragStartedOnMap = RectTransformUtility.RectangleContainsScreenPoint(
                    view.rectTransform, mouse.position.ReadValue(),
                    view.canvas != null ? view.canvas.worldCamera : null);

            if (!mouse.leftButton.isPressed && !mouse.rightButton.isPressed)
                _dragStartedOnMap = false;
        }

        // Right mouse drag or right stick.
        private void ReadRotate(float dt, Mouse mouse)
        {
            Vector2 rotation = _rotate.ReadValue<Vector2>();
            if (rotation == Vector2.zero) return;

            if (_rotate.activeControl?.device is Mouse)
            {
                if (!_dragStartedOnMap || !mouse.rightButton.isPressed || mouse.leftButton.isPressed) return;

                float mouseX = invertMouseX ? -rotation.x : rotation.x;
                float mouseY = invertMouseY ? -rotation.y : rotation.y;
                _tYaw -= mouseX * mouseRotateSpeed;
                _tPitch -= mouseY * mouseRotateSpeed;
            }
            else
            {
                float y = invertY ? -rotation.y : rotation.y;
                _tYaw -= rotation.x * stickRotateSpeed * dt;
                _tPitch -= y * stickRotateSpeed * dt;
            }
        }

        // Left mouse drag or left stick: moves the orbit center on the ground plane (X and Z).
        private void ReadPan(float dt, Mouse mouse)
        {
            Vector2 pan = _pan.ReadValue<Vector2>();
            if (pan == Vector2.zero) return;

            Vector3 right = Flatten(_cam.transform.right, Vector3.right);
            Vector3 forward = Flatten(_cam.transform.forward, Vector3.forward);

            if (_pan.activeControl?.device is Mouse)
            {
                if (!_dragStartedOnMap || !mouse.leftButton.isPressed || mouse.rightButton.isPressed) return;

                // World units under one screen pixel at the focus, so the map follows the cursor.
                float screenHeight = Mathf.Max(1f,
                    view.rectTransform.rect.height * (view.canvas != null ? view.canvas.scaleFactor : 1f));
                float visibleHeight = _cam.orthographic
                    ? 2f * _cam.orthographicSize
                    : 2f * _distance * Mathf.Tan(_cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                float perPixel = visibleHeight / screenHeight;

                // Seen from an angle, a vertical drag covers more ground than a horizontal one.
                float tilt = Mathf.Max(Mathf.Sin(_pitch * Mathf.Deg2Rad), 0.3f);
                float sign = invertMousePan ? 1f : -1f;

                _tFocus += sign * (right * pan.x + forward * (pan.y / tilt)) * perPixel;
            }
            else
            {
                _tFocus += (right * pan.x + forward * pan.y) * stickPanSpeed * _distance * dt;
            }
        }

        private static Vector3 Flatten(Vector3 direction, Vector3 fallback)
        {
            direction.y = 0f;
            return direction.sqrMagnitude < 0.0001f ? fallback : direction.normalized;
        }

        private Vector3 ClampToBounds(Vector3 focus)
        {
            if (!_hasBounds) return focus;

            focus.x = Mathf.Clamp(focus.x, _bounds.min.x - panMargin, _bounds.max.x + panMargin);
            focus.z = Mathf.Clamp(focus.z, _bounds.min.z - panMargin, _bounds.max.z + panMargin);
            return focus;
        }

        // The area the Player is in. Without one (e.g. in the dungeon), the model's own pivot.
        private Vector3 GetAreaFocus()
        {
            Vector3 center = _root.Pivot.position;

            string areaID = SocialAreaRender.CurrentAreaID;
            if (!string.IsNullOrEmpty(areaID) && _root.Areas.TryGetValue(areaID, out GameObject area)
                && area != null && TryGetBounds(area, out Bounds bounds))
            {
                center.x = bounds.center.x;
                center.z = bounds.center.z;
            }

            return center;
        }

        private void ComputeBounds()
        {
            _hasBounds = false;

            foreach (GameObject area in _root.Areas.Values)
            {
                if (area == null || !TryGetBounds(area, out Bounds areaBounds)) continue;

                if (_hasBounds) _bounds.Encapsulate(areaBounds);
                else _bounds = areaBounds;
                _hasBounds = true;
            }
        }

        private static bool TryGetBounds(GameObject root, out Bounds bounds)
        {
            bounds = default;
            bool found = false;

            foreach (Renderer areaRenderer in root.GetComponentsInChildren<Renderer>())
            {
                if (!found) bounds = areaRenderer.bounds;
                else bounds.Encapsulate(areaRenderer.bounds);
                found = true;
            }

            return found;
        }

        private void ApplyCamera()
        {
            Quaternion rotation = Quaternion.Euler(_pitch, _yaw, 0f);
            _cam.transform.SetPositionAndRotation(_focus + rotation * (Vector3.back * _distance), rotation);
        }

        #endregion

        #region Markers

        private void BuildMarkers()
        {
            ClearMarkers();
            if (markerPrefab == null || markerLayer == null) return;

            // Placed by hand in the map scene.
            foreach (MapMarker marker in _root.Markers)
                if (marker != null) AddMarker(marker.transform.position, marker.Type);

            // NPCs and shops, from their routines and the quests. Evaluated now: the map only shows while paused.
            if (!_root.HasWorldMapping)
            {
                Debug.LogWarning("[MapViewer] Assign 'World Origin' in the MapSceneRoot to show NPC and shop waypoints.", this);
                return;
            }

            foreach (MapWaypointResolver.Waypoint waypoint in MapWaypointResolver.Resolve(logWaypoints))
                AddMarker(_root.WorldToMap(waypoint.worldPosition), waypoint.type);
        }

        private void AddMarker(Vector3 position, MAP_MARKER_TYPE type)
        {
            MapMarkerView markerView = Instantiate(markerPrefab, markerLayer, false);
            markerView.Rect.anchorMin = markerView.Rect.anchorMax = new Vector2(0.5f, 0.5f);
            Sprite icon = GetIcon(type);
            if (icon == null)
                Debug.LogWarning($"[MapViewer] No icon for marker type '{type}' in Marker Types: its markers are invisible.", this);

            markerView.Bind(icon);
            if (logWaypoints) Debug.Log($"[MapViewer] Marker {type} at map {position}.", this);

            _markers.Add((position, markerView));
        }

        private void ClearMarkers()
        {
            foreach ((Vector3 _, MapMarkerView markerView) in _markers)
                if (markerView != null) Destroy(markerView.gameObject);
            _markers.Clear();
        }

        // Projects each 3D marker onto the RawImage.
        private void UpdateMarkers()
        {
            Vector2 size = markerLayer.rect.size;
            foreach ((Vector3 world, MapMarkerView markerView) in _markers)
            {
                Vector3 viewport = _cam.WorldToViewportPoint(world);

                bool visible = viewport.z > 0f
                               && viewport.x >= 0f && viewport.x <= 1f
                               && viewport.y >= 0f && viewport.y <= 1f;
                if (markerView.gameObject.activeSelf != visible)
                    markerView.gameObject.SetActive(visible);
                if (!visible) continue;

                markerView.Rect.anchoredPosition =
                    new Vector2((viewport.x - 0.5f) * size.x, (viewport.y - 0.5f) * size.y);
            }
        }

        #endregion

        #region Current area

        private void HandleAreaChanged(string areaID) => SetupHighlight();

        private void SetupHighlight()
        {
            ClearHighlight();

            string areaID = SocialAreaRender.CurrentAreaID;
            if (string.IsNullOrEmpty(areaID)) return; // e.g. in the dungeon

            if (!_root.Areas.TryGetValue(areaID, out GameObject area) || area == null)
            {
                Debug.LogWarning($"[MapViewer] The map has no area for areaID '{areaID}'.", this);
                return;
            }

            _block ??= new MaterialPropertyBlock();

            foreach (Renderer areaRenderer in area.GetComponentsInChildren<Renderer>())
            {
                Material material = areaRenderer.sharedMaterial;
                if (material == null) continue;

                // Each area keeps its own look: the pulse multiplies what its material already has.
                var target = new HighlightTarget
                {
                    renderer = areaRenderer,
                    hasEmission = _emissionId != 0 && material.HasProperty(_emissionId),
                    hasColor = _colorId != 0 && material.HasProperty(_colorId)
                };
                if (target.hasEmission) target.emission = material.GetFloat(_emissionId);
                if (target.hasColor) target.color = material.GetColor(_colorId);

                _highlighted.Add(target);
            }

            if (_highlighted.Count > 0 && !_highlighted.Exists(t => t.hasEmission || t.hasColor))
                Debug.LogWarning($"[MapViewer] The material of '{area.name}' has neither '{emissionProperty}' " +
                                 $"nor '{colorProperty}'. Check the property names.", this);
        }

        // 0 = dimmest, 1 = brightest.
        private float EvaluatePulse()
        {
            float cycle = Time.unscaledTime / pulsePeriod;

            if (pulseStyle == MAP_PULSE_STYLE.Blink)
                return Mathf.Repeat(cycle, 1f) < blinkOnShare ? 1f : 0f;

            // Starts dim, rises to the peak at half the cycle and comes back.
            return 0.5f - 0.5f * Mathf.Cos(cycle * Mathf.PI * 2f);
        }

        private void UpdateHighlight()
        {
            if (_highlighted.Count == 0) return;

            float pulse = EvaluatePulse();
            float emissionScale = Mathf.Lerp(emissionRange.x, emissionRange.y, pulse);
            float colorScale = Mathf.Lerp(colorRange.x, colorRange.y, pulse);

            foreach (HighlightTarget target in _highlighted)
            {
                if (target.renderer == null) continue;

                _block.Clear();
                if (target.hasEmission) _block.SetFloat(_emissionId, target.emission * emissionScale);
                if (target.hasColor)
                    _block.SetColor(_colorId, new Color(
                        target.color.r * colorScale, target.color.g * colorScale, target.color.b * colorScale,
                        target.color.a));

                target.renderer.SetPropertyBlock(_block);
            }
        }

        private void ClearHighlight()
        {
            foreach (HighlightTarget target in _highlighted)
                if (target.renderer != null) target.renderer.SetPropertyBlock(null);

            _highlighted.Clear();
        }

        #endregion
    }
}