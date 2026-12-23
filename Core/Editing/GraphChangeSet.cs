using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    // 对外只发布稳定的 ID 和名称。一次通知只沿数据线遍历受影响的下游，执行线不传播数值。
    public readonly struct GraphChangeSet
    {
        public readonly GraphEditAction Action;
        public readonly string Description;
        public readonly long StateId;
        public readonly bool FullRefresh;
        public readonly IReadOnlyList<long> AddedNodes, RemovedNodes, MovedNodes, AffectedNodes;
        public readonly IReadOnlyList<(long Node, string Name)> Properties;
        public readonly IReadOnlyList<(long From, string Output, long To, string Input, bool Added)> Connections;
        public readonly bool TitlesChanged;
        public readonly IReadOnlyList<string> Variables;
        public bool NodesChanged => AddedNodes.Count != 0 || RemovedNodes.Count != 0;
        public bool TopologyChanged => NodesChanged || Connections.Count != 0;
        private readonly HashSet<long> affected, direct, links;
        public bool Affects(long id) => FullRefresh || affected.Contains(id);
        public bool HasDirectChange(long id) => FullRefresh || direct.Contains(id);
        public bool LinksChanged(long id) => FullRefresh || links.Contains(id);

        internal GraphChangeSet(GraphEditAction action, string description, long state, BaseGraphProcessor graph, ChangeBuffer edits)
        {
            Action = action;
            Description = description;
            StateId = state;
            FullRefresh = edits.Full;
            TitlesChanged = edits.Titles;
            Variables = edits.Variables.AsReadOnly();
            AddedNodes = edits.Added.AsReadOnly();
            RemovedNodes = edits.Removed.AsReadOnly();
            MovedNodes = edits.Moved.AsReadOnly();
            Properties = edits.Fields.AsReadOnly();
            Connections = edits.Edges.AsReadOnly();
            direct = new HashSet<long>(edits.Added);
            direct.UnionWith(edits.Removed);
            foreach (var field in edits.Fields) direct.Add(field.Node);
            links = new HashSet<long>();
            foreach (var edge in edits.Edges)
            {
                links.Add(edge.From);
                links.Add(edge.To);
            }
            affected = new HashSet<long>(direct);
            affected.UnionWith(edits.Inputs);
            if (!FullRefresh && affected.Count != 0)
            {
                var queue = new Queue<long>(affected);
                while (queue.Count != 0)
                {
                    if (!graph.Nodes.TryGetValue(queue.Dequeue(), out var node)) continue;
                    foreach (var port in node.OutPorts)
                    {
                        if (port.IsExecution) continue;
                        foreach (var link in port.Connections)
                            if (affected.Add(link.ToNodeID)) queue.Enqueue(link.ToNodeID);
                    }
                }
            }
            AffectedNodes = Array.AsReadOnly(affected.ToArray());
        }
    }

    // 仅在会话执行命令期间收集实际写入。撤销和重做也走相同的写入路径。
    internal sealed class ChangeBuffer
    {
        internal bool Full, Titles;
        internal readonly List<string> Variables = new List<string>();
        internal void Variable(BaseGraphProcessor graph, string id)
        {
            Variables.Add(id);
            foreach (var node in graph.VariableUsers(id)) Inputs.Add(node.ID);
        }
        internal readonly List<long> Added = new List<long>(), Removed = new List<long>(), Moved = new List<long>(), Inputs = new List<long>();
        internal readonly List<(long Node, string Name)> Fields = new List<(long, string)>();
        internal readonly List<(long From, string Output, long To, string Input, bool Added)> Edges = new List<(long, string, long, string, bool)>();
        internal void Edge(BaseConnectionProcessor edge, bool added, bool execution)
        {
            Edges.Add((edge.FromNodeID, edge.FromPortName, edge.ToNodeID, edge.ToPortName, added));
            if (!execution) Inputs.Add(edge.ToNodeID);
        }
        internal void Merge(ChangeBuffer other)
        {
            Full |= other.Full;
            Variables.AddRange(other.Variables);
            Titles |= other.Titles;
            Added.AddRange(other.Added);
            Removed.AddRange(other.Removed);
            Moved.AddRange(other.Moved);
            Fields.AddRange(other.Fields);
            Edges.AddRange(other.Edges);
            Inputs.AddRange(other.Inputs);
        }
    }

    public partial class BaseGraphProcessor
    {
        internal ChangeBuffer ActiveChanges { get; set; }
        // 变量默认值拖动时按稳定 ID 直接找到引用节点，避免反复遍历整张图。
        private readonly Dictionary<string, HashSet<BaseNodeProcessor>> variableUsers = new Dictionary<string, HashSet<BaseNodeProcessor>>();
        internal IEnumerable<BaseNodeProcessor> VariableUsers(string id)
        {
            if (variableUsers.TryGetValue(id, out var nodes)) return nodes;
            return Array.Empty<BaseNodeProcessor>();
        }
        public int VariableReferenceCount(string id) => id != null && variableUsers.TryGetValue(id, out var set) ? set.Count : 0;
        internal bool TracksVariable(BaseNodeProcessor node, string id) => !string.IsNullOrEmpty(id) &&
            variableUsers.TryGetValue(id, out var users) && users.Contains(node);
        internal void TrackVariable(BaseNodeProcessor node, bool add)
        {
            if (!(node.Model is GraphVariableNode reference) || string.IsNullOrEmpty(reference.variableId)) return;
            var id = reference.variableId;
            if (!variableUsers.TryGetValue(id, out var users))
            {
                if (!add) return;
                variableUsers.Add(id, users = new HashSet<BaseNodeProcessor>());
            }
            if (add) users.Add(node);
            else if (users.Remove(node) && users.Count == 0) variableUsers.Remove(id);
        }
        private readonly Dictionary<string, int> variableSlots = new Dictionary<string, int>(StringComparer.Ordinal);
        internal int VariableSlot(string id)
        {
            if (string.IsNullOrEmpty(id)) return -1;
            var list = Model.variables;
            if (variableSlots.TryGetValue(id, out int index) && index < list.Count && list[index]?.id == id) return index;
            // 只有索引缺失或过期时扫描，命中路径不创建捕获 id 的闭包。
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i]?.id != id) continue;
                variableSlots[id] = i;
                return i;
            }
            variableSlots.Remove(id);
            return -1;
        }
        internal void IndexVariables()
        {
            variableSlots.Clear();
            for (int i = 0; i < Model.variables.Count; i++)
                if (Model.variables[i]?.id is string key && !variableSlots.ContainsKey(key)) variableSlots.Add(key, i);
        }
        internal void ReindexVariables()
        {
            IndexVariables();
            variableUsers.Clear();
            foreach (var node in Nodes.Values) TrackVariable(node, true);
        }
    }
}
