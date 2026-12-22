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

        #endregion

        #region Properties
        
        public IReadOnlyDictionary<long, BaseNodeProcessor> Nodes
        {
            get { return m_Nodes; }
        }

        #endregion

        // 所有入口在解析连线之前装配定义，保留原有 ViewModel 和动态端口。
        public BaseNodeProcessor CreateProcessor(BaseNode model)
        {
            if (model is MissingGraphNode) return new BaseNodeProcessor(model)
            {
                Title = "缺失节点 · " + model.typeKey, TitleColor = new InternalColor(.84f, .32f, .22f),
                Tooltip = $"#{model.id} v{model.schemaVersion}，请恢复原脚本"
            };
            var node = (BaseNodeProcessor)ViewModelFactory.ProduceViewModel(model);
            node.ApplyDefinition((this as IGraphProfile)?.Registry?.Find(model.GetType()));
            return node;
        }

        private void BeginInitNodes()
        {
            this.m_Nodes = new Dictionary<long, BaseNodeProcessor>(Model.nodes.Count);
            for (var index = 0; index < Model.nodes.Count; index++)
            {
                var node = Model.nodes[index];
                if (node == null)
                {
                    ReportDiagnostic($"[MissingNode] Null node at index {index} removed.");
                    Model.nodes.RemoveAt(index--);
                    continue;
                }
                // 容错：历史数据或外部合并可能产生重复 id，保留首个并剔除后续重复项
                if (m_Nodes.ContainsKey(node.id))
                {
                    ReportDiagnostic($"[DuplicateNode] Node id={node.id} duplicated, later entry removed.");
                    Model.nodes.RemoveAt(index--);
                    continue;
                }
                var nodeProcessor = CreateProcessor(node);
                if (nodeProcessor.InvalidPins || node.pins?.Count > 0 && nodeProcessor.Definition == null)
                    ReportDiagnostic($"[InvalidPin] #{node.id} 可变端口重复或缺少对应声明。");
                nodeProcessor.Owner = this;
                nodeProcessor.Index = index;
                m_Nodes.Add(node.id, nodeProcessor);
                TrackVariable(nodeProcessor, true);
            }
        }

        private void EndInitNodes()
        {
            foreach (var node in m_Nodes.Values)
            {
                node.Enable();
            }
        }

        #region API

        public BaseNodeProcessor AddNode<T>(InternalVector2Int position) where T : BaseNode, new()
        {
            return AddNode(TypeCache<T>.TYPE, position);
        }

        public BaseNodeProcessor AddNode(Type nodeType, InternalVector2Int position)
        {
            var nodeVM = NewNode(nodeType, position);
            AddNode(nodeVM);
            return nodeVM;
        }

        public BaseNodeProcessor AddNode(BaseNode nodeData)
        {
            var nodeVM = CreateProcessor(nodeData);
            AddNode(nodeVM);
            return nodeVM;
        }

        public void AddNode(BaseNodeProcessor node) => InsertNode(node, m_Model.nodes.Count);

        internal void InsertNode(BaseNodeProcessor node, int index)
        {
            GraphEditSession.RequireWrite(this);
            if (node == null || node.Owner != null) throw new InvalidOperationException("请先从原图移除节点。");
            if (index < 0 || index > m_Model.nodes.Count) throw new ArgumentOutOfRangeException(nameof(index));
            // 手工传入且已装配端口的处理器保留自己的取值和预览规则，撤销重插也不重建端口。
            if (node.Ports.Count == 0 || node.Definition != null)
                node.ApplyDefinition((this as IGraphProfile)?.Registry?.Find(node.ModelType));
            m_Nodes.Add(node.ID, node);
            (this as IGraphProfile)?.Registry?.Find(node.ModelType)?.Stamp(node.Model);
            m_Model.nodes.Insert(index, node.Model);
            node.Owner = this;
            node.Index = index;
            for (int i = index + 1; i < m_Model.nodes.Count; i++) m_Nodes[m_Model.nodes[i].id].Index = i;
            node.Enable();
            TrackVariable(node, true);
            ActiveChanges?.Added.Add(node.ID);
            m_GraphEvents.Publish(new AddNodeEventArgs(node));
        }

        public void RemoveNode(long nodeId)
        {
            RemoveNode(Nodes[nodeId]);
        }

        public void RemoveNode(BaseNodeProcessor node)
        {
            GraphEditSession.RequireWrite(this);
            if (node.Owner != this || !m_Nodes.TryGetValue(node.ID, out var current) || current != node)
                throw new InvalidOperationException("节点不属于此 Graph");

            int removedIndex = node.Index;
            if ((uint)removedIndex >= (uint)m_Model.nodes.Count || !ReferenceEquals(m_Model.nodes[removedIndex], node.Model))
                throw new InvalidOperationException("节点索引和工作模型不一致。");
            if (m_Groups.NodeGroupMap.ContainsKey(node.ID))
                m_Groups.RemoveNodeFromGroup(node);

            Disconnect(node);
            m_Nodes.Remove(node.ID);
            m_Model.nodes.RemoveAt(removedIndex);
            node.Disable();
            // 只更新被删除节点之后的节点 Index，避免全量遍历
            for (int index = removedIndex; index < m_Model.nodes.Count; index++)
            {
                var nodeData = m_Model.nodes[index];
                m_Nodes[nodeData.id].Index = index;
            }
            TrackVariable(node, false);
            node.Owner = null;
            node.Index = -1;
            ActiveChanges?.Removed.Add(node.ID);
            m_GraphEvents.Publish(new RemoveNodeEventArgs(node));
        }

        public virtual BaseNodeProcessor NewNode(Type nodeType, InternalVector2Int position)
        {
            var node = Activator.CreateInstance(nodeType) as BaseNode;
            node.id = GraphProcessorUtil.GenerateId();
            node.position = position;
            return CreateProcessor(node);
        }

        public virtual BaseNodeProcessor NewNode<TNode>(InternalVector2Int position) where TNode : BaseNode, new()
        {
            var node = new TNode()
            {
                id = GraphProcessorUtil.GenerateId(),
                position = position
            };
            return CreateProcessor(node);
        }

        #endregion
    }
}
