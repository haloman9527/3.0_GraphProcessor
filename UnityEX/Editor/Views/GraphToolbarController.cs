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
        private Button diagnosticBadge;
        private ToolbarButton breadcrumbBackButton;

        private ToolbarButton togSnap;
        private ToolbarButton togInspector;
        private Button libraryButton, blackboardButton;

        private ToolbarButton compareButton, mapToggle, undoButton, redoButton;

        private VisualElement problems, status;
        private Label counts;
        private IVisualElementScheduledItem statusUpdate;
        private int lastDiagnostics = -1;
        private int lastNodes = -1, lastEdges = -1, lastZoom = -1;

        private Button traceButton, outlineButton;

        internal void SetMapActive(bool active) => mapToggle?.EnableInClassList("gp-active", active);
        internal void SetSnapActive(bool active) => togSnap?.EnableInClassList("gp-active", active);
        internal void SetInspectorActive(bool active) => togInspector?.EnableInClassList("gp-active", active);
        internal void SetWorkspaceActive(bool library, bool blackboard)
        {
            libraryButton?.EnableInClassList("gp-active", library);
            blackboardButton?.EnableInClassList("gp-active", blackboard);
        }
        internal void SetOutlineActive(bool active) => outlineButton?.EnableInClassList("gp-active", active);
        internal void SetTraceActive(bool active) => traceButton?.EnableInClassList("gp-active", active);

        private static ToolbarButton Tool(Toolbar toolbar, string label, string hint, Action action)
        {
            var button = new ToolbarButton(action) { text = label, tooltip = hint };
            toolbar.Add(button);
            return button;
        }

        internal void BuildToolBar()
        {
            Tool(window.ToolbarLeft, "+", "添加节点", () => window.GraphView.OpenNodeMenu());
            Tool(window.ToolbarLeft, "保存", "保存当前图 (Ctrl+S)", window.SaveChanges);
            undoButton = Tool(window.ToolbarLeft, "撤销", "撤销 (Ctrl+Z)", () => window.NavigateHistory(false));
            redoButton = Tool(window.ToolbarLeft, "重做", "重做 (Ctrl+Y)", () => window.NavigateHistory(true));
            compareButton = Tool(window.ToolbarLeft, "差异", "比较资产与当前画布的节点、注册参数、位置和连线", window.Preview.CompareAsset);
            compareButton.SetEnabled(window.GraphAsset != null);
            Tool(window.ToolbarLeft, "布局", "预览全图布局，右键可只排列选中节点", () => window.Preview.PreviewEdit("全图布局", new GraphEdit { op = "layout" }));
            breadcrumbContainer = new VisualElement { name = "Breadcrumbs" };
            breadcrumbBackButton = new ToolbarButton(() => window.TryGoBackFromSubgraph()) { text = "上一级" };
            breadcrumbContainer.Add(breadcrumbBackButton);
            breadcrumbPath = new Label { name = "GraphPath", enableRichText = false };
            breadcrumbPath.RegisterCallback<ClickEvent>(_ => { if (window.UnityGraphAsset) EditorGUIUtility.PingObject(window.UnityGraphAsset); });
            breadcrumbContainer.Add(breadcrumbPath);
            breadcrumbIcon = new Image { name = "GraphIcon" };
            breadcrumbContainer.Insert(0, breadcrumbIcon);
            EditorApplication.projectChanged += RefreshBreadcrumbs;
            window.ToolbarCenter.Add(breadcrumbContainer);

            libraryButton = BlueprintArt.ActionButton("LibraryToggle", "graph", "节点库", window.Panels.ToggleLibrary, 77, "节点库 · 搜索节点，双击或回车添加");
            window.ToolbarRight.Add(libraryButton);
            if (GraphCapabilities.AllowsVariables(window.GraphProcessor))
            {
                blackboardButton = BlueprintArt.ActionButton("BlackboardToggle", "number", "黑板", window.Panels.ToggleBlackboard, 65, "黑板 · 管理图变量和运行时值");
                window.ToolbarRight.Add(blackboardButton);
            }
            outlineButton = BlueprintArt.ActionButton("OutlineToggle", "layers", "节点大纲", () => window.Panels.ToggleOutline(!window.Panels.OutlineVisible), 89);
            window.ToolbarRight.Add(outlineButton);
            togInspector = Tool(window.ToolbarRight, "检查器", "查看和修改选择项", window.Panels.ToggleInspector);
            mapToggle = Tool(window.ToolbarRight, "地图", "切换小地图", () => GraphProcessorEditorSettings.MiniMapActive.Value = !GraphProcessorEditorSettings.MiniMapActive.Value);
            togSnap = Tool(window.ToolbarRight, "吸附", "切换网格吸附", () => GraphProcessorEditorSettings.GridSnapActive.Value = !GraphProcessorEditorSettings.GridSnapActive.Value);
            BuildBlueprintToolbar();
        }

        internal static VisualElement Separator()
        {
            var s = new VisualElement();
            s.AddToClassList("bp-separator");
            return s;
        }

        private void BuildBlueprintToolbar()
        {
            // 保留已有扩展按钮和快捷键，内置低频命令集中到品牌菜单。
            foreach (var button in window.ToolbarLeft.Children().OfType<ToolbarButton>())
                button.style.display = DisplayStyle.None;
            foreach (var button in new[] { mapToggle, togSnap }) button.style.display = DisplayStyle.None;
            breadcrumbContainer.RemoveFromHierarchy();
            breadcrumbContainer.Insert(0, BlueprintArt.Glyph("graph", 16, "#a2abb9"));
            window.ToolbarLeft.Add(breadcrumbContainer);
            window.ToolbarLeft.Add(Separator());
            foreach (var button in new[] { undoButton, redoButton })
            {
                button.RemoveFromHierarchy();
                button.style.display = DisplayStyle.Flex;
                button.text = string.Empty;
                button.name = button == undoButton ? "Undo" : "Redo";
                button.AddToClassList("bp-button");
                button.Add(BlueprintArt.Glyph(button == undoButton ? "undo" : "redo"));
                window.ToolbarLeft.Add(button);
            }
            window.ToolbarLeft.Add(Separator());
            traceButton = BlueprintArt.ActionButton("TraceGraph", "path", "追线", window.SelectionTools.ToggleTrace, 65);
            window.ToolbarLeft.Add(traceButton);
            togInspector.text = string.Empty;
            togInspector.name = "InspectToggle";
            togInspector.AddToClassList("bp-button");
            togInspector.Add(BlueprintArt.Glyph("panel", 16, "#91c9ff"));
            togInspector.Add(new Label("检查器"));
            window.ToolbarRight.Add(BlueprintArt.ActionButton("FocusGraph", "full", "专注", window.Panels.ToggleFocus, 65));
            var logo = BlueprintArt.ActionButton("AtomMenu", null, "Atom Graph", ShowGraphMenu, 124, "Atom Graph · 图操作、视图设置和操作说明");
            logo.Insert(0, BlueprintArt.Glyph("atom", 19, "#8ec8ff"));
            window.ToolbarLeft.Insert(0, logo);
            window.ToolbarLeft.Insert(1, Separator());
            window.rootVisualElement.RegisterCallback<GeometryChangedEvent>(AdaptBlueprint);
            if (window.rootVisualElement.layout.width > 0) UpdateBreakpoints(window.rootVisualElement.layout.width);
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
            Item("操作说明", window.Panels.ShowGraphHelp);
            return menu;
        }

        internal void BuildStatusBar()
        {
            status = window.rootVisualElement.Q("GraphStatus");
            diagnosticBadge = new Button(ToggleProblems) { name = "Diagnostics", tooltip = "查看加载诊断和数据校验结果" };
            counts = new Label();
            status.Add(diagnosticBadge);
            status.Add(counts);
            problems = window.AddOverlay("Issues", "图诊断", ToggleProblems);
            problems.style.display = DisplayStyle.None;
            RefreshStatus();
            statusUpdate = status.schedule.Execute(RefreshStatus).Every(300);
            if (window.GraphProcessor.HasUnresolvedIssues || window.GraphProcessor.Upgrades.Count > 0 || window.GraphProcessor.ValidateModel().HasIssues) ToggleProblems();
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
            if (lastDiagnostics != graph.Diagnostics.Count)
            {
                lastDiagnostics = graph.Diagnostics.Count;
                diagnosticBadge.text = lastDiagnostics == 0 && !graph.HasUnresolvedIssues ? "●  结构正常" :
                    (graph.HasUnresolvedIssues ? "禁止覆盖 · " : "") + $"诊断 {lastDiagnostics}";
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
            var issues = new HashSet<string>(window.GraphProcessor.Diagnostics);
            foreach (var upgrade in window.GraphProcessor.Upgrades) issues.Add("加载时升级 · " + upgrade);
            issues.UnionWith(window.GraphProcessor.ValidateModel().Messages);
            var reason = window.Document.SaveBlockReason();
            if (reason != null) issues.Add(reason);
            foreach (var issue in issues)
                list.Add(new Label(issue) { style = { whiteSpace = WhiteSpace.Normal } });
            if (issues.Count == 0) list.Add(new Label("未发现图结构问题。"));
            problems.Add(list);
            problems.style.display = DisplayStyle.Flex;
            problems.BringToFront();
        }

        internal void RefreshBreadcrumbs()
        {
            if (breadcrumbPath == null || window.GraphProcessor == null) return;
            compareButton?.SetEnabled(window.GraphAsset != null);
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
            problems?.RemoveFromHierarchy();
        }
    }
}
#endif
