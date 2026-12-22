#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    internal sealed partial class GraphVariableController : IDisposable
    {
        private readonly BaseGraphWindow window;
        internal GraphVariableController(BaseGraphWindow window) => this.window = window;

        private VisualElement inspectorBody => window.Panels.InspectorBody;
        private Label inspectorHint => window.Panels.InspectorHint;
        private VisualElement blackboardFoldout => window.Panels.BlackboardBody;
        private bool showBlackboard => window.Panels.BlackboardVisible;
        internal bool HasSelection => selectedVariable != null;

        private TextField variableSearch;
        private BlackboardController blackboard;
        private ScrollView variableList => blackboard?.View;
        private Label variableStats;
        private string selectedVariable;
        private bool onlyUnused;
        private readonly HashSet<string> foldedScopes = new HashSet<string>();
        private IVisualElementScheduledItem refreshVariables;

        internal void Build()
        {
            BuildVariables();
            window.Context.Session.Changed += OnWorkspaceChange;
            window.GraphView.RegisterCallback<DragUpdatedEvent>(DragVariable, TrickleDown.TrickleDown);
            window.GraphView.RegisterCallback<DragPerformEvent>(DropVariable, TrickleDown.TrickleDown);
        }

        public void Dispose()
        {
            if (window.Context != null) window.Context.Session.Changed -= OnWorkspaceChange;
            window.GraphView?.UnregisterCallback<DragUpdatedEvent>(DragVariable, TrickleDown.TrickleDown);
            window.GraphView?.UnregisterCallback<DragPerformEvent>(DropVariable, TrickleDown.TrickleDown);
            refreshVariables?.Pause();
            refreshVariables = null;
            selectedVariable = null;
            blackboard?.Dispose();
            blackboard = null;
            onlyUnused = false;
        }

        private void OnWorkspaceChange(GraphChangeSet change)
        {
            if (!showBlackboard || !change.FullRefresh && !change.NodesChanged && change.Variables.Count == 0) return;
            if (change.Action == GraphEditAction.Preview || !blackboard.NeedsRefresh())
            {
                // 拖动时仅更新两个值框，保留正在捕获指针的手柄。
                if (selectedVariable != null && FindVariable(selectedVariable) is GraphVariable item)
                {
                    Sync(variableList.Q("Inline-" + selectedVariable));
                    Sync(inspectorBody.Q("VariableDefault"));
                    void Sync(VisualElement field) => SyncVariableValue(field, item);
                }
                if (change.Action != GraphEditAction.Preview) blackboard.SyncMounted(SyncVariableValue);
                return;
            }
            if (refreshVariables != null) return;
            // 等输入事件和事务全部结束，避免编辑中的控件被移除。
            refreshVariables = blackboardFoldout.schedule.Execute(() =>
            {
                refreshVariables = null;
                if (!showBlackboard || window.Context.Session.IsEditing) return;
                RefreshBlackboardList();
                if (selectedVariable != null) window.RefreshInspectorPanel();
            });
        }

        private void BuildVariables()
        {
            var bar = new VisualElement { name = "VariableTools" };
            blackboardFoldout.Add(bar);
            variableSearch = new TextField { name = "VariableSearch", tooltip = "按名称、分类、类型或说明搜索" };
            variableSearch.textEdition.placeholder = "搜索变量…";
            variableSearch.RegisterValueChangedCallback(_ =>
            {
                variableList.scrollOffset = Vector2.zero;
                RefreshBlackboardList();
            });
            bar.Add(variableSearch);
            var filter = new Button { name = "UnusedOnly", tooltip = "仅显示未引用的变量" };
            filter.Add(BlueprintArt.Glyph("path"));
            filter.clicked += () =>
            {
                onlyUnused = !onlyUnused;
                filter.EnableInClassList("current", onlyUnused);
                RefreshBlackboardList();
            };
            bar.Add(filter);
            var add = new Button(() =>
            {
                var menu = new GenericMenu();
                foreach (VariableKind kind in Enum.GetValues(typeof(VariableKind)))
                    menu.AddItem(new GUIContent(kind.ToString()), false, () => NewVariable(kind));
                menu.ShowAsContext();
            }) { name = "AddVariable", tooltip = "添加图变量" };
            add.Add(BlueprintArt.Glyph("plus", 17, "#91c9ff"));
            bar.Add(add);
            blackboard = new BlackboardController(window.GraphProcessor);
            blackboardFoldout.Add(variableList);
            variableStats = new Label { name = "VariableStats" };
            blackboardFoldout.Add(variableStats);
            RefreshBlackboardList();
        }

        internal GraphVariable FindVariable(string id) => GraphVariables.Find(window.GraphProcessor, id);
        private IEnumerable<BaseNodeProcessor> VariableUsers(string id) => window.GraphProcessor.Nodes.Values
            .Where(n => n.Model is GraphVariableNode link && link.variableId == id);
        internal static string ScopeLabel(VariableScope scope) => scope == VariableScope.Input ? "输入参数" : scope == VariableScope.Output ? "输出参数" : "局部变量";

        internal void RefreshBlackboardList()
        {
            if (variableList == null || window.GraphProcessor == null) return;
            if (!showBlackboard) return;
            blackboard.Footer.Clear();
            var query = variableSearch.value?.Trim() ?? "";
            bool Match(string value) => value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
            var counts = blackboard.BeginRefresh();
            var variables = window.GraphProcessor.Model.variables.Where(x => x?.id != null).ToList();
            var unused = variables.Count(x => !counts.ContainsKey(x.id));
            int visible = 0;
            foreach (var scope in new[] { VariableScope.Input, VariableScope.Local, VariableScope.Output })
            {
                var rows = variables.Where(x => x.scope == scope && (!onlyUnused || !counts.ContainsKey(x.id)) &&
                    (query.Length == 0 || Match($"{x.name} {x.category} {x.kind} {x.description} {ScopeLabel(x.scope)}"))).OrderBy(x => x.category).ThenBy(x => x.name).ToList();
                if (rows.Count == 0) continue;
                visible += rows.Count;
                if (!ScopeHeader(ScopeLabel(scope), rows.Count)) continue;
                foreach (var group in rows.GroupBy(x => x.category))
                {
                    if (!string.IsNullOrWhiteSpace(group.Key))
                    {
                        var title = group.Key;
                        blackboard.Add(() =>
                        {
                            var label = new Label(title) { tooltip = title, enableRichText = false };
                            label.AddToClassList("var-category");
                            label.style.height = 28;
                            label.style.overflow = Overflow.Hidden;
                            return label;
                        }, 28);
                    }
                    foreach (var x in group) blackboard.AddVariable(x, VariableRow);
                }
            }
            if (visible == 0)
            {
                var hint = new Label(variables.Count == 0 ? "暂无图变量\n点击右上角 + 新建，或右键输入端口提升为变量。" : "没有符合条件的变量") { name = "VariableHint" };
                blackboard.Add(() => hint, 70);
            }
            var runtime = window.GraphProcessor.Blackboard.Blackboard.EnumerateValues().Where(p => Match(p.Key)).OrderBy(p => p.Key).ToList();
            if (!onlyUnused && ScopeHeader("运行时", runtime.Count)) DrawRuntime(runtime);
            blackboard.EndRefresh();
            variableStats.text = $"{variables.Count} 个图变量    ·    {unused} 个未引用";
        }

        private bool ScopeHeader(string title, int count)
        {
            var open = !foldedScopes.Contains(title) || !string.IsNullOrWhiteSpace(variableSearch.value);
            blackboard.Add(() => CreateHeader(title, count, open), 30);
            return open;
        }

        private Button CreateHeader(string title, int count, bool open)
        {
            var header = new Button(() =>
            {
                if (!foldedScopes.Remove(title)) foldedScopes.Add(title);
                RefreshBlackboardList();
            });
            header.AddToClassList("var-scope");
            header.Add(new Label((open ? "▾   " : "▸   ") + title));
            header.Add(BlueprintArt.Spacer());
            header.Add(new Label(count.ToString()));
            return header;
        }

        private void DrawRuntime(IEnumerable<KeyValuePair<string, object>> values)
        {
            var info = new Label("只在当前会话有效，不写入图资产");
            info.AddToClassList("var-category");
            blackboard.Add(() => info, 30);
            var board = window.GraphProcessor.Blackboard;
            foreach (var entry in values) blackboard.Add(() => RuntimeRow(entry.Key));
            VisualElement RuntimeRow(string id)
            {
                board.TryGet(id, out object current);
                var row = new VisualElement();
                row.AddToClassList("var-row");
                var key = new Label(id) { tooltip = id };
                key.AddToClassList("var-name");
                row.Add(key);
                var field = new TextField { isDelayed = true, value = current?.ToString() ?? "" };
                field.SetEnabled(current == null || current is string || current.GetType().IsPrimitive);
                field.RegisterValueChangedCallback(e =>
                {
                    try { board.Set(id, current == null ? e.newValue : Convert.ChangeType(e.newValue, current.GetType())); }
                    catch (Exception ex) { field.SetValueWithoutNotify(e.previousValue); window.ShowNotification(new GUIContent(ex.Message)); }
                });
                row.Add(field);
                row.Add(new Button(() => { board.Remove(id); RefreshBlackboardList(); }) { text = "×", tooltip = "移除临时值" });
                return row;
            }
            var inputs = new VisualElement();
            inputs.AddToClassList("var-row");
            var keyField = new TextField { name = "RuntimeKey" };
            keyField.textEdition.placeholder = "临时键";
            var valueField = new TextField { name = "RuntimeValue" };
            valueField.textEdition.placeholder = "字符串";
            inputs.Add(keyField);
            inputs.Add(valueField);
            inputs.Add(new Button(() =>
            {
                string key = keyField.value?.Trim();
                if (string.IsNullOrEmpty(key) || board.TryGet(key, out object _)) { window.ShowNotification(new GUIContent("请输入未使用的临时键")); return; }
                board.Set(key, valueField.value ?? "");
                RefreshBlackboardList();
            }) { text = "+", tooltip = "添加临时值" });
            blackboard.Footer.Add(inputs);
        }
    }
}
#endif
