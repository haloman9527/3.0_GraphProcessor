#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Sirenix.OdinInspector.Editor;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    public abstract partial class BaseGraphWindow
    {
        private ToolbarButton mapToggle, boardToggle, undoButton, redoButton;
        private bool showBlackboard;
        private VisualElement problems, status;
        private Label counts;
        private IVisualElementScheduledItem statusUpdate;
        private int lastDiagnostics = -1;
        private int lastNodes = -1, lastEdges = -1, lastZoom = -1;
        private PropertyTree propertyTree;

        private void DispatchShortcut(KeyDownEvent evt)
        {
            if (context == null || evt.target is IMGUIContainer) return;
            if (previewPanel != null && evt.keyCode == KeyCode.Escape)
            {
                ClosePreview();
                evt.StopImmediatePropagation();
                return;
            }
            for (var field = evt.target as VisualElement; field != null; field = field.parent)
                if (field is TextElement || field.ClassListContains("unity-base-text-field")) return;
            if (evt.keyCode == KeyCode.Space && !evt.ctrlKey && !evt.commandKey && !evt.altKey)
            {
                GraphView.OpenNodeMenu();
                evt.StopImmediatePropagation();
                return;
            }
            if ((evt.ctrlKey || evt.commandKey) && evt.keyCode == KeyCode.D)
            {
                GraphView.DuplicateSelection();
                evt.StopImmediatePropagation();
                return;
            }
            OnKeyDownCallback(evt);
        }

        private void NavigateHistory(bool redo)
        {
            var result = redo ? context.Session.Redo() : context.Session.Undo();
            if (result.IsFailure && result.Issues.Count > 0)
                ShowNotification(new GUIContent(result.Issues[0].Message));
            RefreshBlackboardList();
            RefreshInspectorPanel();
            RefreshStatus();
        }

        private static ToolbarButton Tool(Toolbar toolbar, string label, string hint, Action action)
        {
            var button = new ToolbarButton(action) { text = label, tooltip = hint };
            toolbar.Add(button);
            return button;
        }

        protected virtual void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            rootVisualElement.UnregisterCallback<KeyDownEvent>(DispatchShortcut, TrickleDown.TrickleDown);
            DisposeProperties();
        }

        protected virtual void BuildToolBar()
        {
            Tool(ToolbarLeft, "+", "添加节点 (Space)", () => GraphView.OpenNodeMenu());
            Tool(ToolbarLeft, "保存", "保存当前图 (Ctrl+S)", Save);
            undoButton = Tool(ToolbarLeft, "撤销", "撤销 (Ctrl+Z)", () => NavigateHistory(false));
            redoButton = Tool(ToolbarLeft, "重做", "重做 (Ctrl+Y)", () => NavigateHistory(true));
            Tool(ToolbarLeft, "全图", "显示所有节点", () => GraphView.FrameAll());
            Tool(ToolbarLeft, "差异", "比较资产与当前画布的节点、注册参数、位置和连线", CompareAsset)
                .SetEnabled(GraphAsset != null);
            Tool(ToolbarLeft, "布局", "预览全图布局，右键可只排列选中节点", () => PreviewEdit("全图布局", new GraphEdit { op = "layout" }));
            breadcrumbContainer = new VisualElement { name = "Breadcrumbs" };
            breadcrumbBackButton = new ToolbarButton(() => TryGoBackFromSubgraph()) { text = "上一级" };
            breadcrumbContainer.Add(breadcrumbBackButton);
            breadcrumbPath = new Label { name = "GraphPath" };
            breadcrumbPath.RegisterCallback<ClickEvent>(_ => { if (unityGraphAsset) EditorGUIUtility.PingObject(unityGraphAsset); });
            breadcrumbContainer.Add(breadcrumbPath);
            ToolbarCenter.Add(breadcrumbContainer);

            togItemLibrary = Tool(ToolbarRight, "节点库", "搜索节点，双击或回车添加", () =>
            {
                showBlackboard = false;
                var setting = GraphProcessorEditorSettings.ItemLibraryActive;
                setting.Value = !setting.Value;
            });
            boardToggle = Tool(ToolbarRight, "黑板", "查看当前会话变量", ToggleBlackboard);
            togInspector = Tool(ToolbarRight, "检查器", "查看和修改选择项", ToggleInspector);
            mapToggle = Tool(ToolbarRight, "地图", "切换小地图", () => GraphProcessorEditorSettings.MiniMapActive.Value = !GraphProcessorEditorSettings.MiniMapActive.Value);
            togSnap = Tool(ToolbarRight, "吸附", "切换网格吸附", () => GraphProcessorEditorSettings.GridSnapActive.Value = !GraphProcessorEditorSettings.GridSnapActive.Value);
            GraphProcessorEditorSettings.InspectorActive.OnValueChanged += OnInspectorActiveChanged;
            GraphProcessorEditorSettings.ItemLibraryActive.OnValueChanged += OnItemLibraryActiveChanged;
        }

        private void BuildStatusBar()
        {
            status = rootVisualElement.Q("GraphStatus");
            diagnosticBadge = new Button(ToggleProblems) { name = "Diagnostics", tooltip = "查看加载诊断和数据校验结果" };
            counts = new Label();
            status.Add(diagnosticBadge);
            status.Add(counts);
            status.Add(new Button(Reload) { text = "重新加载" });
            problems = CreateOverlay("Issues", "图诊断", ToggleProblems);
            problems.style.display = DisplayStyle.None;
            RefreshStatus();
            statusUpdate = status.schedule.Execute(RefreshStatus).Every(300);
            if (GraphProcessor.HasUnresolvedIssues || GraphProcessor.ValidateModel().HasIssues) ToggleProblems();
        }

        private void RefreshStatus()
        {
            if (context == null) return;
            undoButton.SetEnabled(context.Session.CanUndo);
            redoButton.SetEnabled(context.Session.CanRedo);
            undoButton.tooltip = "撤销 (Ctrl+Z)  " + context.Session.UndoDescription;
            redoButton.tooltip = "重做 (Ctrl+Y)  " + context.Session.RedoDescription;
            var graph = GraphProcessor;
            var zoom = Mathf.RoundToInt(graph.Zoom * 100);
            if (graph.Nodes.Count != lastNodes || graph.Connections.Count != lastEdges || zoom != lastZoom)
            {
                lastNodes = graph.Nodes.Count;
                lastEdges = graph.Connections.Count;
                lastZoom = zoom;
                counts.text = $"{lastNodes} 节点     {lastEdges} 连线     {lastZoom}%";
            }
            if (lastDiagnostics != graph.Diagnostics.Count)
            {
                lastDiagnostics = graph.Diagnostics.Count;
                diagnosticBadge.text = (graph.HasUnresolvedIssues ? "禁止覆盖 · " : "") + $"诊断 {lastDiagnostics}";
                diagnosticBadge.EnableInClassList("gp-warning", lastDiagnostics > 0 || graph.HasUnresolvedIssues);
            }
        }

        private void ToggleProblems()
        {
            if (problems.style.display.value != DisplayStyle.None)
            {
                problems.style.display = DisplayStyle.None;
                return;
            }
            while (problems.childCount > 1) problems.RemoveAt(1);
            var list = new ScrollView();
            var issues = new HashSet<string>(GraphProcessor.Diagnostics);
            issues.UnionWith(GraphProcessor.ValidateModel().Messages);
            var reason = SaveBlockReason();
            if (reason != null) issues.Add(reason);
            foreach (var issue in issues)
                list.Add(new Label(issue) { style = { whiteSpace = WhiteSpace.Normal } });
            if (issues.Count == 0) list.Add(new Label("未发现图结构问题。"));
            problems.Add(list);
            problems.style.display = DisplayStyle.Flex;
            problems.BringToFront();
        }

        private void RefreshBreadcrumbs()
        {
            if (breadcrumbPath == null || GraphProcessor == null) return;
            var path = unityGraphAsset ? unityGraphAsset.name : GraphProcessor.ModelType.Name;
            if (unityGraphOwner) path = unityGraphOwner.name + "  /  " + path;
            for (var ancestor = parentWindow; ancestor; ancestor = ancestor.parentWindow)
                if (ancestor.UnityGraphAsset) path = ancestor.UnityGraphAsset.name + "  /  " + path;
            breadcrumbPath.text = path + (hasUnsavedChanges ? " *" : "");
            breadcrumbPath.tooltip = path;
            breadcrumbBackButton.style.display = parentWindow ? DisplayStyle.Flex : DisplayStyle.None;
        }

        protected VisualElement CreateOverlay(string id, string title, Action close)
        {
            return CreatePanel(id, title, close, GraphViewContainer, "gp-panel");
        }

        private static VisualElement CreatePanel(string id, string title, Action close, VisualElement parent, string styleClass)
        {
            var panel = new VisualElement { name = id };
            panel.AddToClassList(styleClass);
            var header = new VisualElement();
            header.AddToClassList("gp-head");
            header.Add(new Label(title));
            header.Add(new Button(close) { text = "×", tooltip = "收起" });
            panel.Add(header);
            parent.Add(panel);
            return panel;
        }

        private void BuildOverlayFrames()
        {
            inspectorView = CreatePanel("InspectorView", "检查器", ToggleInspector, GraphViewContainer.parent, "gp-inspector");
            inspectorHint = new Label { name = "InspectorHint" };
            InspectorView.Add(inspectorHint);
            inspectorBody = new ScrollView { name = "InspectorBody" };
            InspectorView.Add(inspectorBody);
            itemLibraryBody = CreateOverlay("ItemLibraryBody", "Graph Item Library · 节点库",
                () => GraphProcessorEditorSettings.ItemLibraryActive.Value = false);
        }

        private void ToggleInspector()
        {
            var setting = GraphProcessorEditorSettings.InspectorActive;
            setting.Value = !setting.Value;
        }

        private void ToggleBlackboard()
        {
            showBlackboard = !showBlackboard;
            if (showBlackboard) GraphProcessorEditorSettings.ItemLibraryActive.Value = false;
            RefreshBlackboardList();
            UpdatePanels();
        }

        private void OnInspectorActiveChanged(bool active)
        {
            UpdatePanels();
            if (active) RefreshInspectorPanel();
        }

        private void OnItemLibraryActiveChanged(bool active)
        {
            if (active) showBlackboard = false;
            UpdatePanels();
            RefreshItemLibraryPanel();
            if (active) itemLibrarySearch?.Focus();
        }

        private void UpdatePanels()
        {
            if (blackboardFoldout == null) return;
            var library = GraphProcessorEditorSettings.ItemLibraryActive.Value && !showBlackboard;
            var inspect = GraphProcessorEditorSettings.InspectorActive.Value;
            togItemLibrary.EnableInClassList("gp-active", library);
            togInspector.EnableInClassList("gp-active", inspect);
            boardToggle.EnableInClassList("gp-active", showBlackboard);
            blackboardFoldout.style.display = showBlackboard ? DisplayStyle.Flex : DisplayStyle.None;
            itemLibraryBody.style.display = library ? DisplayStyle.Flex : DisplayStyle.None;
            InspectorView.style.display = inspect ? DisplayStyle.Flex : DisplayStyle.None;
        }

        protected virtual void AddNodeProperties(BaseNodeView node, VisualElement container)
        {
            var model = node.ViewModel.Model;
            var entry = (GraphProcessor as IGraphProfile)?.Registry.Find(model.GetType());
            if (entry != null)
            {
                AddRegisteredFields(node, container, entry);
                return;
            }

            propertyTree = PropertyTree.Create(model);
            var tree = propertyTree;
            container.Add(new IMGUIContainer(() =>
            {
                if (tree != propertyTree) return;
                var before = InspectorChange.Capture(node.ViewModel);
                EditorGUI.BeginChangeCheck();
                tree.BeginDraw(false);
                foreach (var property in tree.EnumerateTree(false, true))
                    if (property.Path != nameof(BaseNode.id) && property.Path != nameof(BaseNode.position)) property.Draw();
                tree.EndDraw();
                if (EditorGUI.EndChangeCheck()) before?.Commit(context);
            }));
            AddPorts();
            void AddPorts()
            {
                foreach (var port in node.ViewModel.Ports.Values)
                {
                    var prefix = port.Direction.IsInput() ? "输入" : "输出";
                    container.Add(new Label($"{prefix}   {port.Name}   ·   {port.PortType.Name}   ({port.Connections.Count})"));
                }
            }
        }

        private void DisposeProperties()
        {
            if (context != null) context.Session.Changed -= RefreshRegistered;
            refreshFields = null;
            context?.ClearBindings();
            propertyTree?.Dispose();
            propertyTree = null;
        }

        private void ClearPanels()
        {
            ClosePreview();
            statusUpdate?.Pause();
            lastNodes = lastEdges = lastZoom = lastDiagnostics = -1;
            status?.Clear();
            problems?.RemoveFromHierarchy();
            InspectorView?.RemoveFromHierarchy();
            itemLibraryBody?.RemoveFromHierarchy();
            blackboardFoldout?.RemoveFromHierarchy();
            inspectorBody = null;
            inspectorView = null;
            itemLibraryBody = null;
            DisposeProperties();
        }
    }
}
#endif
