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

using System;
using System.Linq;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    [ViewModel(typeof(GraphData))]
    public partial class BaseGraphProcessor : ViewModel
    {
        protected override void DispatchNotification(System.Action action) => GraphEditSession.Publish(this, action);

        /// <summary>
        /// Graph数据
        /// </summary>
        private Graph m_Model;

        // 只提供节点声明的图无需实现文档交换或执行接口。
        public virtual GraphNodeRegistry NodeDefinitions { get; }

        /// <summary>
        /// Graph数据Type
        /// </summary>
        private Type m_ModelType;

        /// <summary>
        /// Graph的操作事件
        /// </summary>
        private GraphEvents m_GraphEvents;

        /// <summary>
        /// 自定义事件
        /// </summary>
        private EventStation<string> m_Events;

        /// <summary>
        /// 黑板
        /// </summary>
        private BlackboardProcessor<string> m_Blackboard;

        /// <summary>
        /// 图加载/修复诊断信息
        /// </summary>
        private List<string> m_Diagnostics;
        private readonly HashSet<string> m_Reported = new HashSet<string>();

        // 由当前宿主创建预览，避免同一数据类在不同宿主中被工厂解析成另一种处理器。
        // 依赖运行时注册表或其他构造参数的宿主应重写此方法并传递相同的配置。
        public virtual BaseGraphProcessor CreatePreviewProcessor(Graph model)
        {
            var constructor = GetType().GetConstructor(new[] { model.GetType() });
            if (constructor == null) throw new System.InvalidOperationException($"{GetType().Name} 需要重写 CreatePreviewProcessor。");
            return (BaseGraphProcessor)constructor.Invoke(new object[] { model });
        }

        internal BaseGraphProcessor ValidationCopy()
        {
            var model = GraphRuntimeUtil.Clone(Model);
            var copy = CreatePreviewProcessor(model);
            if (copy == null || copy.GetType() != GetType() || !ReferenceEquals(copy.Model, model) ||
                !ReferenceEquals(copy.NodeDefinitions, NodeDefinitions) || copy.ModelType != ModelType ||
                copy.Nodes.Count != Nodes.Count || copy.Connections.Count != Connections.Count)
                throw new InvalidOperationException("无法创建与当前图一致的校验副本。");
            return copy;
        }

        // 生命周期回调可以读取图和维护自身订阅，不能借用外层命令的写权限。
        internal bool InLifecycle { get; private set; }
        internal readonly struct LifecycleScope : IDisposable
        {
            private readonly BaseGraphProcessor graph;
            internal LifecycleScope(BaseGraphProcessor graph)
            {
                if (graph.InLifecycle) throw new InvalidOperationException("禁止嵌套执行图生命周期回调。");
                this.graph = graph;
                graph.InLifecycle = true;
            }
            public void Dispose() => graph.InLifecycle = false;
        }

        public BaseGraphProcessor(Graph model) : this(model, null) { }

        protected BaseGraphProcessor(Graph model, GraphNodeRegistry definitions)
        {
            NodeDefinitions = definitions;
            if (model == null)
                throw new ArgumentNullException(nameof(model));

            if (GraphEditSession.Find(model) != null) throw new InvalidOperationException("工作图已有活动会话，请使用独立副本。");
            m_Model = model;
            m_ModelType = model.data?.GetType() ?? typeof(GraphData);
            m_Model.pan = m_Model.pan == default ? InternalVector2Int.zero : m_Model.pan;
            m_Model.zoom = m_Model.zoom == 0 ? 1 : m_Model.zoom;
            // notes 在 Graph 中已初始化，此处保持防御性空检查与 nodes/connections 对齐
            if (m_Model.nodes == null) m_Model.nodes = new List<GraphNode>();
            if (m_Model.connections == null) m_Model.connections = new List<GraphConnection>();
            if (m_Model.variables == null) m_Model.variables = new List<GraphVariable>();
            if (m_Model.groups == null) m_Model.groups = new List<Group>();
            if (m_Model.notes == null) m_Model.notes = new List<StickyNote>();

            m_GraphEvents = new GraphEvents(this);
            m_Events = new EventStation<string>();
            m_Blackboard = new BlackboardProcessor<string>(new Blackboard<string>(), new EventStation<string>());
            m_Diagnostics = new List<string>(16);

            PortConverterRegistry.Global.Freeze();
            NodeDefinitions?.Freeze();
            IndexVariables();
            if (model.data == null) ReportDiagnostic("[MissingGraph] 图业务数据缺失，禁止覆盖。");
            BeginInitNodes();
            BeginInitConnections();
            EndInitConnections();
            EndInitNodes();
            InitGroups();
            InitNotes();
            loadErrors = m_Diagnostics.Count != 0;
            if (HasInputConditions) foreach (var node in Nodes.Values) node.RefreshConditions();
        }

        public Graph Model
        {
            get { return m_Model; }
        }

        public Type ModelType
        {
            get { return m_ModelType; }
        }

        public InternalVector2Int Pan
        {
            get => Model.pan;
            set { GraphEditSession.RequireWrite(this); SetFieldValue(ref Model.pan, value, nameof(Graph.pan)); }
        }

        public float Zoom
        {
            get => Model.zoom;
            set { GraphEditSession.RequireWrite(this); SetFieldValue(ref Model.zoom, value, nameof(Graph.zoom)); }
        }

        public GraphEvents GraphEvents
        {
            get { return m_GraphEvents; }
        }

        public EventStation<string> Events
        {
            get { return m_Events; }
        }

        public BlackboardProcessor<string> Blackboard
        {
            get { return m_Blackboard; }
        }

        public IReadOnlyList<string> Diagnostics
        {
            get { return m_Diagnostics; }
        }

        // 仅加载阶段的损坏记录阻止覆盖，运行期的求值错误不影响保存。
        private readonly bool loadErrors;
        public bool HasUnresolvedIssues => loadErrors || quarantined.Count != 0 || detachedPorts.Count != 0;

        public virtual GraphValidationResult ValidateModel()
        {
            var result = GraphValidationUtil.Validate(m_Model);
            foreach (var port in detachedPorts)
                result.Add($"[MissingPort] 节点 #{port.Owner.ID} 的端口 {port.Name} 尚未绑定。", port.Owner.ID, port.Name);
            foreach (var link in quarantined)
                result.Add(link.QuarantineReason, link.ToNodeID, link.ToPortName);
            ValidateLiveGraph(result);
            if (Model.groups == null || Model.groups.Count != Groups.GroupMap.Count || Model.groups.Exists(item =>
                item == null || !Groups.GroupMap.TryGetValue(item.id, out var group) || group.Model != item || group.Owner != this ||
                item.nodes == null || item.nodes.Exists(id => !Groups.NodeGroupMap.TryGetValue(id, out var mapped) || mapped != group)) ||
                Model.groups.Sum(item => item.nodes.Count) != Groups.NodeGroupMap.Count)
                result.Add("[GroupMismatch] 分组索引与工作模型不一致。");
            if (Model.notes == null || Model.notes.Count != Notes.Count || Model.notes.Exists(item =>
                item == null || !Notes.TryGetValue(item.id, out var note) || note.Model != item || note.Owner != this))
                result.Add("[NoteMismatch] 便签索引与工作模型不一致。");
            if (m_Model.variables?.Count > 0 && !GraphCapabilities.AllowsVariables(this))
                result.Add("[UnsupportedVariables] 当前图不支持黑板变量。");
            return result;
        }

        private void ValidateLiveGraph(GraphValidationResult result)
        {
            if (Model.nodes == null || Model.connections == null || Model.nodes.Count != Nodes.Count || Model.connections.Count != Connections.Count + quarantined.Count)
            {
                result.Add("[GraphMismatch] 工作模型和处理器的节点或连线数量不一致。");
                return;
            }
            if (Model.data?.GetType() != ModelType) result.Add("[MissingGraph] 图业务数据与处理器不一致。");
            var outgoing = new HashSet<BaseConnectionProcessor>(m_Connections.Count);
            var incoming = new HashSet<BaseConnectionProcessor>(m_Connections.Count);
            for (int i = 0; i < Model.nodes.Count; i++)
            {
                var model = Model.nodes[i];
                if (model == null || !m_Nodes.TryGetValue(model.id, out var node) || node.Owner != this ||
                    node.Index != i || !ReferenceEquals(node.Record, model) || !node.IsReadOnly && !ReferenceEquals(node.Model, model.data))
                {
                    result.Add($"[NodeMismatch] 节点索引 {i} 与处理器不一致。");
                    continue;
                }
                var identityError = IdentityError(model);
                if (identityError != null || node.IsReadOnly)
                {
                    result.Add(identityError ?? $"[MissingNode] #{model.id} 身份已变化，请重新加载。", model.id);
                    continue;
                }
                (node.Definition ?? NodeDefinitions?.Find(node.ModelType))?.ValidateParameters(model, result);
                var rule = GraphCapabilities.Rule(this, model.data);
                if (rule != null)
                {
                    if (!rule.Accepts(this, model.data)) result.Add($"[NodeRejected] 节点 #{model.id} 不符合当前图的节点约束。", model.id);
                    rule.Validate?.Invoke(this, node, result);
                }

                foreach (var port in node.PortValues)
                {
                    bool input = port.Direction.IsInput();
                    foreach (var edge in port.m_Connections)
                        if (edge == null || (input ? edge.ToPort : edge.FromPort) != port || !(input ? incoming : outgoing).Add(edge))
                            result.Add($"[PortMismatch] 节点 #{model.id} 的端口 {port.Name} 存在重复或失效的连线。");
                }
                if (!node.HasConsistentPorts(this))
                    result.Add($"[PortMismatch] 节点 #{model.id} 的端口、顺序、所属节点或类型与快照不一致。", model.id);
            }
            if (quarantined.Count != 0) return;
            for (int i = 0; i < m_Connections.Count; i++)
            {
                var edge = m_Connections[i];
                var raw = Model.connections[i];
                if (edge == null || raw == null || raw.id <= 0 || !connectionIds.Contains(raw.id) || !ValidConnectionData(raw) || edge.Owner != this || !ReferenceEquals(edge.Model, raw) || !incoming.Remove(edge) || !outgoing.Remove(edge) ||
                    !IsActivePort(edge.FromPort) || !IsActivePort(edge.ToPort) || !TryValidateConnection(edge.FromPort, edge.ToPort, out _) ||
                    raw.fromNode != edge.FromNode.ID || raw.toNode != edge.ToNode.ID || raw.fromPort != edge.FromPort.Name || raw.toPort != edge.ToPort.Name)
                    result.Add($"[ConnectionMismatch] 连线索引 {i} 的模型或端点不一致。");
            }
            if (incoming.Count != 0 || outgoing.Count != 0) result.Add("[PortMismatch] 端口持有未登记的连线。");
        }

        internal readonly Dictionary<string, (string node, string port)> DiagnosticTargets = new Dictionary<string, (string, string)>();
        private void ReportConnectionIssue(string message, GraphConnection edge)
        {
            if (Nodes.ContainsKey(edge.toNode)) DiagnosticTargets[message] = (GraphWorkflow.Id(edge.toNode), edge.toPort);
            else if (Nodes.ContainsKey(edge.fromNode)) DiagnosticTargets[message] = (GraphWorkflow.Id(edge.fromNode), edge.fromPort);
            ReportDiagnostic(message);
        }

        public void ReportDiagnostic(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return;
            if (m_Reported.Add(message)) m_Diagnostics.Add(message);
        }
    }
}
