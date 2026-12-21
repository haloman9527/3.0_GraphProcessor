#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    public abstract partial class BaseGraphWindow
    {
        private const string WorkspaceWidth = "Atom.GraphProcessor.Workspace.Width";
        private VisualElement workspace;
        private Button variablesTab, libraryTab, inspectorTab, outlineTab;
        private VisualElement leftTabs, rightTabs, inspectorPage;
        private const string InspectorWidth = "Atom.GraphProcessor.Inspector.Width";
        private const string OutlineDock = "Atom.GraphProcessor.Outline.Dock";
        private TextField variableSearch;
        private ScrollView variableList;
        private Label variableStats;
        private string selectedVariable;
        private bool onlyUnused;
        private readonly HashSet<string> foldedScopes = new HashSet<string>();
        private IVisualElementScheduledItem refreshVariables;

        private static Button PanelTab(string id, string icon, string title, Action select)
        {
            var tab = new Button(select) { name = id, tooltip = title };
            tab.AddToClassList("gp-page-tab");
            tab.Add(BlueprintArt.Glyph(icon, 15, "#91c9ff"));
            tab.Add(new Label(title) { pickingMode = PickingMode.Ignore });
            return tab;
        }

        private VisualElement BuildTabStrip(VisualElement host, bool right, Action collapse)
        {
            host.AddToClassList("gp-sidebar");
            var tabs = new VisualElement { name = right ? "InspectorTabs" : "WorkspaceTabs" };
            tabs.AddToClassList("gp-tabs");
            host.Add(tabs);
            var close = new Button(collapse) { name = right ? "CloseInspector" : "CloseWorkspace", tooltip = "收起侧栏" };
            close.AddToClassList("gp-collapse");
            close.Add(BlueprintArt.Glyph("close"));
            tabs.Add(close);
            host.RegisterCallback<GeometryChangedEvent>(e => host.EnableInClassList("gp-tight", e.newRect.width < 245));
            return tabs;
        }

        private void AddSidebarGrip(VisualElement host, bool right)
        {
            var key = right ? InspectorWidth : WorkspaceWidth;
            var min = right ? 264 : 224;
            if (EditorPrefs.HasKey(key)) host.style.width = Mathf.Clamp(EditorPrefs.GetFloat(key), min, 440);
            var grip = new VisualElement { name = right ? "InspectorGrip" : "WorkspaceGrip", tooltip = "拖动调整宽度，双击恢复默认宽度" };
            grip.AddToClassList("gp-sidebar-grip");
            host.Add(grip);
            float start = 0, initial = 0;
            grip.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                e.StopPropagation();
                if (e.clickCount == 2)
                {
                    host.style.width = StyleKeyword.Null;
                    EditorPrefs.DeleteKey(key);
                    return;
                }
                start = e.position.x;
                initial = host.layout.width;
                grip.CapturePointer(e.pointerId);
            });
            grip.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (grip.HasPointerCapture(e.pointerId))
                    host.style.width = Mathf.Clamp(initial + (e.position.x - start) * (right ? -1 : 1), min, 440);
            });
            grip.RegisterCallback<PointerUpEvent>(e =>
            {
                if (!grip.HasPointerCapture(e.pointerId)) return;
                grip.ReleasePointer(e.pointerId);
                if (host.style.width.keyword == StyleKeyword.Undefined) EditorPrefs.SetFloat(key, host.style.width.value.value);
            });
        }

        private void BuildWorkspace()
        {
            workspace = new VisualElement { name = "GraphWorkspace" };
            GraphViewContainer.parent.Insert(0, workspace);
            leftTabs = BuildTabStrip(workspace, false, () =>
            {
                if (outlineSide < 0) outlineActive = false;
                if (showBlackboard) ToggleBlackboard();
                else GraphProcessorEditorSettings.ItemLibraryActive.Value = false;
                UpdatePanels();
            });
            variablesTab = PanelTab("VariablesTab", "number", "黑板", () =>
            {
                if (!showBlackboard) ToggleBlackboard();
                else SelectBaseTab(-1);
            });
            libraryTab = PanelTab("LibraryTab", "layers", "节点库", () =>
            {
                SelectBaseTab(-1);
                GraphProcessorEditorSettings.ItemLibraryActive.Value = true;
            });
            leftTabs.Insert(0, variablesTab);
            leftTabs.Insert(1, libraryTab);
            itemLibraryBody = new VisualElement { name = "ItemLibraryBody" };
            workspace.Add(itemLibraryBody);
            blackboardFoldout = new VisualElement { name = "Blackboard" };
            workspace.Add(blackboardFoldout);
            AddSidebarGrip(workspace, false);
            BuildVariables();
            context.Session.Changed += OnWorkspaceChange;
            GraphView.RegisterCallback<DragUpdatedEvent>(DragVariable, TrickleDown.TrickleDown);
            GraphView.RegisterCallback<DragPerformEvent>(DropVariable, TrickleDown.TrickleDown);
        }

        private void SelectBaseTab(int side)
        {
            if (outlineSide != side || !outlineActive) return;
            outlineActive = false;
            UpdatePanels();
        }

        private void ShowInspectorPage()
        {
            SelectBaseTab(1);
            if (!GraphProcessorEditorSettings.InspectorActive.Value) GraphProcessorEditorSettings.InspectorActive.Value = true;
            else RefreshInspectorPanel();
        }

        private void UpdateWorkspace(bool library)
        {
            if (workspace == null) return;
            bool left = outlineActive && outlineSide < 0;
            bool right = outlineActive && outlineSide > 0;
            bool inspect = GraphProcessorEditorSettings.InspectorActive.Value;
            void Show(VisualElement el, bool visible) => el.style.display = !focused && visible ? DisplayStyle.Flex : DisplayStyle.None;
            Show(workspace, left || library || showBlackboard);
            Show(InspectorView, right || inspect);
            Show(blackboardFoldout, !left && showBlackboard);
            Show(itemLibraryBody, !left && library);
            Show(inspectorPage, !right && inspect);
            variablesTab.EnableInClassList("current", !left && showBlackboard);
            libraryTab.EnableInClassList("current", !left && library);
            inspectorTab.EnableInClassList("current", !right && inspect);
            togInspector.EnableInClassList("gp-active", !focused && !right && inspect);
            if (outline == null) return;
            Show(outline, outlineActive);
            outlineButton.EnableInClassList("gp-active", !focused && outlineActive);
            outlineTab.EnableInClassList("current", outlineActive);
        }

        private void DisposeWorkspace()
        {
            if (workspace == null) return;
            if (context != null) context.Session.Changed -= OnWorkspaceChange;
            GraphView?.UnregisterCallback<DragUpdatedEvent>(DragVariable, TrickleDown.TrickleDown);
            GraphView?.UnregisterCallback<DragPerformEvent>(DropVariable, TrickleDown.TrickleDown);
            refreshVariables?.Pause();
            refreshVariables = null;
            DisposeLibrary();
            workspace.RemoveFromHierarchy();
            workspace = null;
            selectedVariable = null;
            variableList = null;
            onlyUnused = false;
        }

        private void OnWorkspaceChange(GraphChangeSet change)
        {
            if (!showBlackboard) return;
            if (change.Action == GraphEditAction.Preview || change.Action == GraphEditAction.Cancel)
            {
                // 拖动时仅更新两个值框，保留正在捕获指针的手柄。
                if (selectedVariable != null && FindVariable(selectedVariable) is GraphVariable item)
                {
                    Sync(variableList.Q("Inline-" + selectedVariable));
                    Sync(inspectorBody.Q("VariableDefault"));
                    void Sync(VisualElement field)
                    {
                        if (field?.userData as string != item.id) return;
                        if (field is FloatField number && item.Value is float f) number.SetValueWithoutNotify(f);
                        if (field is IntegerField integer && item.Value is int i) integer.SetValueWithoutNotify(i);
                    }
                }
                return;
            }
            if (refreshVariables != null) return;
            // 等输入事件和事务全部结束，避免编辑中的控件被移除。
            refreshVariables = workspace.schedule.Execute(() =>
            {
                refreshVariables = null;
                RefreshBlackboardList();
                if (selectedVariable != null) RefreshInspectorPanel();
            });
        }

        private void BuildVariables()
        {
            var bar = new VisualElement { name = "VariableTools" };
            blackboardFoldout.Add(bar);
            variableSearch = new TextField { name = "VariableSearch", tooltip = "按名称、分类、类型或说明搜索" };
            variableSearch.textEdition.placeholder = "搜索变量…";
            variableSearch.RegisterValueChangedCallback(_ => RefreshBlackboardList());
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
            variableList = new ScrollView { name = "VariableList", horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            blackboardFoldout.Add(variableList);
            variableStats = new Label { name = "VariableStats" };
            blackboardFoldout.Add(variableStats);
            RefreshBlackboardList();
        }

        private GraphVariable FindVariable(string id) => GraphVariables.Find(GraphProcessor, id);
        private IEnumerable<BaseNodeProcessor> VariableUsers(string id) => GraphProcessor.Nodes.Values
            .Where(n => n.Model is GraphVariableNode link && link.variableId == id);
        private static string ScopeLabel(VariableScope scope) => scope == VariableScope.Input ? "输入参数" : scope == VariableScope.Output ? "输出参数" : "局部变量";

        private void RefreshBlackboardList()
        {
            if (variableList == null || GraphProcessor == null) return;
            variableList.Clear();
            var query = variableSearch.value?.Trim() ?? "";
            bool Match(string value) => value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
            var counts = GraphProcessor.Model.nodes.OfType<GraphVariableNode>().Where(n => n.variableId != null)
                .GroupBy(n => n.variableId).ToDictionary(g => g.Key, g => g.Count());
            var variables = GraphProcessor.Model.variables.Where(x => x?.id != null).ToList();
            var unused = variables.Count(x => !counts.ContainsKey(x.id));
            int visible = 0;
            foreach (var scope in new[] { VariableScope.Input, VariableScope.Local, VariableScope.Output })
            {
                var rows = variables.Where(x => x.scope == scope && (!onlyUnused || !counts.ContainsKey(x.id)) &&
                    Match($"{x.name} {x.category} {x.kind} {x.description} {ScopeLabel(x.scope)}")).OrderBy(x => x.category).ThenBy(x => x.name).ToList();
                if (rows.Count == 0) continue;
                visible += rows.Count;
                if (!ScopeHeader(ScopeLabel(scope), rows.Count)) continue;
                foreach (var group in rows.GroupBy(x => x.category))
                {
                    if (!string.IsNullOrWhiteSpace(group.Key))
                    {
                        var label = new Label(group.Key);
                        label.AddToClassList("var-category");
                        variableList.Add(label);
                    }
                    foreach (var x in group) variableList.Add(VariableRow(x, counts.TryGetValue(x.id, out var count) ? count : 0));
                }
            }
            if (visible == 0)
            {
                var hint = new Label(variables.Count == 0 ? "暂无图变量\n点击右上角 + 新建，或右键输入端口提升为变量。" : "没有符合条件的变量") { name = "VariableHint" };
                variableList.Add(hint);
            }
            var runtime = GraphProcessor.Blackboard.Blackboard.EnumerateValues().Where(p => Match(p.Key)).OrderBy(p => p.Key).ToList();
            if (!onlyUnused && ScopeHeader("运行时", runtime.Count)) DrawRuntime(runtime);
            variableStats.text = $"{variables.Count} 个图变量    ·    {unused} 个未引用";
        }

        private bool ScopeHeader(string title, int count)
        {
            var open = !foldedScopes.Contains(title) || !string.IsNullOrWhiteSpace(variableSearch.value);
            var header = new Button(() =>
            {
                if (!foldedScopes.Remove(title)) foldedScopes.Add(title);
                RefreshBlackboardList();
            });
            header.AddToClassList("var-scope");
            header.Add(new Label((open ? "▾   " : "▸   ") + title));
            header.Add(Spacer());
            header.Add(new Label(count.ToString()));
            variableList.Add(header);
            return open;
        }

        private void DrawRuntime(IEnumerable<KeyValuePair<string, object>> values)
        {
            var info = new Label("只在当前会话有效，不写入图资产");
            info.AddToClassList("var-category");
            variableList.Add(info);
            var board = GraphProcessor.Blackboard;
            foreach (var pair in values)
            {
                var row = new VisualElement();
                row.AddToClassList("var-row");
                var key = new Label(pair.Key) { tooltip = pair.Key };
                key.AddToClassList("var-name");
                row.Add(key);
                var field = new TextField { isDelayed = true, value = pair.Value?.ToString() ?? "" };
                field.SetEnabled(pair.Value == null || pair.Value is string || pair.Value.GetType().IsPrimitive);
                field.RegisterValueChangedCallback(e =>
                {
                    try { board.Set(pair.Key, pair.Value == null ? e.newValue : Convert.ChangeType(e.newValue, pair.Value.GetType())); }
                    catch (Exception ex) { field.SetValueWithoutNotify(e.previousValue); ShowNotification(new GUIContent(ex.Message)); }
                });
                row.Add(field);
                row.Add(new Button(() => { board.Remove(pair.Key); RefreshBlackboardList(); }) { text = "×", tooltip = "移除临时值" });
                variableList.Add(row);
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
                if (string.IsNullOrEmpty(key) || board.TryGet(key, out object _)) { ShowNotification(new GUIContent("请输入未使用的临时键")); return; }
                board.Set(key, valueField.value ?? "");
                RefreshBlackboardList();
            }) { text = "+", tooltip = "添加临时值" });
            variableList.Add(inputs);
        }
    }
}
#endif
