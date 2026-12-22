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
    internal sealed class GraphSelectionController
    {
        private readonly BaseGraphWindow window;
        internal GraphSelectionController(BaseGraphWindow window) => this.window = window;

        internal bool Tracing { get; private set; }
        internal void ToggleTrace()
        {
            Tracing = !Tracing;
            RefreshTrace();
        }

        internal void RefreshTrace()
        {
            if (!Tracing && !wasTracing) return;
            wasTracing = Tracing;
            window.Toolbar.SetTraceActive(Tracing);
            var selected = window.GraphView.selection.OfType<BaseNodeView>().Select(n => n.ViewModel.ID).ToHashSet();
            bool active = Tracing && selected.Count > 0;
            var related = new HashSet<long>(selected);
            foreach (var pair in window.GraphView.ConnectionViews)
            {
                var edge = pair.Key;
                var near = selected.Contains(edge.FromNodeID) || selected.Contains(edge.ToNodeID);
                if (near) { related.Add(edge.FromNodeID); related.Add(edge.ToNodeID); }
                pair.Value.style.opacity = active && !near ? .16f : 1f;
            }
            foreach (var pair in window.GraphView.NodeViews) pair.Value.style.opacity = active && !related.Contains(pair.Key) ? .38f : 1f;
        }
        internal Button RelatedButton(BaseNodeProcessor node, bool inOutline = false)
        {
            var header = node.Header;
            var row = window.CreateNodeLink(node.ID);
            row.name = (inOutline ? "Outline-" : "Related-") + node.ID;
            row.AddToClassList("bp-related");
            var glyph = BlueprintArt.Glyph(header?.IconName ?? "graph", 16, "#83bbef");
            if (header != null) glyph.tintColor = node.TitleColor.ToColor();
            row.Add(glyph);
            row.Add(new Label(node.Title));
            row.Add(BlueprintArt.Spacer());
            var type = new Label(header?.Category ?? node.ModelType.Name);
            type.AddToClassList("bp-kind");
            row.Add(type);
            return row;
        }

        private bool wasTracing;
        private VisualElement activePing;

        // 在按下时读取系统双击次数，仍由 Button 判断松开时是否属于一次有效点击。
        internal static void BindNavigation(Button button, Action<bool> navigate)
        {
            bool twice = false;
            button.RegisterCallback<PointerDownEvent>(evt => twice = evt.button == 0 && evt.clickCount == 2, TrickleDown.TrickleDown);
            button.clickable.clickedWithEventInfo += evt =>
            {
                bool select = twice && (evt is IPointerEvent || evt is IMouseEvent);
                twice = false;
                navigate(select);
            };
        }

        internal void BindNodeLink(Button button, Func<long?> target, string missingMessage = null)
        {
            BindNavigation(button, select =>
            {
                if (window.SelectionTools != this || !(target() is long id)) return;
                if (!window.PingNode(id))
                {
                    if (missingMessage != null) window.ShowNotification(new GUIContent(missingMessage));
                    return;
                }
                if (!select) return;
                var graph = window.GraphView;
                var view = graph.GetNodeView(id);
                window.Variables.ClearVariableSelection();
                graph.ClearSelection();
                graph.AddToSelection(view);
                window.Panels.ShowInspectorPage();
            });
        }

        internal bool PingNode(long id)
        {
            var graph = window.GraphView;
            if (graph == null || !graph.NodeViews.TryGetValue(id, out var view) || view.nodeBorder == null) return false;
            // 直接平移画布，保留缩放、选择状态和变量检查器。
            var center = graph.WorldToLocal(view.nodeBorder.worldBound.center);
            var offset = graph.contentRect.center - center;
            graph.UpdateViewTransform(graph.viewTransform.position + (Vector3)offset, graph.viewTransform.scale);
            Flash(view.nodeBorder);
            return true;
        }

        internal void ClearPing()
        {
            activePing?.RemoveFromHierarchy();
            activePing = null;
        }

        private void Flash(VisualElement border)
        {
            // 临时描边跟随节点移动，不参与布局、鼠标命中或选中状态。
            ClearPing();
            var ping = new VisualElement { name = "ReferencePing", pickingMode = PickingMode.Ignore };
            ping.AddToClassList("gp-reference-ping");
            border.Add(ping);
            activePing = ping;
            ping.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                if (activePing == ping) activePing = null;
            });
            double start = EditorApplication.timeSinceStartup;
            ping.schedule.Execute(() =>
            {
                float elapsed = (float)(EditorApplication.timeSinceStartup - start);
                float fade = Mathf.InverseLerp(.12f, .8f, elapsed);
                if (fade < 1f)
                {
                    ping.style.opacity = 1f - Mathf.SmoothStep(0f, 1f, fade);
                    return;
                }
                ping.RemoveFromHierarchy();
                if (activePing == ping) activePing = null;
            }).Every(16);
        }

    }
}
#endif
