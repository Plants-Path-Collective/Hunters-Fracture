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
        [Tooltip("Hides markers on the far side of the model, as seen from the camera.")]
        [SerializeField] private bool hideFarSide = true;
        [SerializeField] private float farSideMargin = 0f;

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
        [Space(5)]
        [Tooltip("Gamepad right stick vertical axis.")]
        [SerializeField] private bool invertGamepadY;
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

        /// <summary>Marker types that appear on the loaded map, in the order of the list above.</summary>
        public List<MarkerTypeInfo> GetLegend()
        {
            var legend = new List<MarkerTypeInfo>();
            if (_root == null) return legend;

            var present = new HashSet<MAP_MARKER_TYPE>();
            foreach (MapMarker marker in _root.Markers)
                if (marker != null) present.Add(marker.Type);

            foreach (MarkerTypeInfo info in markerTypes)
                if (info != null && present.Contains(info.type)) legend.Add(info);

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
        private bool _hasView;
        private float _yaw, _pitch, _distance;
        private float _tYaw, _tPitch, _tDistance;

        private InputAction _rotate;
        private InputAction _zoom;

        private readonly List<(MapMarker marker, MapMarkerView view)> _markers = new();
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
            _ready = true;
            Opened?.Invoke();
        }

        private void Close()
        {
            _ready = false;
            _rotate?.Disable();
            _zoom?.Disable();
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
            if (!_hasView)
            {
                _tYaw = _root.StartYaw;
                _tPitch = _root.StartPitch;
                _tDistance = _root.StartDistance;
                _hasView = true;
            }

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

            ApplyCamera();
            UpdateMarkers();
            UpdateHighlight();
        }

        private void ReadInput(float dt)
        {
            Vector2 rotation = _rotate.ReadValue<Vector2>();
            if (rotation != Vector2.zero)
            {
                float y = invertGamepadY ? -rotation.y : rotation.y;

                if (_rotate.activeControl?.device is Mouse mouse)
                {
                    // The mouse only rotates while dragging.
                    if (mouse.leftButton.isPressed || mouse.rightButton.isPressed)
                    {
                        float mouseX = invertMouseX ? -rotation.x : rotation.x;
                        float mouseY = invertMouseY ? -rotation.y : rotation.y;
                        _tYaw -= mouseX * mouseRotateSpeed;
                        _tPitch -= mouseY * mouseRotateSpeed;
                    }
                }
                else
                {
                    _tYaw -= rotation.x * stickRotateSpeed * dt;
                    _tPitch -= y * stickRotateSpeed * dt;
                }
            }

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
        }

        private void ApplyCamera()
        {
            Quaternion rotation = Quaternion.Euler(_pitch, _yaw, 0f);
            _cam.transform.SetPositionAndRotation(
                _root.Pivot.position + rotation * (Vector3.back * _distance), rotation);
        }

        #endregion

        #region Markers

        private void BuildMarkers()
        {
            ClearMarkers();
            if (markerPrefab == null || markerLayer == null) return;

            foreach (MapMarker marker in _root.Markers)
            {
                if (marker == null) continue;

                MapMarkerView markerView = Instantiate(markerPrefab, markerLayer, false);
                markerView.Rect.anchorMin = markerView.Rect.anchorMax = new Vector2(0.5f, 0.5f);

                markerView.Bind(GetIcon(marker.Type));
                _markers.Add((marker, markerView));
            }
        }

        private void ClearMarkers()
        {
            foreach ((MapMarker _, MapMarkerView markerView) in _markers)
                if (markerView != null) Destroy(markerView.gameObject);
            _markers.Clear();
        }

        // Projects each 3D marker onto the RawImage.
        private void UpdateMarkers()
        {
            Vector2 size = markerLayer.rect.size;
            Vector3 pivot = _root.Pivot.position;
            Vector3 forward = _cam.transform.forward;

            foreach ((MapMarker marker, MapMarkerView markerView) in _markers)
            {
                Vector3 world = marker.transform.position;
                Vector3 viewport = _cam.WorldToViewportPoint(world);

                bool visible = viewport.z > 0f
                               && viewport.x >= 0f && viewport.x <= 1f
                               && viewport.y >= 0f && viewport.y <= 1f;
                if (visible && hideFarSide)
                    visible = Vector3.Dot(world - pivot, forward) <= farSideMargin;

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