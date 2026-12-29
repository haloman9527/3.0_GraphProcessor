#if UNITY_EDITOR
using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor.Editors
{
    public sealed class GraphViewContext : IDisposable
    {
        public PropertyEditorRegistry Editors { get; set; } = PropertyEditorRegistry.Default;
        public BaseGraphWindow graphWindow { get; }
        public GraphEditSession Session { get; }
        private readonly Dictionary<(BaseNodeProcessor,string), Action<object>> bindings = new Dictionary<(BaseNodeProcessor,string), Action<object>>();
        private bool disposed;
        private IGraphValuePreview preview;

        // 临时样本没有所属图，使用当前窗口的注册表补全参数定义。
        internal GraphNodeRegistry.Definition ResolveDefinition(BaseNodeProcessor node) =>
            node.Definition ?? (node.Owner ?? Session.Graph)?.NodeDefinitions?.Find(node.ModelType);

        // 按节点分发，避免每个端口都监听会话的全局通知。
        private readonly Dictionary<long, Action<GraphChangeSet>> listeners = new Dictionary<long, Action<GraphChangeSet>>();
        internal void Watch(long id, Action<GraphChangeSet> callback)
        {
            listeners.TryGetValue(id, out var handlers);
            listeners[id] = handlers + callback;
        }
        internal void Unwatch(long id, Action<GraphChangeSet> callback)
        {
            if (!listeners.TryGetValue(id, out var handlers)) return;
            handlers -= callback;
            if (handlers == null) listeners.Remove(id);
            else listeners[id] = handlers;
        }

        // 节点和检查器共用本轮预览结果。
        internal void Preview(PortProcessor output, UnityEngine.UIElements.Label label)
        {
            preview ??= GraphValuePreview.Create(Session.Graph);
            if (preview == null)
            {
                label.text = "—";
                label.tooltip = "当前图未配置预览服务";
                label.RemoveFromClassList("gp-error");
                return;
            }
            bool success = preview.TryPreview(output, out object value);
            label.text = success ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) : "—";
            label.tooltip = success ? label.text : preview.LastError;
            label.EnableInClassList("gp-error", !success && !preview.PreviewRequiresRuntime);
        }

        public GraphViewContext(BaseGraphWindow window, GraphEditSession session)
        {
            graphWindow = window;
            Session = session;
            Session.HistoryChanged += UpdateDirty;
            Session.Changed += Refresh;
            Session.NotificationFailed += OnNotificationFailed;
        }

        private void OnNotificationFailed(Exception error) => UnityEngine.Debug.LogException(error);
        private void UpdateDirty() => graphWindow.SetHasUnsavedChanges(Session.IsDirty);
        internal void Dirty()
        {
            if (!disposed) Session.MarkExternalChange();
        }
        private void Refresh(GraphChangeSet change)
        {
            preview?.InvalidatePreview(Session.Graph, change);
            if (change.FullRefresh)
            {
                foreach (var refresh in new List<Action<GraphChangeSet>>(listeners.Values)) Session.Dispatch(refresh, change);
            }
            else
            {
                foreach (var id in change.AffectedNodes)
                    if (listeners.TryGetValue(id, out var refresh)) Session.Dispatch(refresh, change);
            }
            if (bindings.Count == 0) return;
            foreach (var pair in new List<KeyValuePair<(BaseNodeProcessor,string), Action<object>>>(bindings))
            {
                var (node, name) = pair.Key;
                if (change.HasDirectChange(node.ID) && Session.Graph.Nodes.TryGetValue(node.ID, out var active) && node == active)
                {
                    try { pair.Value(ResolveDefinition(node).Find(name).Read(node.Model)); }
                    catch (Exception error) { Session.ReportNotificationFailure(error); }
                }
            }
        }
        internal void ClearBindings() => bindings.Clear();
        public void Dispose()
        {
            disposed = true;
            Session.NotificationFailed -= OnNotificationFailed;
            ClearBindings();
            listeners.Clear();
            Session.HistoryChanged -= UpdateDirty;
            Session.Changed -= Refresh;
        }

        public void SetParameter(BaseNodeProcessor node, string name, object value, Action<object> refresh = null)
        {
            if (disposed) throw new ObjectDisposedException(nameof(GraphViewContext));
            if (graphWindow.IsReadOnlyProjection) throw new InvalidOperationException("只读图不支持编辑。");
            var graph = Session.Graph;
            if (!graph.Nodes.TryGetValue(node.ID, out var active) || active != node)
                throw new ArgumentException("节点不属于当前可编辑图。");
            var parameter = ResolveDefinition(node)?.Find(name) ?? throw new ArgumentException("参数未注册。");
            var after = parameter.Normalize(value);
            if (refresh != null) bindings[(node,name)] = refresh;
            var result = Session.Execute(new GraphEdit { op = "set", id = GraphWorkflow.Id(node.ID), parameter = name, value = after });
            if (result.Graph == null) throw new ArgumentException(result.Report.issues[0].message);
        }

        internal void Disconnect(BaseConnectionProcessor edge)
        {
            if (disposed) throw new ObjectDisposedException(nameof(GraphViewContext));
            if (!graphWindow.IsProjection && edge != null && edge.Owner == Session.Graph)
                Do(new RemoveElementsCommand(Session.Graph, new IGraphElementProcessor[] { edge }));
        }

        public GraphEditResult Apply(IReadOnlyList<GraphEdit> edits)
        {
            if (disposed) throw new ObjectDisposedException(nameof(GraphViewContext));
            if (graphWindow.IsReadOnlyProjection) throw new InvalidOperationException("只读图不支持编辑。");
            if (Session.Graph.NodeDefinitions == null) throw new InvalidOperationException("当前图未声明节点注册表。");
            return Session.Execute(edits, graph => graph.Validate());
        }

        public void Do(Action execute, Action undo) => Do(new Atom.CommandService.ActionCommand(execute, undo));
        public void Do(Action execute, Action redo, Action undo)
        {
            bool initial = true;
            Do(() => { (initial ? execute : redo)(); initial = false; }, undo);
        }
        public CommandResult Do(ICommand command)
        {
            if (disposed) throw new ObjectDisposedException(nameof(GraphViewContext));
            if (graphWindow.IsReadOnlyProjection) throw new InvalidOperationException("只读图不支持编辑。");
            var result = Session.Execute(command);
            if (result.IsFailure && result.Issues.Count != 0 && graphWindow)
                graphWindow.ShowNotification(new UnityEngine.GUIContent(result.Issues[0].Message));
            return result;
        }

    }
}
#endif
