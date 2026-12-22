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
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    [ViewModel(typeof(BaseGraph))]
    public partial class BaseGraphProcessor : ViewModel
    {
        /// <summary>
        /// Graph数据
        /// </summary>
        private BaseGraph m_Model;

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
        public virtual BaseGraphProcessor CreatePreviewProcessor(BaseGraph model)
        {
            var constructor = GetType().GetConstructor(new[] { model.GetType() });
            if (constructor == null) throw new System.InvalidOperationException($"{GetType().Name} 需要重写 CreatePreviewProcessor。");
            return (BaseGraphProcessor)constructor.Invoke(new object[] { model });
        }

        public BaseGraphProcessor(BaseGraph model)
        {
            if (model == null)
                throw new ArgumentNullException(nameof(model));

            m_Model = model;
            m_ModelType = model.GetType();
            m_Model.pan = m_Model.pan == default ? InternalVector2Int.zero : m_Model.pan;
            m_Model.zoom = m_Model.zoom == 0 ? 1 : m_Model.zoom;
            // notes 在 BaseGraph 中已初始化，此处保持防御性空检查与 nodes/connections 对齐
            if (m_Model.nodes == null) m_Model.nodes = new List<BaseNode>();
            if (m_Model.connections == null) m_Model.connections = new List<BaseConnection>();
            if (m_Model.variables == null) m_Model.variables = new List<GraphVariable>();
            if (m_Model.groups == null) m_Model.groups = new List<Group>();
            if (m_Model.notes == null) m_Model.notes = new List<StickyNote>();

            m_GraphEvents = new GraphEvents();
            m_Events = new EventStation<string>();
            m_Blackboard = new BlackboardProcessor<string>(new Blackboard<string>(), new EventStation<string>());
            m_Diagnostics = new List<string>(16);

            IndexVariables();
            UpgradeNodes();
            BeginInitNodes();
            BeginInitConnections();
            EndInitConnections();
            EndInitNodes();
            InitGroups();
            InitNotes();
            HasUnresolvedIssues = m_Diagnostics.Count != 0;
        }

        public BaseGraph Model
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
            set => SetFieldValue(ref Model.pan, value, nameof(BaseGraph.pan));
        }

        public float Zoom
        {
            get => Model.zoom;
            set => SetFieldValue(ref Model.zoom, value, nameof(BaseGraph.zoom));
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
        public bool HasUnresolvedIssues { get; private set; }

        public virtual GraphValidationResult ValidateModel()
        {
            var result = GraphValidationUtil.Validate(m_Model);
            ValidateLiveGraph(result);
            if (m_Model.variables?.Count > 0 && !GraphCapabilities.AllowsVariables(this))
                result.Add("[UnsupportedVariables] 当前图不支持黑板变量。");
            if (!GraphCapabilities.AllowsVariables(this, true) && m_Model.nodes?.Exists(n => n is GraphVariableNode link && link.write) == true)
                result.Add("[UnsupportedWrite] 当前图不支持变量写入。");
            return result;
        }

        private void ValidateLiveGraph(GraphValidationResult result)
        {
            if (Model.nodes == null || Model.connections == null || Model.nodes.Count != Nodes.Count || Model.connections.Count != Connections.Count)
            {
                result.Add("[GraphMismatch] 工作模型和处理器的节点或连线数量不一致。");
                return;
            }
            var outgoing = new HashSet<BaseConnectionProcessor>();
            var incoming = new HashSet<BaseConnectionProcessor>();
            for (int i = 0; i < Model.nodes.Count; i++)
            {
                var model = Model.nodes[i];
                if (model == null || !Nodes.TryGetValue(model.id, out var node) || node.Owner != this ||
                    node.Index != i || !ReferenceEquals(node.Model, model))
                {
                    result.Add($"[NodeMismatch] 节点索引 {i} 与处理器不一致。");
                    continue;
                }
                if (model is GraphVariableNode link && (string.IsNullOrEmpty(link.variableId) ||
                    !variableUsers.TryGetValue(link.variableId, out var users) || !users.Contains(node) ||
                    node.GetPort("Value")?.PortType != GraphVariable.TypeOf(link.kind) || node.GetPort("Value")?.Direction.IsInput() != link.write))
                    result.Add($"[VariableMismatch] 节点 #{model.id} 的变量索引或端口不一致。");
                int pinCount = 0;
                foreach (var port in node.Ports.Values)
                {
                    if (port.IsVariablePin) pinCount++;
                    bool input = port.Direction.IsInput();
                    foreach (var edge in port.Connections)
                        if (edge == null || (input ? edge.ToPort : edge.FromPort) != port || !(input ? incoming : outgoing).Add(edge))
                            result.Add($"[PortMismatch] 节点 #{model.id} 的端口 {port.Name} 存在重复或失效的连线。");
                }
                if ((model.pins?.Count ?? 0) != pinCount || model.pins?.Exists(id => string.IsNullOrEmpty(id) || node.GetPort(id)?.IsVariablePin != true) == true)
                    result.Add($"[PinMismatch] 节点 #{model.id} 的可变端口无法完整保存。");
            }
            for (int i = 0; i < Connections.Count; i++)
            {
                var edge = Connections[i];
                var raw = Model.connections[i];
                if (raw == null || edge.Owner != this || !ReferenceEquals(edge.Model, raw) || !incoming.Remove(edge) || !outgoing.Remove(edge) ||
                    raw.fromNode != edge.FromNode.ID || raw.toNode != edge.ToNode.ID || raw.fromPort != edge.FromPort.Name || raw.toPort != edge.ToPort.Name)
                    result.Add($"[ConnectionMismatch] 连线索引 {i} 的模型或端点不一致。");
            }
            if (incoming.Count != 0 || outgoing.Count != 0) result.Add("[PortMismatch] 端口持有未登记的连线。");
        }

        public GraphValidationResult RepairModel()
        {
            GraphEditSession.RequireWrite(this);
            var result = GraphValidationUtil.Repair(m_Model);
            AppendDiagnostics(result.Messages);
            return result;
        }

        internal void ReportDiagnostic(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return;
            if (m_Reported.Add(message)) m_Diagnostics.Add(message);
        }

        internal void AppendDiagnostics(IEnumerable<string> messages)
        {
            if (messages == null)
                return;

            foreach (var message in messages)
            {
                ReportDiagnostic(message);
            }
        }
    }
}
