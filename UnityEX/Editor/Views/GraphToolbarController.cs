#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    internal sealed class GraphToolbarController : IDisposable
    {
        private readonly BaseGraphWindow window;
        private readonly GraphEditorOptions options;
        internal GraphToolbarController(BaseGraphWindow window, GraphEditorOptions options)
        {
            this.window = window;
            this.options = options;
        }

        private VisualElement breadcrumbContainer;
        private Label breadcrumbPath;
        private Image breadcrumbIcon;
        private string lastName, lastSubtitle, lastIcon;
        internal string GraphName => !string.IsNullOrWhiteSpace(options.Title) ? options.Title : window.UnityGraphAsset && !string.IsNullOrWhiteSpace(window.UnityGraphAsset.name)
            ? window.UnityGraphAsset.name : window.GraphProcessor.ModelType.Name;
        private GraphDiagnosticsController diagnostics;
        private ToolbarButton breadcrumbBackButton;

        private ToolbarButton togInspector;
        private Button libraryButton, blackboardButton;

        private ToolbarButton undoButton, redoButton;

        private VisualElement status;
        private Label counts;
        private IVisualElementScheduledItem statusUpdate;
        private int lastNodes = -1, lastEdges = -1, lastZoom = -1;

        private Button traceButton, outlineButton;

        internal void SetInspectorActive(bool active) => togInspector?.EnableInClassList("gp-active", active);
        internal void SetWorkspaceActive(bool library, bool blackboard)
        {
            libraryButton?.EnableInClassList("gp-active", library);
            blackboardButton?.EnableInClassList("gp-active", blackboard);
        }
        internal void SetOutlineActive(bool active) => outlineButton?.EnableInClassList("gp-active", active);
        internal void SetTraceActive(bool active) => traceButton?.EnableInClassList("gp-active", active);

        private ToolbarButton HistoryButton(bool redo)
        {
            var button = new ToolbarButton(() => window.NavigateHistory(redo)) { name = redo ? "Redo" : "Undo" };
            button.AddToClassList("bp-button");
            button.Add(BlueprintArt.Glyph(redo ? "redo" : "undo"));
            window.ToolbarLeft.Add(button);
            return button;
        }

        internal void BuildToolBar()
        {
            var logo = BlueprintArt.ActionButton("AtomMenu", null, null, ShowGraphMenu, 34,
                window.IsReadOnlyProjection ? "Atom Graph · 只读视图" : "Atom Graph · 图操作和视图设置");
            if (window.IsReadOnlyProjection && window.Inspector == null) logo.SetEnabled(false);
            logo.Add(BlueprintArt.Glyph("atom", 19, "#8ec8ff"));
            window.ToolbarLeft.Add(logo);
            window.ToolbarLeft.Add(Separator());
            breadcrumbContainer = new VisualElement { name = "Breadcrumbs" };
            if (!window.IsReadOnlyProjection)
            {
                breadcrumbBackButton = new ToolbarButton(() => window.TryGoBackFromSubgraph()) { text = "上一级" };
                breadcrumbContainer.Add(breadcrumbBackButton);
            }
            breadcrumbPath = new Label { name = "GraphPath", enableRichText = false };
            breadcrumbPath.RegisterCallback<ClickEvent>(_ => { if (window.UnityGraphAsset) EditorGUIUtility.PingObject(window.UnityGraphAsset); });
            breadcrumbContainer.Add(breadcrumbPath);
            breadcrumbIcon = new Image { name = "GraphIcon" };
            breadcrumbContainer.Insert(0, breadcrumbIcon);
            EditorApplication.projectChanged += RefreshBreadcrumbs;
            window.ToolbarLeft.Add(breadcrumbContainer);
            window.rootVisualElement.RegisterCallback<GeometryChangedEvent>(AdaptBlueprint);
            UpdateBreakpoints(window.rootVisualElement.layout.width);
            if (window.IsReadOnlyProjection)
            {
                AddInspectorToggle();
                return;
            }
            window.ToolbarLeft.Add(Separator());
            undoButton = HistoryButton(false);
            redoButton = HistoryButton(true);
            window.ToolbarLeft.Add(Separator());
            traceButton = BlueprintArt.ActionButton("TraceGraph", "path", "追线", window.SelectionTools.ToggleTrace, 65);
            window.ToolbarLeft.Add(traceButton);

            if (window.Library != null)
            {
                libraryButton = BlueprintArt.ActionButton("LibraryToggle", "graph", "节点库", window.Panels.ToggleLibrary, 77, "节点库 · 搜索节点，双击或回车添加");
                window.ToolbarRight.Add(libraryButton);
            }
            if (!window.IsProjection && GraphCapabilities.AllowsVariables(window.GraphProcessor))
            {
                blackboardButton = BlueprintArt.ActionButton("BlackboardToggle", "number", "黑板", window.Panels.ToggleBlackboard, 65, "黑板 · 管理图变量");
                window.ToolbarRight.Add(blackboardButton);
            }
            AddOutlineToggle();
            AddInspectorToggle();
        }

        internal void AddOutlineToggle()
        {
            if (!window.HasOutline) return;
            outlineButton = BlueprintArt.ActionButton("OutlineToggle", "layers", "节点大纲", window.Panels.ToggleOutlineTab, 89);
            window.ToolbarRight.Add(outlineButton);
        }

        internal void AddInspectorToggle()
        {
            if (window.Inspector == null) return;
            togInspector = new ToolbarButton(window.Panels.ToggleInspector) { name = "InspectToggle", tooltip = window.IsReadOnlyProjection ? "显示或隐藏只读检查器" : "查看和修改选择项" };
            togInspector.AddToClassList("bp-button");
            togInspector.Add(BlueprintArt.Glyph("panel", 16, "#91c9ff"));
            togInspector.Add(new Label("检查器"));
            window.ToolbarRight.Add(togInspector);
        }

        internal static VisualElement Separator()
        {
            var s = new VisualElement();
            s.AddToClassList("bp-separator");
            return s;
        }

        private void AdaptBlueprint(GeometryChangedEvent e)
        {
            UpdateBreakpoints(e.newRect.width);
        }
        private void UpdateBreakpoints(float width)
        {
            var projection = window.IsProjection || window.IsReadOnlyProjection;
            window.rootVisualElement.EnableInClassList("gp-projection-toolbar", projection);
            window.rootVisualElement.EnableInClassList("gp-icon-actions", projection && !window.IsReadOnlyProjection && width <= 1250);
            window.rootVisualElement.EnableInClassList("bp-narrow", width <= 1050);
            window.rootVisualElement.EnableInClassList("bp-compact", width <= 850);
            window.rootVisualElement.EnableInClassList("bp-small", width <= 600);
            window.rootVisualElement.EnableInClassList("bp-tight-toolbar", width <= 360);
        }
        private void ShowGraphMenu() => BuildGraphMenu().ShowAsContext();

        private GenericMenu BuildGraphMenu()
        {
            var menu = new GenericMenu();
            void Item(string text, Action action, bool active = false) => menu.AddItem(new GUIContent(text), active, () => action());
            if (window.IsReadOnlyProjection)
            {
                if (window.Inspector != null) Item("检查器", window.Panels.ToggleInspector, window.Panels.InspectorOpen);
                return menu;
            }
            Item("保存  Ctrl+S", window.SaveChanges);
            if (!window.IsProjection)
            {
                Item("另存为…  Ctrl+Shift+S", window.SaveAs);
                Item("重新加载", window.Reload);
                if (window.GraphAsset != null) Item("差异", window.Preview.CompareAsset);
            }
            menu.AddSeparator("");
            if (window.CanCreateNode) Item("添加节点", window.GraphView.OpenNodeMenu);
            if (window.Inspector != null) Item("检查器", window.Panels.ToggleInspector, window.Panels.InspectorOpen);
            if (window.Library != null) Item("节点库", window.Panels.ToggleLibrary, window.Panels.LibraryOpen);
            if (window.HasOutline) Item("节点大纲", window.Panels.ToggleOutlineTab, window.Panels.OutlineOpen);
            if (!window.IsProjection && GraphCapabilities.AllowsVariables(window.GraphProcessor)) Item("黑板", window.Panels.ToggleBlackboard, window.Panels.BlackboardOpen);
            Item("小地图", () => GraphProcessorEditorSettings.MiniMapActive.Value = !GraphProcessorEditorSettings.MiniMapActive.Value, window.GraphView.MiniMapActive);
            Item("吸附", () => GraphProcessorEditorSettings.GridSnapActive.Value = !GraphProcessorEditorSettings.GridSnapActive.Value, GraphProcessorEditorSettings.GridSnapActive.Value);
            if (window.IsProjection)
            {
                window.Extensions?.AppendMenu(menu);
                return menu;
            }
            menu.AddSeparator("");
            Item("诊断/检查当前图", () => diagnostics.Show(false));
            Item("诊断/选中节点的依赖", () => diagnostics.Show(true));
            Item("诊断/检查项目图资产", GraphAssetDiagnosticsWindow.ScanProject);
            window.Extensions?.AppendMenu(menu);
            Item("图标库", GraphIconPicker.OpenLibrary);
            Item("操作说明", window.Panels.ShowGraphHelp);
            return menu;
        }

        internal void BuildStatusBar()
        {
            status = window.rootVisualElement.Q("GraphStatus");
            diagnostics = new GraphDiagnosticsController(window, status);
            counts = new Label();
            status.Add(counts);
            RefreshStatus();
            statusUpdate = status.schedule.Execute(RefreshStatus).Every(300);
        }

        internal void RefreshStatus()
        {
            if (window.Context == null) return;
            var presentation = window.GraphAsset as IGraphAssetPresentation;
            if (lastName != GraphName || lastSubtitle != presentation?.Subtitle || lastIcon != presentation?.IconOverride)
                RefreshBreadcrumbs();
            if (undoButton != null && window.IsProjection)
            {
                // 业务资产由 Unity Undo 管理，投影图会话没有对应的历史记录。
                undoButton.tooltip = "撤销 Unity 编辑 (Ctrl+Z)";
                redoButton.tooltip = "重做 Unity 编辑 (Ctrl+Y)";
            }
            else if (undoButton != null)
            {
                undoButton.SetEnabled(window.Context.Session.CanUndo);
                redoButton.SetEnabled(window.Context.Session.CanRedo);
                undoButton.tooltip = "撤销 (Ctrl+Z)  " + window.Context.Session.UndoDescription;
                redoButton.tooltip = "重做 (Ctrl+Y)  " + window.Context.Session.RedoDescription;
            }
            var graph = window.GraphProcessor;
            var zoom = Mathf.RoundToInt((window.GraphView.panel == null ? graph.Zoom : window.Panels.CanvasScale) * 100);
            if (graph.Nodes.Count != lastNodes || graph.Connections.Count != lastEdges || zoom != lastZoom)
            {
                lastNodes = graph.Nodes.Count;
                lastEdges = graph.Connections.Count;
                lastZoom = zoom;
                counts.text = $"{lastNodes} 节点　·　{lastEdges} 连线";
                window.Panels.UpdateZoom(lastZoom);
            }
            diagnostics?.RefreshIfNeeded();
            window.Extensions?.Refresh();
        }

        internal void RefreshBreadcrumbs()
        {
            if (breadcrumbPath == null || window.GraphProcessor == null) return;
            var asset = window.UnityGraphAsset;
            var assetPath = asset ? AssetDatabase.GetAssetPath(asset) : string.Empty;
            var presentation = window.GraphAsset as IGraphAssetPresentation;
            lastName = GraphName;
            lastSubtitle = presentation?.Subtitle;
            lastIcon = presentation?.IconOverride;
            var icon = !string.IsNullOrWhiteSpace(options.Icon) ? options.Icon : string.IsNullOrWhiteSpace(lastIcon) ? (window.GraphProcessor as IBlueprintDocument)?.TabIcon : lastIcon.Trim();
            BlueprintArt.Icon(breadcrumbIcon, icon ?? "graph", 16, "#a2abb9");

            // 子图优先保留导航链。独立资产显示所在目录，悬停可查看完整路径。
            var path = lastName;
            if (window.UnityGraphOwner && window.UnityGraphOwner != asset) path = window.UnityGraphOwner.name + "  /  " + path;
            else if (!window.ParentWindow && !string.IsNullOrEmpty(assetPath))
            {
                var folder = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(assetPath));
                if (!string.IsNullOrEmpty(folder)) path = folder + "  /  " + path;
            }
            for (var ancestor = window.ParentWindow; ancestor; ancestor = ancestor.ParentWindow)
                if (ancestor.UnityGraphAsset) path = ancestor.UnityGraphAsset.name + "  /  " + path;
            if (!string.IsNullOrWhiteSpace(lastSubtitle)) path += "  ·  " + lastSubtitle.Trim();
            breadcrumbPath.text = path + (window.hasUnsavedChanges ? " •" : string.Empty);
            breadcrumbPath.tooltip = string.IsNullOrEmpty(assetPath) ? path : assetPath;
            if (window.titleContent.text != lastName)
                window.titleContent = new GUIContent(lastName, window.titleContent.image);
            var help = window.rootVisualElement.Q<Label>("GraphHelpTitle");
            if (help != null) help.text = lastName + " · 交互说明";
            if (breadcrumbBackButton != null) breadcrumbBackButton.style.display = window.ParentWindow ? DisplayStyle.Flex : DisplayStyle.None;
        }

        public void Dispose()
        {
            EditorApplication.projectChanged -= RefreshBreadcrumbs;
            window.rootVisualElement.UnregisterCallback<GeometryChangedEvent>(AdaptBlueprint);
            statusUpdate?.Pause();
            status?.Clear();
            diagnostics?.Dispose();
        }
    }
}
#endif
