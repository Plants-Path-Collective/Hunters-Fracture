using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

/// <summary>Grid of every project scene. Double click a tile to open it.</summary>
public class SceneSwitcherWindow : EditorWindow
{
    private const float TileWidth = 96f;
    private const float IconSize = 48f;

    private string _search = "";
    private ScrollView _scroll;

    [MenuItem("Tools/Hunters Fracture/Scene Switcher %#o")]
    private static void Open() => GetWindow<SceneSwitcherWindow>("Scenes").minSize = new Vector2(240, 200);

    private void CreateGUI()
    {
        var toolbar = new Toolbar();
        var search = new ToolbarSearchField { style = { flexGrow = 1, flexShrink = 1 } };
        search.RegisterValueChangedCallback(e => { _search = e.newValue; Refresh(); });
        toolbar.Add(search);
        rootVisualElement.Add(toolbar);

        _scroll = new ScrollView(ScrollViewMode.Vertical) { style = { flexGrow = 1 } };
        rootVisualElement.Add(_scroll);

        Refresh();
    }

    private void OnEnable()
    {
        EditorBuildSettings.sceneListChanged += Refresh;
        EditorSceneManager.activeSceneChangedInEditMode += OnActiveSceneChanged;
    }

    private void OnDisable()
    {
        EditorBuildSettings.sceneListChanged -= Refresh;
        EditorSceneManager.activeSceneChangedInEditMode -= OnActiveSceneChanged;
    }

    private void OnProjectChange() => Refresh();
    private void OnActiveSceneChanged(Scene previous, Scene next) => Refresh();

    private void Refresh()
    {
        if (_scroll == null) return;

        var scenes = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(path => Path.GetFileNameWithoutExtension(path)
                .IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0)
            .Select(path => (path, index: SceneUtility.GetBuildIndexByScenePath(path)))
            .ToList();

        _scroll.Clear();
        AddSection("In Build", scenes.Where(s => s.index >= 0).OrderBy(s => s.index).ToArray());
        AddSection("Not In Build", scenes.Where(s => s.index < 0)
            .OrderBy(s => Path.GetFileName(s.path)).ToArray());
    }

    private void AddSection(string title, (string path, int index)[] scenes)
    {
        if (scenes.Length == 0) return;

        _scroll.Add(new Label(title)
            { style = { unityFontStyleAndWeight = FontStyle.Bold, marginLeft = 6, marginTop = 8 } });

        var grid = new VisualElement { style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap } };
        foreach (var (path, index) in scenes) grid.Add(MakeTile(path, index));
        _scroll.Add(grid);
    }

    private VisualElement MakeTile(string path, int index)
    {
        bool active = SceneManager.GetActiveScene().path == path;
        Color idle = active ? new Color(0.24f, 0.49f, 0.9f, 0.35f) : Color.clear;
        Color hover = active ? new Color(0.24f, 0.49f, 0.9f, 0.5f) : new Color(0.5f, 0.5f, 0.5f, 0.2f);

        var tile = new VisualElement
        {
            tooltip = index >= 0 ? $"{path}\nBuild index: {index}" : path,
            style =
            {
                width = TileWidth, alignItems = Align.Center,
                marginLeft = 4, marginTop = 4,
                paddingTop = 6, paddingBottom = 6, paddingLeft = 2, paddingRight = 2,
                borderTopLeftRadius = 6, borderTopRightRadius = 6,
                borderBottomLeftRadius = 6, borderBottomRightRadius = 6,
                backgroundColor = idle
            }
        };

        // Unity's own scene asset icon.
        tile.Add(new Image
        {
            image = EditorGUIUtility.IconContent("SceneAsset Icon").image,
            scaleMode = ScaleMode.ScaleToFit,
            style = { width = IconSize, height = IconSize }
        });

        tile.Add(new Label(Path.GetFileNameWithoutExtension(path))
        {
            style =
            {
                alignSelf = Align.Stretch, whiteSpace = WhiteSpace.Normal,
                unityTextAlign = TextAnchor.UpperCenter, marginTop = 4
            }
        });

        if (index >= 0)
            tile.Add(new Label($"#{index}") { style = { fontSize = 10, opacity = 0.55f } });

        tile.RegisterCallback<PointerEnterEvent>(_ => tile.style.backgroundColor = hover);
        tile.RegisterCallback<PointerLeaveEvent>(_ => tile.style.backgroundColor = idle);
        tile.RegisterCallback<ClickEvent>(e => { if (e.clickCount == 2) OpenScene(path); });

        tile.AddManipulator(new ContextualMenuManipulator(evt =>
        {
            evt.menu.AppendAction("Open", _ => OpenScene(path));
            evt.menu.AppendAction("Show in Project", _ =>
                EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<SceneAsset>(path)));
            evt.menu.AppendAction("Copy Path", _ => EditorGUIUtility.systemCopyBuffer = path);
        }));
        return tile;
    }

    private void OpenScene(string path)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            ShowNotification(new GUIContent("Exit Play Mode first"));
            return;
        }

        // Deferred: opening a scene rebuilds the grid that is still handling the click.
        EditorApplication.delayCall += () =>
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(path);
        };
    }
}