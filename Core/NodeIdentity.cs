using System;

namespace Atom.GraphProcessor
{
    // 仅供只读展示。缺失脚本或身份不匹配时不替换记录中的业务数据。
    public sealed class MissingGraphNode : GraphNodeData { }

    public sealed partial class GraphNodeRegistry
    {
        // 新建时使用当前宿主声明，同一数据类型在不同图中可以有不同的键和版本。
        public GraphNode CreateRecord(long id, GraphNodeData data, InternalVector2Int position = default)
        {
            var record = new GraphNode(id, data, position);
            var entry = Find(data.GetType());
            if (entry != null)
            {
                record.typeKey = entry.Key;
                record.schemaVersion = entry.Version;
            }
            return record;
        }
    }

    public partial class BaseGraphProcessor
    {
        public GraphNode CreateRecord(long id, GraphNodeData data, InternalVector2Int position = default) =>
            NodeDefinitions?.CreateRecord(id, data, position) ?? new GraphNode(id, data, position);

        public Graph CreateSaveSnapshot()
        {
            if (HasUnresolvedIssues) throw new InvalidOperationException("图包含未解决的加载错误，禁止保存。");
            var validation = ValidateModel();
            if (validation.HasIssues) throw new InvalidOperationException(validation.Messages[0]);
            CapturePortSnapshots();
            var snapshot = GraphRuntimeUtil.Clone(Model);
            ValidateSnapshot(snapshot);
            return snapshot;
        }

        internal void CapturePortSnapshots()
        {
            foreach (var node in Nodes.Values) node.CapturePorts();
        }

        internal void ValidateSnapshot(Graph snapshot)
        {
            if (HasUnresolvedIssues || snapshot?.data?.GetType() != ModelType || snapshot.nodes?.Count != Model.nodes.Count ||
                snapshot.connections?.Count != Model.connections.Count || snapshot.zoom != Model.zoom || snapshot.pan != Model.pan ||
                !GraphRuntimeUtil.SameBusinessData(Model.data, snapshot.data) ||
                !GraphRuntimeUtil.SameValue(Model.variables, snapshot.variables) ||
                !GraphRuntimeUtil.SameValue(Model.groups, snapshot.groups) || !GraphRuntimeUtil.SameValue(Model.notes, snapshot.notes))
                throw new InvalidOperationException("无法完整保存图。");
            for (int i = 0; i < snapshot.nodes.Count; i++)
            {
                var node = snapshot.nodes[i];
                var source = Model.nodes[i];
                if (node == null || node.id != source.id || !GraphRuntimeUtil.SameBusinessData(source.data, node.data) ||
                    node.position != source.position || node.typeKey != source.typeKey || node.schemaVersion != source.schemaVersion ||
                    node.title != source.title || !GraphRuntimeUtil.SameValue(node.ports, source.ports) || IdentityError(node) != null)
                    throw new InvalidOperationException($"保存副本中第 {i + 1} 个节点与工作图不一致。");
                // 仅手工装配或跨宿主传入的处理器需要验证端口能否按宿主规则重建。
                if (Nodes[node.id].AssemblySource != assemblySource)
                {
                    var copy = (GraphNode)GraphRuntimeUtil.CloneValue(node);
                    var restored = CreateProcessor(copy);
                    if (!restored.HasConsistentPorts(this) || !GraphRuntimeUtil.SameValue(copy.ports, node.ports))
                        throw new InvalidOperationException($"节点 #{node.id} 的手工端口无法由当前图重建，请注册处理器或使用实例端口。");
                }
            }
            for (int i = 0; i < snapshot.connections.Count; i++)
            {
                var edge = snapshot.connections[i];
                var source = Model.connections[i];
                if (edge == null || edge.id != source.id || edge.fromNode != source.fromNode || edge.toNode != source.toNode ||
                    edge.fromPort != source.fromPort || edge.toPort != source.toPort || (edge.typeKey ?? "") != (source.typeKey ?? "") ||
                    edge.schemaVersion != source.schemaVersion || !GraphRuntimeUtil.SameBusinessData(source.data, edge.data))
                    throw new InvalidOperationException($"保存副本中第 {i + 1} 条连线与工作图不一致。");
            }
        }

        private string IdentityError(GraphNode model)
        {
            if (model.data == null || model.data is MissingGraphNode)
                return $"[MissingNode] #{model.id} {model.typeKey} v{model.schemaVersion} 无法解析，请恢复原声明或脚本。";
            if (string.IsNullOrWhiteSpace(model.typeKey) || model.schemaVersion <= 0)
                return $"[MissingNodeIdentity] #{model.id} 缺少有效的节点类型键或版本，禁止覆盖。";
            var entry = NodeDefinitions?.Find(model.data.GetType());
            if (model.typeKey != (entry?.Key ?? model.data.GetType().FullName))
                return $"[MissingNode] #{model.id} {model.typeKey} 与当前节点声明不符。";
            if (model.schemaVersion != (entry?.Version ?? 1))
                return $"[UnsupportedNodeVersion] #{model.id} {model.typeKey} 版本 {model.schemaVersion} 与声明版本 {entry?.Version ?? 1} 不符，禁止覆盖。";
            return null;
        }

        protected virtual GraphConnectionData CreateConnectionData() => null;
        protected virtual Type ConnectionDataType => null;
        protected virtual string ConnectionKey => ConnectionDataType?.FullName;
        protected virtual int ConnectionVersion => ConnectionDataType == null ? 0 : 1;

        private bool ValidConnectionData(GraphConnection edge) => edge.data?.GetType() == ConnectionDataType &&
            (edge.typeKey == ConnectionKey || string.IsNullOrEmpty(edge.typeKey) && string.IsNullOrEmpty(ConnectionKey)) &&
            edge.schemaVersion == ConnectionVersion;
    }
}
