using System;
using System.Collections.Generic;
using System.Linq;
using Core.ChallengesSystem;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>Lists every ChallengeSO in the project, with a check for common setup mistakes.</summary>
public class ChallengeListWindow : EditorWindow
{
    private class Row
    {
        public ChallengeSO Challenge;
        public int Id;
        public string Asset;
        public string Scope;
        public string Condition;
        public int Target;
        public string Rewards;
        public bool InCatalog;
        public bool HasCondition;
    }

    private readonly List<Row> _rows = new();
    private readonly List<Row> _visible = new();
    private HashSet<int> _duplicates = new();
    private string _search = "";

    private MultiColumnListView _list;
    private HelpBox _warning;
    private Label _status;
    private ToolbarButton _completeButton;

    [MenuItem("Tools/Hunters Fracture/Challenges")]
    private static void Open() => GetWindow<ChallengeListWindow>("Challenges").minSize = new Vector2(620, 250);

    private void OnEnable() => Undo.undoRedoPerformed += RefreshAfterUndo;

    private void OnDisable() => Undo.undoRedoPerformed -= RefreshAfterUndo;

    private void CreateGUI()
    {
        var toolbar = new Toolbar();

        var search = new ToolbarSearchField { style = { flexGrow = 1, flexShrink = 1 } };
        search.RegisterValueChangedCallback(e => { _search = e.newValue; ApplyFilter(); });
        toolbar.Add(search);

        _completeButton = new ToolbarButton(CompleteSelected)
            { text = "Complete selected", tooltip = "Play Mode only. Grants the rewards and saves." };
        toolbar.Add(_completeButton);
        toolbar.Add(new ToolbarButton(Scan) { text = "Refresh" });
        rootVisualElement.Add(toolbar);

        _warning = new HelpBox("", HelpBoxMessageType.Warning);
        rootVisualElement.Add(_warning);

        _list = new MultiColumnListView
        {
            itemsSource = _visible,
            fixedItemHeight = 22,
            sortingMode = ColumnSortingMode.Custom,
            selectionType = SelectionType.Single,
            showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly,
            style = { flexGrow = 1 }
        };
        AddColumn("id", "ID", 60, false, r => r.Id.ToString());
        AddColumn("asset", "Asset", 150, true, r => r.Asset);
        AddColumn("scope", "Scope", 70, false, r => r.Scope);
        AddColumn("condition", "Condition", 190, true, r => r.Condition);
        AddColumn("target", "Target", 55, false, r => r.HasCondition ? r.Target.ToString() : "-");
        AddColumn("rewards", "Rewards", 150, true, r => r.Rewards);
        AddHiddenColumn();
        AddColumn("catalog", "Catalog", 60, false, r => r.InCatalog ? "yes" : "NO");
        AddColumn("progress", "Progress", 80, false, ProgressText);

        _list.columnSortingChanged += ApplyFilter;
        _list.itemsChosen += items =>
        {
            if (items.FirstOrDefault() is not Row row) return;
            Selection.activeObject = row.Challenge;
            EditorGUIUtility.PingObject(row.Challenge);
        };
        rootVisualElement.Add(_list);

        _status = new Label { style = { marginLeft = 6, marginTop = 2, marginBottom = 2, opacity = 0.7f } };
        rootVisualElement.Add(_status);

        // Progress only exists in Play Mode: keep it fresh without any event wiring.
        rootVisualElement.schedule.Execute(() =>
        {
            _completeButton.SetEnabled(Application.isPlaying && ChallengeManager.Instance != null);
            if (Application.isPlaying) _list.RefreshItems();
        }).Every(500);

        Scan();
    }

    private void OnProjectChange() { if (_list != null) Scan(); }

    private void RefreshAfterUndo()
    {
        if (_list != null) _list.RefreshItems();
    }

    private static string ProgressText(Row row)
    {
        ChallengeManager manager = ChallengeManager.Instance;
        if (!Application.isPlaying || manager == null || !row.HasCondition) return "-";
        if (manager.IsCompleted(row.Challenge.challengeID)) return "done";

        (int current, int target) = manager.GetProgress(row.Challenge);
        return $"{current}/{target}";
    }

    private void AddColumn(string name, string title, float width, bool stretch, Func<Row, string> text)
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
                label.tooltip = AssetDatabase.GetAssetPath(row.Challenge);

                bool problem = (name == "id" && _duplicates.Contains(row.Id))
                               || (name == "catalog" && !row.InCatalog)
                               || (name == "condition" && !row.HasCondition);
                label.style.color = problem
                    ? new StyleColor(new Color(1f, 0.75f, 0.2f))
                    : new StyleColor(StyleKeyword.Null);
            }
        });
    }

    private void AddHiddenColumn()
    {
        _list.columns.Add(new Column
        {
            name = "hidden",
            title = "Hidden",
            width = 55,
            makeCell = () =>
            {
                var toggle = new Toggle();
                toggle.RegisterValueChangedCallback(evt =>
                {
                    if (toggle.userData is not Row row || row.Challenge.hidden == evt.newValue) return;

                    Undo.RecordObject(row.Challenge, "Change Challenge Hidden");
                    row.Challenge.hidden = evt.newValue;
                    EditorUtility.SetDirty(row.Challenge);
                });
                return toggle;
            },
            bindCell = (element, i) =>
            {
                var toggle = (Toggle)element;
                Row row = _visible[i];
                toggle.userData = row;
                toggle.SetValueWithoutNotify(row.Challenge.hidden);
                toggle.tooltip = AssetDatabase.GetAssetPath(row.Challenge);
            }
        });
    }

    private void Scan()
    {
        _rows.Clear();

        // Catalog membership comes from every ChallengeCatalog asset in the project.
        var inCatalog = new HashSet<ChallengeSO>();
        foreach (string guid in AssetDatabase.FindAssets("t:ChallengeCatalog"))
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ChallengeCatalog>(AssetDatabase.GUIDToAssetPath(guid));
            if (catalog == null) continue;
            foreach (ChallengeSO challenge in catalog.Challenges)
                if (challenge != null) inCatalog.Add(challenge);
        }

        foreach (string guid in AssetDatabase.FindAssets("t:ChallengeSO"))
        {
            var challenge = AssetDatabase.LoadAssetAtPath<ChallengeSO>(AssetDatabase.GUIDToAssetPath(guid));
            if (challenge == null) continue;

            ChallengeConditionSO condition = challenge.condition;
            _rows.Add(new Row
            {
                Challenge = challenge,
                Id = challenge.challengeID,
                Asset = challenge.name,
                Scope = challenge.scope.ToString(),
                HasCondition = condition != null,
                Condition = condition == null
                    ? "(none)"
                    : $"{condition.GetType().Name.Replace("ConditionSO", "")} · {condition.name}",
                Target = condition != null ? condition.Target : 0,
                Rewards = challenge.rewards == null
                    ? string.Empty
                    : string.Join(", ", challenge.rewards.Where(r => r != null).Select(r => r.name)),
                InCatalog = inCatalog.Contains(challenge)
            });
        }

        _duplicates = _rows.GroupBy(r => r.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();

        var problems = new List<string>();
        if (_duplicates.Count > 0) problems.Add("Duplicated IDs: " + string.Join(", ", _duplicates.OrderBy(id => id)));
        int noCondition = _rows.Count(r => !r.HasCondition);
        if (noCondition > 0) problems.Add($"{noCondition} without a condition.");
        int notListed = _rows.Count(r => !r.InCatalog);
        if (notListed > 0) problems.Add($"{notListed} not in any catalog.");

        _warning.text = string.Join("\n", problems);
        _warning.style.display = problems.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        _visible.Clear();
        _visible.AddRange(_rows.Where(r =>
            $"{r.Id} {r.Asset} {r.Condition} {r.Rewards}".IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0));

        _visible.Sort((a, b) =>
        {
            foreach (SortColumnDescription sort in _list.sortedColumns)
            {
                int result = sort.columnName switch
                {
                    "asset" => string.Compare(a.Asset, b.Asset, StringComparison.OrdinalIgnoreCase),
                    "scope" => string.Compare(a.Scope, b.Scope, StringComparison.Ordinal),
                    "condition" => string.Compare(a.Condition, b.Condition, StringComparison.OrdinalIgnoreCase),
                    "target" => a.Target.CompareTo(b.Target),
                    "catalog" => a.InCatalog.CompareTo(b.InCatalog),
                    _ => a.Id.CompareTo(b.Id)
                };
                if (result != 0) return sort.direction == SortDirection.Ascending ? result : -result;
            }
            return a.Id.CompareTo(b.Id);
        });

        _list.RefreshItems();
        _status.text = $"{_visible.Count} of {_rows.Count} challenges · Double-click to select the asset";
    }

    private void CompleteSelected()
    {
        if (_list.selectedItem is not Row row || !Application.isPlaying) return;
        ChallengeManager.Instance?.ForceComplete(row.Challenge.challengeID);
        _list.RefreshItems();
    }
}