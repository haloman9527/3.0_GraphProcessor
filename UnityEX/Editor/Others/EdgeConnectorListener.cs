#region 注 释
/***
 *
 *  Title:
 *  
 *  Description:
 *  
 *  Date:
 *  Version:
 *  Writer: 半只龙虾人
 *  Github: https://github.com/haloman9527
 *  Blog: https://www.haloman.net/
 *
 */
#endregion
#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor.Experimental.GraphView;

namespace Atom.GraphProcessor.Editors
{
    public class EdgeConnectorListener : IEdgeConnectorListener
    {
        private BaseGraphView activePreviewGraphView;

        public void OnStartEdgeDragging(Port draggedPort)
        {
            if (draggedPort is BasePortView portView)
            {
                activePreviewGraphView = portView.GraphView;
                activePreviewGraphView?.ShowPortCompatibilityPreview(portView);
            }
        }

        public void OnStopEdgeDragging()
        {
            activePreviewGraphView?.ClearPortCompatibilityPreview();
            activePreviewGraphView = null;
        }

        /// <summary> 拖拽到符合条件的接口上松开时触发 </summary>
        public virtual void OnDrop(GraphView graphView, Edge edge)
        {
            if (!(graphView is BaseGraphView graph) || edge == null)
                return;
            graph.ClearPortCompatibilityPreview();
            var output = edge.output as BasePortView;
            var input = edge.input as BasePortView;
            var oldConnection = edge.userData as BaseConnectionProcessor;
            if (oldConnection != null)
                RestoreEdge(graph, oldConnection);

            if (!graph.CanDrop(output, input))
            {
                graph.Context.graphWindow.ShowNotification(new GUIContent("端口不兼容，原连接已保留"));
                return;
            }
            var from = output.ViewModel;
            var to = input.ViewModel;
            foreach (var existing in from.Connections)
            {
                if (existing.ToPort == to)
                    return;
            }
            var match = BaseGraphProcessor.PortCompatibility(from, to);
            if (match.Kind == PortConversionKind.Explicit)
            {
                var menu = new UnityEditor.GenericMenu();
                var window = graph.Context.graphWindow;
                var revision = graph.Context.Session.Revision;
                var start = graph.contentViewContainer.WorldToLocal(output.Connector.worldBound.center);
                var end = graph.contentViewContainer.WorldToLocal(input.Connector.worldBound.center);
                var center = (start + end) * .5f;
                var bounds = new Rect(center.x - 130, center.y - 50, 260, 100);
                // 两端间距不足时，向下寻找第一个不遮挡现有节点的区域。
                var occupied = new System.Collections.Generic.List<Rect>();
                foreach (var view in graph.NodeViews.Values)
                {
                    var size = GraphPreviewController.MeasureNode(view);
                    var pos = view.ViewModel.Position;
                    occupied.Add(new Rect(pos.x - 20, pos.y - 20, size.x + 40, size.y + 40));
                }
                occupied.Sort((a, b) => a.yMin.CompareTo(b.yMin));
                foreach (var box in occupied) if (bounds.Overlaps(box)) bounds.y = box.yMax;
                var position = new InternalVector2Int(Mathf.RoundToInt(bounds.x), Mathf.RoundToInt(bounds.y));
                foreach (var choice in match.Choices)
                    menu.AddItem(new GUIContent(choice.Label, choice.Id), false, () =>
                    {
                        if (!window || window.GraphView != graph || graph.Context.Session.Revision != revision) return;
                        try { graph.Context.Do(PortConversionProcessor.Insert(from, to, choice.Id, position, oldConnection)); }
                        catch (System.ArgumentException e) { window.ShowNotification(new GUIContent(e.Message)); }
                    });
                menu.ShowAsContext();
                return;
            }
            if (oldConnection != null)
                graph.Context.Do(new ReconnectCommand(graph.ViewModel, oldConnection, from, to));
            else
                graph.Context.Do(new ConnectCommand(graph.ViewModel, from, to));
        }

        // 拖动已有边时，GraphView 先从原端口和画布摘下视图，命令执行前按原模型恢复。
        private static void RestoreEdge(BaseGraphView graph, BaseConnectionProcessor connection)
        {
            if (connection.Owner != graph.ViewModel || !graph.ConnectionViews.TryGetValue(connection, out var view))
                return;
            var from = graph.NodeViews[connection.FromNodeID].PortViews[connection.FromPortName];
            var to = graph.NodeViews[connection.ToNodeID].PortViews[connection.ToPortName];
            view.output = from;
            view.input = to;
            from.Connect(view);
            to.Connect(view);
            if (view.parent == null)
                graph.AddElement(view);
        }

        /// <summary> 拖到空白松开时触发 </summary>
        public void OnDropOutsidePort(Edge edge, Vector2 position)
        {
            (edge.output as BasePortView)?.GraphView?.ClearPortCompatibilityPreview();
            (edge.input as BasePortView)?.GraphView?.ClearPortCompatibilityPreview();

            var output = edge.output as BasePortView;
            var input = edge.input as BasePortView;
            var sourcePort = output ?? input;
            if (sourcePort == null)
                return;

            if (sourcePort.GraphView == null)
                return;

            var graph = sourcePort.GraphView;
            if (edge.userData is BaseConnectionProcessor existing)
            {
                // Unity 会在此回调结束后清空两端并移除候选边，因此延后一帧恢复。
                graph.schedule.Execute(() => RestoreEdge(graph, existing));
                return;
            }

            var window = graph.Context.graphWindow;
            graph.OpenNodeMenuForPort(sourcePort, window.position.position + window.rootVisualElement.WorldToLocal(position));
        }
    }
}
#endif
