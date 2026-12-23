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
        internal GraphToolbarController(BaseGraphWindow window) => this.window = window;

        private VisualElement breadcrumbContainer;
        private Label breadcrumbPath;
        private Image breadcrumbIcon;
        private string lastName, lastSubtitle, lastIcon;
        internal string GraphName => window.UnityGraphAsset && !string.IsNullOrWhiteSpace(window.UnityGraphAsset.name)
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
            var logo = BlueprintArt.ActionButton("AtomMenu", null, "Atom Graph", ShowGraphMenu, 124, "Atom Graph · 图操作、视图设置和操作说明");
            logo.Insert(0, BlueprintArt.Glyph("atom", 19, "#8ec8ff"));
            window.ToolbarLeft.Add(logo);
            window.ToolbarLeft.Add(Separator());
            breadcrumbContainer = new VisualElement { name = "Breadcrumbs" };
            breadcrumbBackButton = new ToolbarButton(() => window.TryGoBackFromSubgraph()) { text = "上一级" };
            breadcrumbContainer.Add(breadcrumbBackButton);
            breadcrumbPath = new Label { name = "GraphPath", enableRichText = false };
            breadcrumbPath.RegisterCallback<ClickEvent>(_ => { if (window.UnityGraphAsset) EditorGUIUtility.PingObject(window.UnityGraphAsset); });
            breadcrumbContainer.Add(breadcrumbPath);
            breadcrumbIcon = new Image { name = "GraphIcon" };
            breadcrumbContainer.Insert(0, breadcrumbIcon);
            EditorApplication.projectChanged += RefreshBreadcrumbs;
            window.ToolbarLeft.Add(breadcrumbContainer);
            window.ToolbarLeft.Add(Separator());
            undoButton = HistoryButton(false);
            redoButton = HistoryButton(true);
            window.ToolbarLeft.Add(Separator());
            traceButton = BlueprintArt.ActionButton("TraceGraph", "path", "追线", window.SelectionTools.ToggleTrace, 65);
            window.ToolbarLeft.Add(traceButton);

            libraryButton = BlueprintArt.ActionButton("LibraryToggle", "graph", "节点库", window.Panels.ToggleLibrary, 77, "节点库 · 搜索节点，双击或回车添加");
            window.ToolbarRight.Add(libraryButton);
            if (GraphCapabilities.AllowsVariables(window.GraphProcessor))
            {
                blackboardButton = BlueprintArt.ActionButton("BlackboardToggle", "number", "黑板", window.Panels.ToggleBlackboard, 65, "黑板 · 管理图变量");
                window.ToolbarRight.Add(blackboardButton);
            }
            outlineButton = BlueprintArt.ActionButton("OutlineToggle", "layers", "节点大纲", () => window.Panels.ToggleOutline(!window.Panels.OutlineVisible), 89);
            window.ToolbarRight.Add(outlineButton);
            togInspector = new ToolbarButton(window.Panels.ToggleInspector) { name = "InspectToggle", tooltip = "查看和修改选择项" };
            togInspector.AddToClassList("bp-button");
            togInspector.Add(BlueprintArt.Glyph("panel", 16, "#91c9ff"));
            togInspector.Add(new Label("检查器"));
            window.ToolbarRight.Add(togInspector);
            window.ToolbarRight.Add(BlueprintArt.ActionButton("FocusGraph", "full", "专注", window.Panels.ToggleFocus, 65));
            window.rootVisualElement.RegisterCallback<GeometryChangedEvent>(AdaptBlueprint);
            if (window.rootVisualElement.layout.width > 0) UpdateBreakpoints(window.rootVisualElement.layout.width);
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
            window.rootVisualElement.EnableInClassList("bp-narrow", width <= 1050);
            window.rootVisualElement.EnableInClassList("bp-slim-toolbar", width <= 920);
            var logo = window.ToolbarLeft.Q<Button>("AtomMenu");
            if (logo != null)
            {
                logo.style.width = width <= 920 ? 34 : 124;
                logo.Q<Label>().style.display = width <= 920 ? DisplayStyle.None : DisplayStyle.Flex;
            }
            window.rootVisualElement.EnableInClassList("bp-compact", width <= 850);
            window.rootVisualElement.EnableInClassList("bp-small", width <= 600);
            window.rootVisualElement.EnableInClassList("bp-tight-toolbar", width <= 360);
        }
        private void ShowGraphMenu() => BuildGraphMenu().ShowAsContext();

        private GenericMenu BuildGraphMenu()
        {
            var menu = new GenericMenu();
            void Item(string text, Action action, bool active = false) => menu.AddItem(new GUIContent(text), active, () => action());
            Item("保存  Ctrl+S", window.SaveChanges);
            Item("另存为…  Ctrl+Shift+S", window.SaveAs);
            Item("重新加载", window.Reload);
            if (window.GraphAsset != null) Item("差异", window.Preview.CompareAsset);
            Item("布局", () => window.Preview.PreviewEdit("全图布局", new GraphEdit { op = "layout" }));
            menu.AddSeparator("");
            Item("添加节点", window.GraphView.OpenNodeMenu);
            Item("节点库", window.Panels.ToggleLibrary, window.Panels.LibraryVisible);
            if (GraphCapabilities.AllowsVariables(window.GraphProcessor)) Item("黑板", window.Panels.ToggleBlackboard, window.Panels.BlackboardVisible && !window.Panels.LeftOutline);
            Item("小地图", () => GraphProcessorEditorSettings.MiniMapActive.Value = !GraphProcessorEditorSettings.MiniMapActive.Value, window.GraphView.MiniMapActive);
            Item("吸附", () => GraphProcessorEditorSettings.GridSnapActive.Value = !GraphProcessorEditorSettings.GridSnapActive.Value, GraphProcessorEditorSettings.GridSnapActive.Value);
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
            undoButton.SetEnabled(window.Context.Session.CanUndo);
            redoButton.SetEnabled(window.Context.Session.CanRedo);
            undoButton.tooltip = "撤销 (Ctrl+Z)  " + window.Context.Session.UndoDescription;
            redoButton.tooltip = "重做 (Ctrl+Y)  " + window.Context.Session.RedoDescription;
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
            var icon = string.IsNullOrWhiteSpace(lastIcon) ? (window.GraphProcessor as IBlueprintDocument)?.TabIcon : lastIcon.Trim();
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
            breadcrumbBackButton.style.display = window.ParentWindow ? DisplayStyle.Flex : DisplayStyle.None;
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
