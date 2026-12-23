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
    public partial class BaseGraphProcessor
    {
        #region Fields

        private Dictionary<long, BaseNodeProcessor> m_Nodes;
        private Dictionary<GraphNodeData, BaseNodeProcessor> nodesByData;

        internal BaseNodeProcessor FindNode(GraphNodeData data) =>
            data != null && nodesByData.TryGetValue(data, out var node) && !node.IsReadOnly ? node : null;

        #endregion

        #region Properties
        
        public IReadOnlyDictionary<long, BaseNodeProcessor> Nodes
        {
            get { return m_Nodes; }
        }

        #endregion

        // 所有入口在解析连线之前装配定义，保留原有 ViewModel 和动态端口。
        public BaseNodeProcessor CreateProcessor(GraphNode record)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            if (Nodes.TryGetValue(record.id, out var existing) && ReferenceEquals(existing.Record, record) ||
                record.data != null && nodesByData.ContainsKey(record.data))
                throw new InvalidOperationException("节点记录或业务数据已挂载，请使用独立副本。");
            // 装配端口会更新快照，跨图误用的记录必须在装配前拒绝。缺失脚本仍允许只读展示。
            var error = IdentityError(record);
            if (record.data != null && error != null) throw new InvalidOperationException(error);
            return CreateProcessor(record, null, error);
        }

        private BaseNodeProcessor CreateProcessor(GraphNode record, HashSet<(long, string)> linked, string error)
        {
            GraphEditSession.RequireRecordAvailable(record);
            BaseNodeProcessor processor;
            if (error != null)
            {
                processor = new BaseNodeProcessor(record, readOnly: true)
                {
                    Title = "缺失节点 · " + record.typeKey, TitleColor = new InternalColor(.84f, .32f, .22f),
                    Tooltip = error
                };
            }
            else
            {
                processor = CreateDataProcessor(record);
                processor.ApplyDefinition(NodeDefinitions?.Find(processor.ModelType));
            }
            processor.BindPorts(this, linked);
            processor.AssemblySource = assemblySource;
            return processor;
        }

        private BaseNodeProcessor CreateDataProcessor(GraphNode record)
        {
            var create = GraphCapabilities.Rule(this, record.data)?.Create;
            BaseNodeProcessor processor;
            if (create != null) processor = create(this, record);
            else
            {
                var type = ViewModelFactory.GetViewModelType(record.data.GetType()) ?? typeof(BaseNodeProcessor);
                processor = (BaseNodeProcessor)Activator.CreateInstance(type, record);
            }
            if (processor == null || !ReferenceEquals(processor.Record, record) ||
                !ReferenceEquals(processor.Model, record.data) || processor.Owner != null)
                throw new InvalidOperationException("节点工厂必须返回绑定当前记录的独立处理器。");
            // 工厂和处理器构造函数提供的固定端口由业务代码维护。
            foreach (var port in processor.Ports.Values) port.MarkManaged();
            return processor;
        }

        private readonly object assemblySource = new object();
        internal bool HasInputConditions { get; private set; }

        private void BeginInitNodes()
        {
            var linked = new HashSet<(long, string)>();
            foreach (var edge in Model.connections)
            {
                if (edge == null) continue;
                linked.Add((edge.fromNode, edge.fromPort));
                linked.Add((edge.toNode, edge.toPort));
            }
            nodesByData = new Dictionary<GraphNodeData, BaseNodeProcessor>(Model.nodes.Count, GraphRuntimeUtil.ReferenceEqualityComparer.Instance);
            this.m_Nodes = new Dictionary<long, BaseNodeProcessor>(Model.nodes.Count);
            for (var index = 0; index < Model.nodes.Count; index++)
            {
                var node = Model.nodes[index];
                if (node == null)
                {
                    ReportDiagnostic($"[MissingNode] 第 {index + 1} 条节点记录为空，已隔离。");
                    continue;
                }
                if (m_Nodes.ContainsKey(node.id) || node.data != null && nodesByData.ContainsKey(node.data))
                {
                    ReportDiagnostic($"[DuplicateNode] 第 {index + 1} 条节点 #{node.id} 身份或业务对象重复，已隔离。");
                    continue;
                }
                var error = IdentityError(node);
                if (error != null)
                {
                    DiagnosticTargets[error] = (GraphWorkflow.Id(node.id), null);
                    ReportDiagnostic(error);
                }
                var nodeProcessor = CreateProcessor(node, linked, error);
                if (nodeProcessor is PortConversionProcessor conversion && conversion.Rule == null)
                    ReportDiagnostic($"[MissingNode] #{node.id} 缺少转换规则 {((PortConversionNode)node.data).ruleId}。");
                if (nodeProcessor.InvalidPorts)
                    ReportDiagnostic($"[InvalidPort] #{node.id} 端口记录重复或无效。");
                nodeProcessor.Owner = this;
                foreach (var port in nodeProcessor.Ports.Values)
                    if (port.IsPlaceholder) detachedPorts.Add(port);
                HasInputConditions |= nodeProcessor.Definition?.HasInputConditions == true;
                nodeProcessor.Index = index;
                m_Nodes.Add(node.id, nodeProcessor);
                if (node.data != null) nodesByData.Add(node.data, nodeProcessor);
                TrackVariable(nodeProcessor, true);
            }
        }

        private void EndInitNodes()
        {
            foreach (var node in m_Nodes.Values)
            {
                node.Enable();
                node.CapturePorts();
            }
        }

        #region API

        public BaseNodeProcessor AddNode<T>(InternalVector2Int position) where T : GraphNodeData, new()
        {
            return AddNode(TypeCache<T>.TYPE, position);
        }

        public BaseNodeProcessor AddNode(Type nodeType, InternalVector2Int position)
        {
            var nodeVM = NewNode(nodeType, position);
            AddNode(nodeVM);
            return nodeVM;
        }

        public BaseNodeProcessor AddNode(GraphNode nodeData)
        {
            var nodeVM = CreateProcessor(nodeData);
            AddNode(nodeVM);
            return nodeVM;
        }

        public void AddNode(BaseNodeProcessor node) => InsertNode(node, m_Model.nodes.Count);

        internal void InsertNode(BaseNodeProcessor node, int index, bool refresh = true)
        {
            GraphEditSession.RequireWrite(this);
            if (node == null || node.Owner != null) throw new InvalidOperationException("请先从原图移除节点。");
            node.RequireEditable(this);
            if (index < 0 || index > m_Model.nodes.Count) throw new ArgumentOutOfRangeException(nameof(index));
            if (GraphCapabilities.Rule(this, node.Model) is GraphNodeRule rule && !rule.Accepts(this, node.Model))
                throw new InvalidOperationException("当前图不允许添加该节点。");
            if (nodesByData.ContainsKey(node.Model)) throw new InvalidOperationException("节点业务数据已属于当前图中的其他节点。");
            var identityError = IdentityError(node.Record);
            if (identityError != null) throw new InvalidOperationException(identityError);
            // 手工传入且已装配端口的处理器保留自己的取值和预览规则，撤销重插也不重建端口。
            if (node.Ports.Count == 0 || node.Definition != null || NodeDefinitions?.Find(node.ModelType)?.Ports.Count == 0)
                node.ApplyDefinition(NodeDefinitions?.Find(node.ModelType));
            if (!node.PortsBound) node.BindPorts(this, null);
            if (!node.HasConsistentPorts(this)) throw new InvalidOperationException("端口记录无效或实例端口类型未注册。");
            m_Nodes.Add(node.ID, node);
            nodesByData.Add(node.Model, node);
            m_Model.nodes.Insert(index, node.Record);
            node.Owner = this;
            GraphEditSession.Find(Model)?.TrackRecord(node.Record, true);
            HasInputConditions |= node.Definition?.HasInputConditions == true;
            node.InvalidateConditions();
            node.Index = index;
            if (refresh) RefreshNodeIndices(index + 1);
            node.Enable();
            node.CapturePorts();
            TrackVariable(node, true);
            ActiveChanges?.Added.Add(node.ID);
            m_GraphEvents.Publish(new AddNodeEventArgs(node));
        }

        // 索引对应原始记录位置，跳过隔离项。
        internal void RefreshNodeIndices(int start)
        {
            for (int i = start; i < Model.nodes.Count; i++)
            {
                var item = Model.nodes[i];
                if (item != null && Nodes.TryGetValue(item.id, out var current) && ReferenceEquals(current.Record, item)) current.Index = i;
            }
        }

        public void RemoveNode(long nodeId)
        {
            RemoveNode(Nodes[nodeId]);
        }

        public void RemoveNode(BaseNodeProcessor node)
        {
            RequireRemovable(node);
            RemovePreparedNode(node, true);
        }

        internal void RequireRemovable(BaseNodeProcessor node)
        {
            GraphEditSession.RequireWrite(this);
            if (node.Owner != this || !m_Nodes.TryGetValue(node.ID, out var current) || current != node)
                throw new InvalidOperationException("节点不属于此 Graph");

            node.RequireEditable();
            foreach (var edge in quarantined)
                if (edge.FromNode == node || edge.ToNode == node) throw new InvalidOperationException("请先修复节点的异常端口和连线。");
            foreach (var port in detachedPorts)
                if (port.Owner == node) throw new InvalidOperationException("请先修复节点的异常端口和连线。");
            int removedIndex = node.Index;
            if ((uint)removedIndex >= (uint)m_Model.nodes.Count || !ReferenceEquals(m_Model.nodes[removedIndex], node.Record))
                throw new InvalidOperationException("节点索引和工作模型不一致。");
        }

        internal void RemovePreparedNode(BaseNodeProcessor node, bool refresh)
        {
            int removedIndex = node.Index;
            if (m_Groups.NodeGroupMap.ContainsKey(node.ID))
                m_Groups.RemoveNodeFromGroup(node);

            Disconnect(node);
            m_Nodes.Remove(node.ID);
            nodesByData.Remove(node.Model);
            m_Model.nodes.RemoveAt(removedIndex);
            // 生命周期回调抛错时也要完成解绑，命令才能按原身份回滚。
            try { node.Disable(); }
            finally
            {
                if (refresh) RefreshNodeIndices(removedIndex);
                TrackVariable(node, false);
                GraphEditSession.Find(Model)?.TrackRecord(node.Record, false);
                node.Owner = null;
                node.Index = -1;
            }
            ActiveChanges?.Removed.Add(node.ID);
            m_GraphEvents.Publish(new RemoveNodeEventArgs(node));
        }

        public virtual BaseNodeProcessor NewNode(Type nodeType, InternalVector2Int position)
        {
            var node = Activator.CreateInstance(nodeType) as GraphNodeData;
            return CreateProcessor(CreateRecord(GraphProcessorUtil.GenerateId(), node, position));
        }

        public virtual BaseNodeProcessor NewNode<TNode>(InternalVector2Int position) where TNode : GraphNodeData, new()
            => CreateProcessor(CreateRecord(GraphProcessorUtil.GenerateId(), new TNode(), position));

        #endregion
    }
}
