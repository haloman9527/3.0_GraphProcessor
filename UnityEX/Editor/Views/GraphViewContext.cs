#if UNITY_EDITOR
using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor.Editors
{
    public sealed class GraphViewContext : IDisposable
    {
        public BaseGraphWindow graphWindow { get; }
        public GraphEditSession Session { get; }
        public ICommandService CommandService => Session;
        private readonly Dictionary<(BaseNodeProcessor,string), Action<object>> bindings = new Dictionary<(BaseNodeProcessor,string), Action<object>>();
        private bool outsideHistory;
        private GraphEvaluationContext preview;

        // 会话先开启新一轮，再由节点和检查器共用该轮计算缓存。
        internal void Preview(PortProcessor output, UnityEngine.UIElements.Label label)
        {
            preview ??= GraphEvaluationContext.CreatePreview();
            bool success = preview.TryPreview(output, out object value);
            label.text = success ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) : "—";
            label.tooltip = success ? label.text : preview.LastError;
            label.EnableInClassList("gp-error", !success);
        }

        public GraphViewContext(BaseGraphWindow window, GraphEditSession session)
        {
            graphWindow = window;
            Session = session;
            Session.HistoryChanged += UpdateDirty;
            Session.Changed += Refresh;
        }

        private void UpdateDirty() => graphWindow.SetHasUnsavedChanges(outsideHistory || Session.IsDirty);
        internal void Dirty()
        {
            if (Session.IsApplying) return;
            outsideHistory = true;
            UpdateDirty();
        }
        internal void Saved()
        {
            outsideHistory = false;
            Session.MarkSaved();
        }
        private void Refresh(GraphChangeSet change)
        {
            preview?.BeginRound();
            foreach (var pair in new List<KeyValuePair<(BaseNodeProcessor,string), Action<object>>>(bindings))
            {
                var (node, name) = pair.Key;
                if (Session.Graph.Nodes.TryGetValue(node.ID, out var active) && node == active)
                    pair.Value(((IGraphProfile)Session.Graph).Registry.Find(node.ModelType).Find(name).Read(node.Model));
            }
        }
        internal void ClearBindings() => bindings.Clear();
        public void Dispose()
        {
            ClearBindings();
            Session.HistoryChanged -= UpdateDirty;
            Session.Changed -= Refresh;
        }

        public void SetParameter(BaseNodeProcessor node, string name, object value, Action<object> refresh = null)
        {
            var graph = Session.Graph;
            if (!graph.Nodes.TryGetValue(node.ID, out var active) || active != node || !(graph is IGraphProfile profile))
                throw new ArgumentException("节点不属于当前可编辑图。");
            var parameter = profile.Registry.Find(node.ModelType)?.Find(name) ?? throw new ArgumentException("参数未注册。");
            var after = parameter.Normalize(value);
            if (refresh != null) bindings[(node,name)] = refresh;
            var result = Session.Execute(new GraphEdit { op = "set", id = GraphWorkflow.Id(node.ID), parameter = name, value = after });
            if (result.Graph == null) throw new ArgumentException(result.Report.issues[0].message);
        }

        internal void Disconnect(BaseConnectionProcessor edge)
        {
            if (edge != null && edge.Owner == Session.Graph)
                Do(new RemoveElementsCommand(Session.Graph, new IGraphElementProcessor[] { edge }));
        }

        public GraphEditResult Apply(IReadOnlyList<GraphEdit> edits)
        {
            if (!(Session.Graph is IGraphProfile)) throw new InvalidOperationException("当前图未声明节点注册表。");
            return Session.Execute(edits, graph => ((IGraphProfile)graph).Validate(false));
        }

        public void Do(Action execute, Action undo) => Do(new Atom.CommandService.ActionCommand(execute, undo));
        public void Do(Action execute, Action redo, Action undo)
        {
            bool initial = true;
            Do(() => { (initial ? execute : redo)(); initial = false; }, undo);
        }
        public CommandResult Do(ICommand command)
        {
            var result = Session.Execute(command);
            if (result.IsFailure && result.Issues.Count != 0 && graphWindow)
                graphWindow.ShowNotification(new UnityEngine.GUIContent(result.Issues[0].Message));
            return result;
        }

        // 兼容旧调用方。每个手势显式提交，不再依赖帧结束。
        public void FrameEnd() { }
    }
}
#endif
