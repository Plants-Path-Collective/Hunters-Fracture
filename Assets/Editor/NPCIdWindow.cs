using System.Collections.Generic;
using System.Linq;
using Core.QuestsSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

/// <summary>Lists every ConversationTrigger in every project scene, sorted by NPC ID.</summary>
public class NPCIdWindow : EditorWindow
{
    private class Row
    {
        public int Id;
        public string Name;
        public string Type;
        public string ScenePath;
        public int[] Hierarchy; // sibling indices from the root, to find the object again
    }

    private readonly List<Row> _rows = new();
    private readonly List<Row> _visible = new();
    private HashSet<int> _duplicates = new();
    private string _search = "";
    private string _type = "All";

    private MultiColumnListView _list;
    private HelpBox _warning;
    private Label _status;

    [MenuItem("Tools/Hunters Fracture/NPC IDs")]
    private static void Open() => GetWindow<NPCIdWindow>("NPC IDs").minSize = new Vector2(480, 250);

    private void CreateGUI()
    {
        var toolbar = new Toolbar();

        var search = new ToolbarSearchField { style = { flexGrow = 1, flexShrink = 1 } };
        search.RegisterValueChangedCallback(e => { _search = e.newValue; ApplyFilter(); });
        toolbar.Add(search);

        var types = new DropdownField(new List<string> { "All", "NPC", "Quest Giver", "Shop" }, 0)
            { style = { width = 100 } };
        types.RegisterValueChangedCallback(e => { _type = e.newValue; ApplyFilter(); });
        toolbar.Add(types);

        toolbar.Add(new ToolbarButton(Scan) { text = "Refresh" });
        rootVisualElement.Add(toolbar);

        _warning = new HelpBox("", HelpBoxMessageType.Warning);
        rootVisualElement.Add(_warning);

        _list = new MultiColumnListView
        {
            itemsSource = _visible,
            fixedItemHeight = 22,
            sortingMode = ColumnSortingMode.Custom,
            showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly,
            style = { flexGrow = 1 }
        };
        AddColumn("id", "ID", 50, false, r => r.Id.ToString());
        AddColumn("name", "GameObject", 180, true, r => r.Name);
        AddColumn("type", "Type", 90, false, r => r.Type);
        AddColumn("scene", "Scene", 160, true, SceneName);

        _list.columnSortingChanged += ApplyFilter;
        _list.itemsChosen += items =>
        {
            if (items.FirstOrDefault() is Row row) EditorApplication.delayCall += () => GoTo(row);
        };
        rootVisualElement.Add(_list);

        _status = new Label { style = { marginLeft = 6, marginTop = 2, marginBottom = 2, opacity = 0.7f } };
        rootVisualElement.Add(_status);

        EditorApplication.delayCall += Scan;
    }

    private static string SceneName(Row row) => System.IO.Path.GetFileNameWithoutExtension(row.ScenePath);

    private void AddColumn(string name, string title, float width, bool stretch, System.Func<Row, string> text)
    {
        _list.columns.Add(new Column
        {
            name = name,
            title = title,
            width = width,
            stretchable = stretch,
            makeCell = () => new Label
                { style = { paddingLeft = 6, flexGrow = 1, unityTextAlign = TextAnchor.MiddleLeft } },
            bindCell = (element, i) =>
            {
                var label = (Label)element;
                Row row = _visible[i];
                label.text = text(row);
                label.tooltip = row.ScenePath;
                label.style.color = name == "id" && _duplicates.Contains(row.Id)
                    ? new StyleColor(new Color(1f, 0.75f, 0.2f))
                    : new StyleColor(StyleKeyword.Null);
            }
        });
    }

    private void ApplyFilter()
    {
        _visible.Clear();
        _visible.AddRange(_rows.Where(r =>
            (_type == "All" || r.Type == _type) &&
            $"{r.Id} {r.Name} {SceneName(r)}".IndexOf(_search, System.StringComparison.OrdinalIgnoreCase) >= 0));

        _visible.Sort((a, b) =>
        {
            foreach (SortColumnDescription sort in _list.sortedColumns)
            {
                int result = sort.columnName switch
                {
                    "name" => string.Compare(a.Name, b.Name, System.StringComparison.OrdinalIgnoreCase),
                    "type" => string.Compare(a.Type, b.Type, System.StringComparison.Ordinal),
                    "scene" => string.Compare(SceneName(a), SceneName(b), System.StringComparison.OrdinalIgnoreCase),
                    _ => a.Id.CompareTo(b.Id)
                };
                if (result != 0) return sort.direction == SortDirection.Ascending ? result : -result;
            }
            return a.Id.CompareTo(b.Id);
        });

        _list.RefreshItems();
        _status.text = $"{_visible.Count} of {_rows.Count} NPCs · Double-click to go to it";
    }

    private void Scan()
    {
        _rows.Clear();
        string[] paths = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" })
            .Select(AssetDatabase.GUIDToAssetPath).ToArray();

        try
        {
            for (int i = 0; i < paths.Length; i++)
            {
                EditorUtility.DisplayProgressBar("Scanning scenes", paths[i], (float)i / paths.Length);

                // Open scenes are read directly, so unsaved changes show up.
                Scene scene = SceneManager.GetSceneByPath(paths[i]);
                if (scene.isLoaded) { Collect(scene, paths[i]); continue; }

                // A preview scene loads the content without touching the current setup.
                Scene preview = EditorSceneManager.OpenPreviewScene(paths[i]);
                try { Collect(preview, paths[i]); }
                finally { EditorSceneManager.ClosePreviewScene(preview); }
            }
        }
        finally { EditorUtility.ClearProgressBar(); }

        _duplicates = _rows.GroupBy(r => r.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        _warning.text = "Duplicated IDs: " + string.Join(", ", _duplicates.OrderBy(id => id));
        _warning.style.display = _duplicates.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        ApplyFilter();
    }

    private void Collect(Scene scene, string path)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        foreach (ConversationTrigger npc in root.GetComponentsInChildren<ConversationTrigger>(true))
        {
            var hierarchy = new List<int>();
            for (Transform t = npc.transform; t != null; t = t.parent)
                hierarchy.Insert(0, t.GetSiblingIndex());

            _rows.Add(new Row
            {
                Id = npc.NpcID,
                Name = npc.name,
                Type = npc.CompareTag("ShopKeeper") ? "Shop"
                    : npc.GetComponent<NpcQuestGiver>() != null ? "Quest Giver" : "NPC",
                ScenePath = path,
                Hierarchy = hierarchy.ToArray()
            });
        }
    }

    private static void GoTo(Row row)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;

        Scene scene = SceneManager.GetSceneByPath(row.ScenePath);
        if (!scene.isLoaded)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            scene = EditorSceneManager.OpenScene(row.ScenePath);
        }

        GameObject[] roots = scene.GetRootGameObjects();
        if (row.Hierarchy[0] >= roots.Length) return;

        Transform target = roots[row.Hierarchy[0]].transform;
        for (int i = 1; i < row.Hierarchy.Length; i++)
        {
            if (row.Hierarchy[i] >= target.childCount) return; // hierarchy changed: refresh
            target = target.GetChild(row.Hierarchy[i]);
        }

        Selection.activeGameObject = target.gameObject;
        EditorGUIUtility.PingObject(target.gameObject);
    }
}