#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    public abstract partial class BaseGraphWindow
    {
        private VisualElement helpLayer, snapHint;
        private int outlineSide;
        private bool outlineActive;
        private IVisualElementScheduledItem pendingFit;

        private void ReframeAfterLayout()
        {
            if (!(GraphProcessor is IBlueprintDocument)) return;
            pendingFit?.Pause();
            var view = GraphView;
            pendingFit = view.schedule.Execute(() => { if (view == GraphView) FitBlueprint(); });
        }

        private void BuildOutline()
        {
            outline = new VisualElement { name = "NodeOutline" };
            outline.style.display = DisplayStyle.None;
            GraphViewContainer.Add(outline);
            var head = new VisualElement { name = "OutlineHeader" };
            outline.Add(head);
            head.Add(new Label("⠿") { name = "Grip" });
            head.Add(new Label("节点大纲"));
            head.Add(Spacer());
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
            snapHint = new Label { name = "OutlineSnap", pickingMode = PickingMode.Ignore };
            snapHint.style.display = DisplayStyle.None;
            GraphViewContainer.Add(snapHint);

            outlineTab = PanelTab("OutlineTab", "layers", "大纲", () => ToggleOutline(true));
            outlineTab.tooltip = "节点大纲 · 拖动或右键选择停靠位置，双击浮动";
            outlineTab.AddManipulator(new ContextualMenuManipulator(e =>
            {
                e.menu.AppendAction("停靠左侧", _ => DockOutline(-1));
                e.menu.AppendAction("停靠右侧", _ => DockOutline(1));
                e.menu.AppendAction("浮动", _ => DockOutline(0));
                e.StopPropagation();
            }));
            BindOutlineDrag(head);
            BindOutlineDrag(outlineTab);
            DockOutline(Mathf.Clamp(EditorPrefs.GetInt(OutlineDock, -1), -1, 1), false);
        }

        private void BindOutlineDrag(VisualElement head)
        {
            // 标题拖动期间保持同一父级和指针捕获，松开后再重新停靠。
            int pointer = -1, side = 0;
            Vector2 start = default, origin = default;
            head.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0 || (head != outlineTab && e.target is Button)) return;
                if (e.clickCount == 2) { e.StopImmediatePropagation(); DockOutline(outlineSide == 0 ? -1 : 0); return; }
                if (head == outlineTab) ToggleOutline(true);
                start = e.position;
                origin = outline.worldBound.position;
                pointer = e.pointerId;
                side = outlineSide;
                head.CapturePointer(pointer);
                e.StopImmediatePropagation();
            }, TrickleDown.TrickleDown);
            head.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (e.pointerId != pointer) return;
                var delta = (Vector2)e.position - start;
                if (delta.sqrMagnitude < 9) return;
                var canvas = GraphViewContainer.worldBound;
                var x = e.position.x;
                side = x < canvas.xMin + 50 ? -1 : x > canvas.xMax - 50 ? 1 : 0;
                if (outlineSide == 0) PlaceOutline(origin + delta - canvas.position);
                else if (side == 0) ((Label)snapHint).text = "松开浮动";
                snapHint.style.display = side == 0 && outlineSide == 0 ? DisplayStyle.None : DisplayStyle.Flex;
                snapHint.style.left = side == 0 ? Mathf.Clamp(x - canvas.xMin - 127, 0, Mathf.Max(0, canvas.width - 255)) : side < 0 ? 0 : Mathf.Max(0, canvas.width - 255);
                if (side != 0) ((Label)snapHint).text = side < 0 ? "松开停靠左侧" : "松开停靠右侧";
                snapHint.BringToFront();
            });
            void Release()
            {
                pointer = -1;
                snapHint.style.display = DisplayStyle.None;
            }
            head.RegisterCallback<PointerUpEvent>(e =>
            {
                if (pointer != e.pointerId) return;
                var position = origin + (Vector2)e.position - start;
                head.ReleasePointer(pointer);
                Release();
                if (outlineSide == side) return;
                DockOutline(side);
                if (side == 0) outline.schedule.Execute(() => PlaceOutline(position - GraphViewContainer.worldBound.position));
            });
            head.RegisterCallback<PointerCaptureOutEvent>(_ => Release());
        }

        private void PlaceOutline(Vector2 point)
        {
            if (outlineSide != 0 || outline == null) return;
            var bounds = GraphViewContainer.contentRect;
            outline.style.left = Mathf.Clamp(point.x, 0, Mathf.Max(0, bounds.width - outline.layout.width));
            outline.style.top = Mathf.Clamp(point.y, 0, Mathf.Max(0, bounds.height - outline.layout.height));
        }

        private void DockOutline(int side, bool activate = true)
        {
            outlineSide = side;
            outlineTab.RemoveFromHierarchy();
            outline.RemoveFromHierarchy();
            outline.EnableInClassList("bp-docked", side != 0);
            outline.style.left = outline.style.top = StyleKeyword.Null;
            if (side == 0) GraphViewContainer.Add(outline);
            else
            {
                var tabs = side < 0 ? leftTabs : rightTabs;
                var host = side < 0 ? workspace : InspectorView;
                tabs.Insert(tabs.childCount - 1, outlineTab);
                host.Insert(host.childCount - 1, outline);
            }
            if (activate)
            {
                EditorPrefs.SetInt(OutlineDock, side);
                ToggleOutline(true);
            }
            else UpdatePanels();
        }

        private void CloseGraphHelp()
        {
            helpLayer?.RemoveFromHierarchy();
            helpLayer = null;
        }

        private void ShowGraphHelp()
        {
            if (helpLayer != null) return;
            helpLayer = new VisualElement { name = "HelpLayer" };
            helpLayer.StretchToParentSize();
            var dialog = new VisualElement { name = "HelpDialog" };
            helpLayer.Add(dialog);
            var title = new VisualElement { name = "HelpTitle" };
            var doc = GraphProcessor as IBlueprintDocument;
            title.Add(new Label((doc?.DisplayName ?? "Atom Graph") + " · 交互说明"));
            title.Add(Spacer());
            var close = BlueprintArt.ActionButton("CloseHelp", null, "关闭", CloseGraphHelp, 44);
            title.Add(close);
            dialog.Add(title);
            var scroll = new ScrollView { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            dialog.Add(scroll);
            void Line(string text) => scroll.Add(new Label(text));
            Line(doc != null ? "试试把「范围查询」的半径改为 10，再把左下方「技能系数」的数值输出拖到半径端口。断开连线后，半径会恢复为 10。" : "拖动节点标题移动节点。点击工具栏最左侧的 Atom Graph 可以添加节点、打开节点库和黑板，或查看资产差异。");
            Line("双击连线、Alt 点击输入端口或点击检查器中的断开图标移除连接。白色箭头表示执行，蓝色为目标组，绿色为数值。拖动 ↔ 连续调值，松开记为一次修改。数值框内 Enter 确认，Esc 还原。Ctrl / Cmd + Z 撤销，Ctrl / Cmd + Y 重做。");
            Line("Shift + 单击选择当前节点及下游。Shift + 拖动移出分组。右键「移出分组」可保留节点位置，支持多选。");
            Line("检查器固定在右侧，点击工具栏的「检查器」可收起或展开。拖动大纲标签或标题到左右侧栏停靠，拉到画布中央浮动。右键大纲标签也可选择位置。按 Tab 专注，Esc 退出。滚轮缩放，空白处平移，F 全图，Ctrl+F 查找，Space 创建节点。");
            Line("从 Atom Graph 菜单打开黑板或节点库，拖动侧栏靠近画布的一边调宽。拖变量到画布选择读写，Ctrl 拖动读取，Alt 拖动写入。未接线的默认值输入可右键提升为变量。");
            Line("点击工具栏最左侧的 Atom Graph 可访问图操作和视图设置。Ctrl / Cmd + S 保存到 Unity 资产。面板及缩放不计入图历史。");
            rootVisualElement.Add(helpLayer);
            close.Focus();
        }
    }
}
#endif
