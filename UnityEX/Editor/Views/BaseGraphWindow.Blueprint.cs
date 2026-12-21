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
    internal static class BlueprintArt
    {
        private static readonly string[] Keys = ("atom ice help graph undo redo fit full panel left float search path minus plus close " +
            "bolt target curve damage number layers reset unlink config").Split(' ');
        private static Texture2D atlas;
        internal static Color ColorOf(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out var color);
            return color;
        }
        internal static void Icon(Image image, string key, int size, string tint = "#c5cbd5")
        {
            if (!atlas) atlas = Resources.Load<Texture2D>("GraphProcessor/Textures/BlueprintIcons");
            int index = Array.IndexOf(Keys, key);
            if (index < 0) index = 3;
            image.image = atlas;
            image.uv = new Rect(index % 8 / 8f, (3 - index / 8) / 4f, 1f / 8, .25f);
            image.tintColor = ColorOf(tint);
            image.pickingMode = PickingMode.Ignore;
            image.style.width = size;
            image.style.height = size;
            image.style.flexShrink = 0;
        }
        internal static void Arrow(MeshGenerationContext context, Vector2 center, float radius, Color color)
        {
            var p = context.painter2D;
            p.fillColor = color;
            p.BeginPath();
            p.MoveTo(center + new Vector2(-radius, -radius));
            p.LineTo(center + new Vector2(.1f * radius, -radius));
            p.LineTo(center + new Vector2(radius, 0));
            p.LineTo(center + new Vector2(.1f * radius, radius));
            p.LineTo(center + new Vector2(-radius, radius));
            p.ClosePath();
            p.Fill();
        }
        internal static Image Glyph(string key, int size = 16, string tint = "#c5cbd5")
        {
            var image = new Image();
            Icon(image, key, size, tint);
            return image;
        }
        internal static Button ActionButton(string id, string icon, string text, Action action, int width, string hint = null)
        {
            var b = new Button(action) { name = id, tooltip = hint ?? text };
            b.AddToClassList("bp-button");
            b.style.width = width;
            if (icon != null) b.Add(Glyph(icon));
            if (!string.IsNullOrEmpty(text)) b.Add(new Label(text) { pickingMode = PickingMode.Ignore });
            return b;
        }
    }

    public abstract partial class BaseGraphWindow
    {
        private Button zoomText, backButton, traceButton, outlineButton;
        private VisualElement outline, outlineList, canvasTools;
        private TextField findField;
        private bool focused, tracing;
        private static VisualElement Separator()
        {
            var s = new VisualElement();
            s.AddToClassList("bp-separator");
            return s;
        }
        private static VisualElement Spacer() => new VisualElement { style = { flexGrow = 1, minWidth = 0 } };

        private void BuildBlueprintToolbar()
        {
            // 保留已有扩展按钮和快捷键，内置低频命令集中到品牌菜单。
            foreach (var button in ToolbarLeft.Children().OfType<ToolbarButton>())
                button.style.display = DisplayStyle.None;
            foreach (var button in new[] { togItemLibrary, boardToggle, mapToggle, togSnap }) button.style.display = DisplayStyle.None;
            breadcrumbContainer.RemoveFromHierarchy();
            breadcrumbContainer.Insert(0, BlueprintArt.Glyph("graph", 16, "#a2abb9"));
            ToolbarLeft.Add(breadcrumbContainer);
            ToolbarLeft.Add(Separator());
            foreach (var button in new[] { undoButton, redoButton })
            {
                button.RemoveFromHierarchy();
                button.style.display = DisplayStyle.Flex;
                button.text = string.Empty;
                button.name = button == undoButton ? "Undo" : "Redo";
                button.AddToClassList("bp-button");
                button.Add(BlueprintArt.Glyph(button == undoButton ? "undo" : "redo"));
                ToolbarLeft.Add(button);
            }
            ToolbarLeft.Add(Separator());
            traceButton = BlueprintArt.ActionButton("TraceGraph", "path", "追线", () => { tracing = !tracing; RefreshTrace(); }, 65);
            ToolbarLeft.Add(traceButton);
            outlineButton = BlueprintArt.ActionButton("OutlineToggle", "layers", "节点大纲", () => ToggleOutline(outline.style.display.value == DisplayStyle.None), 89);
            ToolbarRight.Insert(0, outlineButton);
            togInspector.text = string.Empty;
            togInspector.name = "InspectToggle";
            togInspector.AddToClassList("bp-button");
            togInspector.Add(BlueprintArt.Glyph("panel", 16, "#91c9ff"));
            togInspector.Add(new Label("检查器"));
            ToolbarRight.Add(BlueprintArt.ActionButton("FocusGraph", "full", "专注", ToggleFocus, 65));
            var logo = BlueprintArt.ActionButton("AtomMenu", null, "Atom Graph", ShowGraphMenu, 124, "Atom Graph · 图操作、视图设置和操作说明");
            logo.Insert(0, BlueprintArt.Glyph("atom", 19, "#8ec8ff"));
            ToolbarLeft.Insert(0, logo);
            ToolbarLeft.Insert(1, Separator());
            rootVisualElement.RegisterCallback<GeometryChangedEvent>(AdaptBlueprint);
            if (rootVisualElement.layout.width > 0) UpdateBreakpoints(rootVisualElement.layout.width);
        }

        private void AdaptBlueprint(GeometryChangedEvent e)
        {
            UpdateBreakpoints(e.newRect.width);
        }
        private void UpdateBreakpoints(float width)
        {
            rootVisualElement.EnableInClassList("bp-narrow", width <= 1050);
            rootVisualElement.EnableInClassList("bp-slim-toolbar", width <= 920);
            var logo = ToolbarLeft.Q<Button>("AtomMenu");
            if (logo != null)
            {
                logo.style.width = width <= 920 ? 34 : 124;
                logo.Q<Label>().style.display = width <= 920 ? DisplayStyle.None : DisplayStyle.Flex;
            }
            rootVisualElement.EnableInClassList("bp-compact", width <= 850);
            rootVisualElement.EnableInClassList("bp-small", width <= 540);
        }
        private void ShowGraphMenu() => BuildGraphMenu().ShowAsContext();

        private GenericMenu BuildGraphMenu()
        {
            var menu = new GenericMenu();
            void Item(string text, Action action, bool active = false) => menu.AddItem(new GUIContent(text), active, () => action());
            Item("保存  Ctrl+S", Save);
            Item("重新加载", Reload);
            if (GraphAsset != null) Item("差异", CompareAsset);
            Item("布局", () => PreviewEdit("全图布局", new GraphEdit { op = "layout" }));
            menu.AddSeparator("");
            Item("添加节点", GraphView.OpenNodeMenu);
            bool libraryVisible = GraphProcessorEditorSettings.ItemLibraryActive.Value && !(outlineActive && outlineSide < 0);
            Item("节点库", () => { SelectBaseTab(-1); GraphProcessorEditorSettings.ItemLibraryActive.Value = !libraryVisible; }, libraryVisible);
            if (GraphCapabilities.AllowsVariables(GraphProcessor)) Item("黑板", ToggleBlackboard, showBlackboard && !(outlineActive && outlineSide < 0));
            Item("小地图", () => GraphProcessorEditorSettings.MiniMapActive.Value = !GraphProcessorEditorSettings.MiniMapActive.Value, GraphView.MiniMapActive);
            Item("吸附", () => GraphProcessorEditorSettings.GridSnapActive.Value = !GraphProcessorEditorSettings.GridSnapActive.Value, GraphProcessorEditorSettings.GridSnapActive.Value);
            menu.AddSeparator("");
            Item("操作说明", ShowGraphHelp);
            return menu;
        }
        private void BuildCanvasTools()
        {
            canvasTools = new VisualElement { name = "CanvasTools", pickingMode = PickingMode.Ignore };
            canvasTools.StretchToParentSize();
            GraphViewContainer.Insert(1, canvasTools);
            var top = new VisualElement { name = "CanvasSearch" };
            top.AddToClassList("bp-overlay");
            var search = BlueprintArt.ActionButton("FindNode", "search", "查找节点", FindNode, 134);
            search.Add(new Label("Ctrl+F") { name = "SpaceKey" });
            top.Add(search);
            top.Add(Separator());
            top.Add(GraphProcessor is IBlueprintDocument ? BlueprintArt.ActionButton("ResetGraph", "reset", "还原示例", ResetExample, 87) :
                BlueprintArt.ActionButton("AddNode", "plus", "添加节点", GraphView.OpenNodeMenu, 87));
            canvasTools.Add(top);
            var bottom = new VisualElement { name = "CanvasZoom" };
            bottom.AddToClassList("bp-overlay");
            bottom.Add(BlueprintArt.ActionButton("ZoomOut", "minus", null, () => ZoomAtCenter(CanvasScale / 1.18f), 32, "缩小"));
            zoomText = new Button(() => ZoomAtCenter(1)) { name = "ZoomValue", tooltip = "实际大小", text = $"{Mathf.RoundToInt(GraphProcessor.Zoom * 100)}%" };
            zoomText.AddToClassList("bp-button");
            bottom.Add(zoomText);
            bottom.Add(BlueprintArt.ActionButton("ZoomIn", "plus", null, () => ZoomAtCenter(CanvasScale * 1.18f), 32, "放大"));
            bottom.Add(Separator());
            bottom.Add(BlueprintArt.ActionButton("ZoomFit", "fit", null, FitBlueprint, 32, "适应全图"));
            backButton = BlueprintArt.ActionButton("ExitFocus", null, "退出专注", ToggleFocus, 64);
            backButton.style.display = DisplayStyle.None;
            bottom.Add(backButton);
            canvasTools.Add(bottom);
            GraphViewContainer.RegisterCallback<GeometryChangedEvent>(ResizeCanvas);
            BuildOutline();
            context.Session.Changed += BlueprintChanged;
        }
        private void ResizeCanvas(GeometryChangedEvent evt)
        {
            canvasTools.EnableInClassList("bp-short", evt.newRect.width <= 490);
            canvasTools.EnableInClassList("bp-tiny", evt.newRect.width <= 215);
            if (outlineSide == 0 && outline?.style.display.value == DisplayStyle.Flex && outline.layout.width > 0)
                PlaceOutline(outline.layout.position);
            if (evt.oldRect.width > 0 && evt.oldRect.size != evt.newRect.size && GraphProcessor is IBlueprintDocument && GraphView.NodeViews.Count > 0)
                ReframeAfterLayout();
        }
        private void BlueprintChanged(GraphChangeSet change)
        {
            if (outline.style.display.value == DisplayStyle.Flex) RefreshOutline();
            if (tracing) RefreshTrace();
        }
        private void ToggleOutline(bool visible)
        {
            outlineActive = visible;
            UpdatePanels();
            if (!visible) return;
            if (outlineSide == 0) outline.BringToFront();
            RefreshOutline();
            findField.Focus();
        }
        private void FindNode()
        {
            if (focused) ToggleFocus();
            ToggleOutline(true);
            findField.SelectAll();
        }
        private void RefreshOutline()
        {
            outlineList.Clear();
            foreach (var node in GraphProcessor.Nodes.Values)
                if ((node.Title + (node as IBlueprintHeader)?.Category + node.ModelType.Name).IndexOf(findField.value ?? "", StringComparison.OrdinalIgnoreCase) >= 0)
                    outlineList.Add(RelatedButton(node, true));
            if (outlineList.childCount == 0) outlineList.Add(new Label("没有匹配的节点"));
        }
        private void ToggleFocus()
        {
            focused = !focused;
            rootVisualElement.EnableInClassList("bp-focus", focused);
            backButton.style.display = focused ? DisplayStyle.Flex : DisplayStyle.None;
            UpdatePanels();
            ReframeAfterLayout();
        }
        private void RefreshTrace()
        {
            if (traceButton == null || !tracing && !traceButton.ClassListContains("gp-active")) return;
            traceButton.EnableInClassList("gp-active", tracing);
            var selected = GraphView.selection.OfType<BaseNodeView>().Select(n => n.ViewModel.ID).ToHashSet();
            bool active = tracing && selected.Count > 0;
            var related = new HashSet<long>(selected);
            foreach (var pair in GraphView.ConnectionViews)
            {
                var edge = pair.Key;
                var near = selected.Contains(edge.FromNodeID) || selected.Contains(edge.ToNodeID);
                if (near) { related.Add(edge.FromNodeID); related.Add(edge.ToNodeID); }
                pair.Value.style.opacity = active && !near ? .16f : 1f;
            }
            foreach (var pair in GraphView.NodeViews) pair.Value.style.opacity = active && !related.Contains(pair.Key) ? .38f : 1f;
        }
        private Button RelatedButton(BaseNodeProcessor node, bool inOutline = false)
        {
            var header = node as IBlueprintHeader;
            var row = new Button(() => FocusNode(node.ID)) { name = (inOutline ? "Outline-" : "Related-") + node.ID };
            row.AddToClassList("bp-related");
            var glyph = BlueprintArt.Glyph(header?.IconName ?? "graph", 16, "#83bbef");
            if (header != null) glyph.tintColor = node.TitleColor.ToColor();
            row.Add(glyph);
            row.Add(new Label(node.Title));
            row.Add(Spacer());
            var type = new Label(header?.Category ?? node.ModelType.Name);
            type.AddToClassList("bp-kind");
            row.Add(type);
            return row;
        }

        private void ResetExample()
        {
            if (!(GraphProcessor is IBlueprintDocument doc) || !(GraphProcessor is IGraphProfile profile)) return;
            var example = doc.CreateExample();
            var edits = new List<GraphEdit>();
            foreach (var id in GraphProcessor.Nodes.Keys) edits.Add(new GraphEdit { op = "remove", id = GraphWorkflow.Id(id) });
            foreach (var n in example.nodes)
                edits.Add(new GraphEdit { op = "add", type = profile.Registry.Find(n.GetType()).Key, id = GraphWorkflow.Id(n.id), x = n.position.x, y = n.position.y });
            foreach (var edge in example.connections)
                edits.Add(new GraphEdit { op = "connect", from = GraphWorkflow.Id(edge.fromNode), to = GraphWorkflow.Id(edge.toNode), fromPort = edge.fromPort, toPort = edge.toPort });
            var result = context.Apply(edits);
            if (result.Graph == null) { ShowNotification(new GUIContent(result.Report.issues[0].message)); return; }
            GraphView.ClearSelection();
            var view = GraphView;
            view.schedule.Execute(() => { if (GraphView == view) { BlueprintReady(view); FitBlueprint(); } });
        }

        private float CanvasScale => GraphView.contentViewContainer.resolvedStyle.scale.value.x;

        private void ZoomAtCenter(float target)
        {
            var view = GraphView;
            var center = view.contentRect.center;
            var zoom = GraphProcessor is IBlueprintDocument ? Mathf.Clamp(target, .16f, 2.4f) : Mathf.Clamp(target, .05f, 4);
            var offset = center - (center - (Vector2)view.contentViewContainer.resolvedStyle.translate) * (zoom / view.contentViewContainer.resolvedStyle.scale.value.x);
            view.UpdateViewTransform(offset, new Vector3(zoom, zoom, 1));
            zoomText.text = $"{Mathf.RoundToInt(zoom * 100)}%";
        }
        internal void BlueprintReady(BaseGraphView view)
        {
            if (view != GraphView || !(GraphProcessor is IBlueprintDocument doc)) return;
            if (view.panel != null && (!(view.contentRect.width > 0) || !(view.contentRect.height > 0) ||
                view.NodeViews.Values.Any(n => !(n.nodeBorder.layout.height > 0))))
            {
                if (view.resolvedStyle.display != DisplayStyle.None) view.schedule.Execute(() => BlueprintReady(view)).ExecuteLater(50);
                return;
            }
            if (view.GetNodeView(doc.InitialSelection) is BaseNodeView initial && view.selection.Count == 0 && selectedVariable == null)
            {
                view.AddToSelection(initial);
                RefreshInspectorPanel();
            }
            if (GraphProcessor.Pan.x == 0 && GraphProcessor.Pan.y == 0 && Mathf.Approximately(GraphProcessor.Zoom, .85f)) FitBlueprint();
        }
        private void FitBlueprint()
        {
            if (!(GraphProcessor is IBlueprintDocument)) { GraphView.FrameAll(); return; }
            var area = GraphView.contentRect;
            if (area.width < 20 || area.height < 120) return;
            float left = 0, top = 25, right = 1128, bottom = 590;
            foreach (var view in GraphView.NodeViews.Values)
            {
                var p = view.ViewModel.Position;
                left = Mathf.Min(left, p.x - 12);
                top = Mathf.Min(top, p.y - 10);
                var size = MeasureNode(view);
                right = Mathf.Max(right, p.x + Mathf.Max(225, size.x) + 15);
                bottom = Mathf.Max(bottom, p.y + size.y + 12);
            }
            float z = Mathf.Clamp(Mathf.Min((area.width - 18) / (right - left), (area.height - 118) / (bottom - top)), .05f, 1.55f);
            var pos = new Vector3((area.width - (right + left) * z) / 2, (area.height - (bottom + top) * z) / 2 + 2);
            GraphView.UpdateViewTransform(pos, new Vector3(z, z, 1));
            zoomText.text = $"{Mathf.RoundToInt(z * 100)}%";
        }
        private void ClearBlueprint()
        {
            pendingFit?.Pause();
            pendingFit = null;
            outlineActive = false;
            outlineTab = null;
            if (context != null) context.Session.Changed -= BlueprintChanged;
            GraphViewContainer?.UnregisterCallback<GeometryChangedEvent>(ResizeCanvas);
            rootVisualElement.UnregisterCallback<GeometryChangedEvent>(AdaptBlueprint);
            outline?.RemoveFromHierarchy();
            outline = null;
            outlineSide = 0;
            snapHint?.RemoveFromHierarchy();
            CloseGraphHelp();
            rootVisualElement.RemoveFromClassList("bp-focus");
            focused = tracing = false;
        }
    }
}
#endif
