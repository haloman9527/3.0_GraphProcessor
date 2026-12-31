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
    internal sealed partial class GraphPanelController
    {
        private void ReframeAfterLayout()
        {
            if (!(window.GraphProcessor is IBlueprintDocument)) return;
            pendingFit?.Pause();
            var view = window.GraphView;
            pendingFit = view.schedule.Execute(() => { if (view == window.GraphView) FitBlueprint(); });
        }

        private void BuildOutline()
        {
            outline = new VisualElement { name = "NodeOutline" };
            outline.style.display = DisplayStyle.None;
            window.GraphViewContainer.Add(outline);
            var head = new VisualElement { name = "OutlineHeader" };
            outline.Add(head);
            head.Add(new Label("⠿") { name = "Grip" });
            head.Add(new Label("节点大纲"));
            head.Add(BlueprintArt.Spacer());
            void Tool(string id, string icon, string hint, Action action) => head.Add(BlueprintArt.ActionButton(id, icon, null, action, 25, hint));
            Tool("DockLeft", "left", "停靠左侧", () => DockOutline(-1));
            Tool("FloatOutline", "float", "浮动", () => DockOutline(0));
            Tool("DockRight", "panel", "停靠右侧", () => DockOutline(1));
            Tool("CloseOutline", "close", "关闭", () => ToggleOutline(false));
            findField = new TextField { name = "OutlineQuery", tooltip = "搜索名称、类型" };
            findField.textEdition.placeholder = "搜索名称、类型";
            findField.RegisterValueChangedCallback(_ => RefreshOutline());
            outline.Add(findField);
            outlineList = new ScrollView { name = "OutlineList", horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            outline.Add(outlineList);


            outlineTab = PanelTab("OutlineTab", "layers", "大纲", () => ToggleOutline(true));
            outlineTab.tooltip = "节点大纲 · 拖动或右键选择停靠位置，双击浮动";
            tabs.Add(outlineTab.name, outlineTab);
            BindDocking(outlineTab, true);
            BindDockDrag(head, true);
            outline.RegisterCallback<GeometryChangedEvent>(e =>
            {
                if (e.newRect.size != e.oldRect.size) RestoreOutlinePosition();
            });
            DockOutline(layout.OutlineSide, false);
        }

        private void BindDocking(Button tab, bool canFloat)
        {
            tab.AddManipulator(new ContextualMenuManipulator(e =>
            {
                BuildTabMenu(tab, canFloat, e.menu);
                e.StopPropagation();
            }));
            BindDockDrag(tab, canFloat);
        }

        private void BuildTabMenu(Button tab, bool canFloat, DropdownMenu menu)
        {
            void Side(string name, int side, VisualElement strip) => menu.AppendAction(name,
                _ => DockPage(tab, side), tab.parent == strip ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
            Side("停靠左侧", -1, leftTabs);
            Side("停靠右侧", 1, rightTabs);
            if (canFloat) menu.AppendAction("浮动", _ => DockOutline(0));
            menu.AppendSeparator();
            menu.AppendAction("关闭", _ => Close(tab));
        }

        private void BindDockDrag(VisualElement head, bool canFloat)
        {
            // 普通标签交给 Button 处理点击和指针捕获，拖到另一侧松开后再移动控件。
            int pointer = -1, side = 0;
            Vector2 start = default, origin = default;
            head.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0 || (!(head is Button) && e.target is Button)) return;
                if (canFloat && e.clickCount == 2) { e.StopImmediatePropagation(); DockOutline(outlineSide == 0 ? -1 : 0); return; }
                pointer = e.pointerId;
                start = e.position;
                side = 0;
                if (!canFloat) return;
                if (head == outlineTab) ToggleOutline(true);
                origin = outline.worldBound.position;
                side = outlineSide;
                head.CapturePointer(pointer);
                e.StopImmediatePropagation();
            }, TrickleDown.TrickleDown);
            head.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (e.pointerId != pointer) return;
                var delta = (Vector2)e.position - start;
                if (delta.sqrMagnitude < 9) return;
                var canvas = window.GraphViewContainer.worldBound;
                var x = e.position.x;
                side = x < canvas.xMin + 50 ? -1 : x > canvas.xMax - 50 ? 1 : 0;
                if (canFloat && outlineSide == 0) PlaceOutline(origin + delta - canvas.position);
                else if (canFloat && side == 0) snapHint.text = "松开浮动";
                snapHint.style.display = side == 0 && (!canFloat || outlineSide == 0) ? DisplayStyle.None : DisplayStyle.Flex;
                snapHint.style.left = side == 0 ? Mathf.Clamp(x - canvas.xMin - 127, 0, Mathf.Max(0, canvas.width - 255)) : side < 0 ? 0 : Mathf.Max(0, canvas.width - 255);
                if (side != 0) snapHint.text = side < 0 ? "松开停靠左侧" : "松开停靠右侧";
                snapHint.BringToFront();
            }, TrickleDown.TrickleDown);
            void Release()
            {
                pointer = -1;
                snapHint.style.display = DisplayStyle.None;
            }
            head.RegisterCallback<PointerUpEvent>(e =>
            {
                if (pointer != e.pointerId) return;
                Release();
                if (!canFloat)
                {
                    if (side != 0 && head.parent != (side < 0 ? leftTabs : rightTabs))
                    {
                        var destination = side;
                        head.schedule.Execute(() => { if (window.Panels == this) DockPage((Button)head, destination); });
                    }
                    return;
                }
                head.ReleasePointer(e.pointerId);
                if (outlineSide == side)
                {
                    if (side == 0 && ((Vector2)e.position - start).sqrMagnitude >= 9)
                        PlaceOutline(origin + (Vector2)e.position - start - window.GraphViewContainer.worldBound.position, true);
                    return;
                }
                var position = origin + (Vector2)e.position - start;
                DockOutline(side);
                if (side == 0) outline.schedule.Execute(() =>
                {
                    if (window.Panels == this) PlaceOutline(position - window.GraphViewContainer.worldBound.position, true);
                });
            }, TrickleDown.TrickleDown);
            head.RegisterCallback<PointerCaptureOutEvent>(_ => Release());
        }

        private void RestoreOutlinePosition()
        {
            if (outlineSide != 0 || !OutlineVisible) return;
            var point = layout.OutlinePosition;
            PlaceOutline(point.x >= 0 ? point : outline.layout.position);
        }

        private void PlaceOutline(Vector2 point, bool save = false)
        {
            if (outlineSide != 0 || outline == null) return;
            var bounds = window.GraphViewContainer.contentRect;
            if (!(bounds.width > 0 && bounds.height > 0 && outline.layout.width > 0 && outline.layout.height > 0)) return;
            point.x = Mathf.Clamp(point.x, 0, Mathf.Max(0, bounds.width - outline.layout.width));
            point.y = Mathf.Clamp(point.y, 0, Mathf.Max(0, bounds.height - outline.layout.height));
            outline.style.left = point.x;
            outline.style.top = point.y;
            if (save) layout.SetOutlinePosition(point);
        }

        internal void DockOutline(int side, bool activate = true)
        {
            outlineSide = side;
            outlineTab.RemoveFromHierarchy();
            outline.RemoveFromHierarchy();
            outline.EnableInClassList("bp-docked", side != 0);
            outline.style.left = outline.style.top = StyleKeyword.Null;
            if (side == 0) window.GraphViewContainer.Add(outline);
            else PlacePage(outlineTab, outline, side);
            if (activate)
            {
                layout.SetOutlineSide(side);
                ToggleOutline(true);
            }
        }

        internal void CloseGraphHelp()
        {
            helpLayer?.RemoveFromHierarchy();
            helpLayer = null;
        }

        internal void ShowGraphHelp()
        {
            if (helpLayer != null) return;
            helpLayer = new VisualElement { name = "HelpLayer" };
            helpLayer.StretchToParentSize();
            var dialog = new VisualElement { name = "HelpDialog" };
            helpLayer.Add(dialog);
            var title = new VisualElement { name = "HelpTitle" };
            title.Add(new Label(window.Toolbar.GraphName + " · 交互说明") { name = "GraphHelpTitle", enableRichText = false });
            title.Add(BlueprintArt.Spacer());
            var close = BlueprintArt.ActionButton("CloseHelp", null, "关闭", CloseGraphHelp, 44);
            title.Add(close);
            dialog.Add(title);
            var scroll = new ScrollView { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            dialog.Add(scroll);
            void Line(string text) => scroll.Add(new Label(text));
            Line("拖动节点标题移动节点。");
            Line("从一个端口拖到兼容端口即可接线。双击连线、Alt 点击输入端口或点击检查器中的断开图标移除连接。白色箭头表示执行，蓝色为目标组，绿色为数值。左右拖动 ↔ 连续调值，松开记为一次修改。数值框内 Enter 确认，Esc 还原。Ctrl / Cmd + Z 撤销，Ctrl / Cmd + Y 重做。");
            Line("Shift + 单击选择当前节点及下游。Shift + 拖动移出分组。右键「移出分组」可保留节点位置，支持多选。");
            Line("拖动侧栏标签到画布左边或右边停靠，也可右键标签选择停靠位置。滚轮缩放，空白处平移，F 全图。");
            if (window.HasOutline) Line("大纲可拖到画布中央浮动，Ctrl+F 查找节点。");
            if (window.CanCreateNode) Line("Space 创建节点。");
            Line("工具栏按钮独立开关各个标签。点击侧栏标签切换当前页，左右两侧可同时显示。拖动侧栏靠近画布的一边调宽。拖变量到画布选择读写，Ctrl 拖动读取，Alt 拖动写入。未接线的默认值输入可右键提升为变量。");
            Line("点击工具栏最左侧的原子图标可访问图操作和视图设置。Ctrl / Cmd + S 保存到 Unity 资产。面板及缩放不计入图历史。");
            window.Add(helpLayer);
            close.Focus();
        }

        internal void BuildCanvasTools(bool visible)
        {
            if (visible) BuildCanvasOverlay();
            window.GraphViewContainer.RegisterCallback<GeometryChangedEvent>(ResizeCanvas);
            if (window.HasOutline) BuildOutline();
            window.Context.Session.Changed += BlueprintChanged;
        }
        private void BuildCanvasOverlay()
        {
            canvasTools = new VisualElement { name = "CanvasTools", pickingMode = PickingMode.Ignore };
            canvasTools.StretchToParentSize();
            window.GraphViewContainer.Insert(1, canvasTools);
            var top = new VisualElement { name = "CanvasSearch" };
            top.AddToClassList("bp-overlay");
            if (window.HasOutline)
            {
                var search = BlueprintArt.ActionButton("FindNode", "search", "查找节点", FindNode, 134);
                search.Add(new Label("Ctrl+F") { name = "SpaceKey" });
                top.Add(search);
            }
            if (window.GraphProcessor is IBlueprintDocument || window.CanCreateNode)
            {
                if (top.childCount > 0) top.Add(GraphToolbarController.Separator());
                top.Add(window.GraphProcessor is IBlueprintDocument ? BlueprintArt.ActionButton("ResetGraph", "reset", "还原示例", ResetExample, 87) :
                    BlueprintArt.ActionButton("AddNode", "plus", "添加节点", window.GraphView.OpenNodeMenu, 87));
            }
            if (top.childCount > 0) canvasTools.Add(top);
            var bottom = new VisualElement { name = "CanvasZoom" };
            bottom.AddToClassList("bp-overlay");
            bottom.Add(BlueprintArt.ActionButton("ZoomOut", "minus", null, () => ZoomAtCenter(CanvasScale / 1.18f), 32, "缩小"));
            zoomText = new Button(() => ZoomAtCenter(1)) { name = "ZoomValue", tooltip = "实际大小", text = $"{Mathf.RoundToInt(window.GraphProcessor.Zoom * 100)}%" };
            zoomText.AddToClassList("bp-button");
            bottom.Add(zoomText);
            bottom.Add(BlueprintArt.ActionButton("ZoomIn", "plus", null, () => ZoomAtCenter(CanvasScale * 1.18f), 32, "放大"));
            bottom.Add(GraphToolbarController.Separator());
            bottom.Add(BlueprintArt.ActionButton("ZoomFit", "fit", null, FitBlueprint, 32, "适应全图"));
            canvasTools.Add(bottom);
        }
        private void ResizeCanvas(GeometryChangedEvent evt)
        {
            canvasTools?.EnableInClassList("bp-short", evt.newRect.width <= 490);
            canvasTools?.EnableInClassList("bp-tiny", evt.newRect.width <= 215);
            RestoreOutlinePosition();
            if (evt.oldRect.width > 0 && evt.oldRect.size != evt.newRect.size && window.GraphProcessor is IBlueprintDocument && window.GraphView.NodeViews.Count > 0)
                ReframeAfterLayout();
        }
        private void BlueprintChanged(GraphChangeSet change)
        {
            if ((change.FullRefresh || change.NodesChanged || change.TitlesChanged) && outline?.style.display.value == DisplayStyle.Flex) RefreshOutline();
            if (window.SelectionTools.Tracing && (change.FullRefresh || change.TopologyChanged)) window.SelectionTools.RefreshTrace();
        }
        internal void ToggleOutline(bool visible)
        {
            if (outlineTab == null) return;
            if (!visible)
            {
                Close(outlineTab);
                return;
            }
            Select(outlineTab);
            if (outlineSide == 0) outline.BringToFront();
            findField.Focus();
        }
        internal void FindNode()
        {
            if (findField == null) return;
            ToggleOutline(true);
            findField.SelectAll();
        }
        private void RefreshOutline()
        {
            outlineList.Clear();
            foreach (var node in window.GraphProcessor.Nodes.Values)
                if ((node.Title + (node.Header)?.Category + node.ModelType.Name).IndexOf(findField.value ?? "", StringComparison.OrdinalIgnoreCase) >= 0)
                    outlineList.Add(window.SelectionTools.RelatedButton(node, true));
            if (outlineList.childCount == 0) outlineList.Add(new Label("没有匹配的节点"));
        }

        private void ResetExample()
        {
            if (!(window.GraphProcessor is IBlueprintDocument doc) || window.GraphProcessor.NodeDefinitions == null) return;
            var example = doc.CreateExample();
            var edits = new List<GraphEdit>();
            foreach (var id in window.GraphProcessor.Nodes.Keys) edits.Add(new GraphEdit { op = "remove", id = GraphWorkflow.Id(id) });
            foreach (var n in example.nodes)
                edits.Add(new GraphEdit { op = "add", type = window.GraphProcessor.NodeDefinitions.Find(n.data.GetType()).Key, id = GraphWorkflow.Id(n.id), x = n.position.x, y = n.position.y });
            foreach (var edge in example.connections)
                edits.Add(new GraphEdit { op = "connect", from = GraphWorkflow.Id(edge.fromNode), to = GraphWorkflow.Id(edge.toNode), fromPort = edge.fromPort, toPort = edge.toPort });
            var result = window.Context.Apply(edits);
            if (result.Graph == null) { window.ShowNotification(new GUIContent(result.Report.issues[0].message)); return; }
            window.GraphView.ClearSelection();
            var view = window.GraphView;
            view.schedule.Execute(() => { if (window.GraphView == view) { BlueprintReady(view); FitBlueprint(); } });
        }

        internal float CanvasScale => window.GraphView.contentViewContainer.resolvedStyle.scale.value.x;

        private void ZoomAtCenter(float target)
        {
            var view = window.GraphView;
            var center = view.contentRect.center;
            var zoom = window.GraphProcessor is IBlueprintDocument ? Mathf.Clamp(target, .16f, 2.4f) : Mathf.Clamp(target, .05f, 4);
            var offset = center - (center - (Vector2)view.contentViewContainer.resolvedStyle.translate) * (zoom / view.contentViewContainer.resolvedStyle.scale.value.x);
            view.UpdateViewTransform(offset, new Vector3(zoom, zoom, 1));
            zoomText.text = $"{Mathf.RoundToInt(zoom * 100)}%";
        }
        internal void BlueprintReady(BaseGraphView view)
        {
            if (view != window.GraphView || !(window.GraphProcessor is IBlueprintDocument doc)) return;
            if (view.panel != null && (!(view.contentRect.width > 0) || !(view.contentRect.height > 0) ||
                view.NodeViews.Values.Any(n => !(n.nodeBorder.layout.height > 0))))
            {
                if (view.resolvedStyle.display != DisplayStyle.None) view.schedule.Execute(() => BlueprintReady(view)).ExecuteLater(50);
                return;
            }
            if (view.GetNodeView(doc.InitialSelection) is BaseNodeView initial && view.selection.Count == 0 && !window.Variables.HasSelection)
            {
                view.AddToSelection(initial);
                window.RefreshInspectorPanel();
            }
            if (window.GraphProcessor.Pan.x == 0 && window.GraphProcessor.Pan.y == 0 && Mathf.Approximately(window.GraphProcessor.Zoom, .85f)) FitBlueprint();
        }
        internal void FitBlueprint()
        {
            if (!(window.GraphProcessor is IBlueprintDocument)) { window.GraphView.FrameAll(); return; }
            var area = window.GraphView.contentRect;
            if (area.width < 20 || area.height < 120) return;
            float left = float.PositiveInfinity, top = float.PositiveInfinity;
            float right = float.NegativeInfinity, bottom = float.NegativeInfinity;
            foreach (var view in window.GraphView.NodeViews.Values)
            {
                var p = view.ViewModel.Position;
                left = Mathf.Min(left, p.x - 12);
                top = Mathf.Min(top, p.y - 10);
                var size = GraphPreviewController.MeasureNode(view);
                right = Mathf.Max(right, p.x + size.x + 15);
                bottom = Mathf.Max(bottom, p.y + size.y + 12);
            }
            if (right <= left || bottom <= top) return;
            float z = Mathf.Clamp(Mathf.Min((area.width - 18) / (right - left), (area.height - 118) / (bottom - top)), .05f, 1.55f);
            var pos = new Vector3((area.width - (right + left) * z) / 2, (area.height - (bottom + top) * z) / 2 + 2);
            window.GraphView.UpdateViewTransform(pos, new Vector3(z, z, 1));
            UpdateZoom(Mathf.RoundToInt(z * 100));
        }
        private void ClearBlueprint()
        {
            pendingFit?.Pause();
            pendingFit = null;
            leftCurrent = rightCurrent = null;
            outlineTab = null;
            if (window.Context != null) window.Context.Session.Changed -= BlueprintChanged;
            window.GraphViewContainer?.UnregisterCallback<GeometryChangedEvent>(ResizeCanvas);
            outline?.RemoveFromHierarchy();
            outline = null;
            outlineSide = 0;
            snapHint?.RemoveFromHierarchy();
            CloseGraphHelp();
        }
    }
}
#endif
