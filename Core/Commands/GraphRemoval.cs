using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    // 脚本按 ID 在执行时绑定，画布按选中对象绑定。只在连续删除之间合批。
    internal sealed class GraphRemoval
    {
        private struct Entry : IComparable<Entry>
        {
            internal BaseNodeProcessor Node;
            internal GroupProcessor Group;
            internal long Id;
            internal int Index, Member, Request;
            public int CompareTo(Entry other) => other.Index.CompareTo(Index);
        }

        private readonly BaseGraphProcessor graph;
        private readonly string[] ids;
        private readonly BaseConnectionProcessor[] selected;
        private readonly Entry[] nodes;
        private readonly struct Link
        {
            internal readonly BaseConnectionProcessor Edge;
            internal readonly PortProcessor From, To;
            private readonly long id;
            internal readonly int Index, Raw, Output, Input;
            internal Link(BaseConnectionProcessor edge, int index, int raw, int output, int input)
            {
                Edge = edge;
                id = edge.ID;
                From = edge.FromPort;
                To = edge.ToPort;
                Index = index;
                Raw = raw;
                Output = output;
                Input = input;
            }
            internal void Check(GraphRemoval batch)
            {
                if (Edge.Owner != null || Edge.ID != id || Edge.FromPort != From || Edge.ToPort != To ||
                    !batch.OriginalPort(From, Edge.FromNodeID, Edge.FromPortName) ||
                    !batch.OriginalPort(To, Edge.ToNodeID, Edge.ToPortName))
                    throw new InvalidOperationException("原连线或端口身份已变化，拒绝恢复。");
            }
        }
        private List<Link> links;
        private int removed;
        internal int Start { get; }
        internal int Length => ids?.Length ?? 1;
        internal int Request { get; private set; }
        internal string CurrentId => ids?[Request];

        internal static bool CanBatch(GraphEdit e) => e?.op == "remove" && e.type == null && e.parameter == null &&
            !e.HasValue && !e.x.HasValue && !e.y.HasValue && e.ids == null && e.input == null && e.output == null &&
            e.from == null && e.fromPort == null && e.to == null && e.toPort == null && e.sourceNode == null &&
            e.sourceEdge == null && e.sourcePort == null && e.sourceInput == null && e.sourceOutput == null;

        internal GraphRemoval(BaseGraphProcessor graph, IReadOnlyList<GraphEdit> edits, int start, int count)
        {
            this.graph = graph;
            Start = start;
            nodes = new Entry[count];
            ids = new string[count];
            for (int i = 0; i < count; i++) ids[i] = edits[start + i].id;
        }

        internal GraphRemoval(BaseGraphProcessor graph, IGraphElementProcessor[] items, int nodeCount, int edgeCount)
        {
            this.graph = graph;
            nodes = new Entry[nodeCount];
            selected = new BaseConnectionProcessor[edgeCount];
            int n = 0, e = 0;
            foreach (var item in items)
            {
                if (item is BaseNodeProcessor node) nodes[n++].Node = node;
                else if (item is BaseConnectionProcessor edge) selected[e++] = edge;
            }
        }

        // 先按请求顺序检查，重复删除始终报告第二次出现的位置。已降序的批次不需要集合或排序。
        internal bool Prepare(GraphReport report)
        {
            int previous = int.MaxValue;
            HashSet<int> seen = null;
            bool ordered = true;
            for (int i = 0; i < nodes.Length; i++)
            {
                Request = ids == null ? 0 : i;
                ref var entry = ref nodes[i];
                if (ids != null && !graph.Nodes.TryGetValue(GraphTransaction.ParseId(ids[i]), out entry.Node))
                {
                    report.Error("MissingNode", "节点不存在。", ids[i]);
                    return false;
                }
                graph.RequireRemovable(entry.Node);
                entry.Id = entry.Node.ID;
                entry.Request = i;
                entry.Index = entry.Node.Index;
                if (entry.Index >= previous && ordered)
                {
                    ordered = false;
                    // 画布选择在命令入口已按引用去重。
                    if (ids != null)
                    {
                        seen = new HashSet<int>(nodes.Length);
                        for (int j = 0; j < i; j++) seen.Add(nodes[j].Index);
                    }
                }
                if (seen != null && !seen.Add(entry.Index))
                {
                    report.Error("MissingNode", "节点不存在。", ids[i]);
                    return false;
                }
                previous = entry.Index;
            }
            if (!ordered) Array.Sort(nodes);
            return true;
        }

        private void Detach(BaseConnectionProcessor edge)
        {
            if (edge.Owner != graph) throw new InvalidOperationException("连线不属于当前图。");
            int index = graph.ConnectionIndex(edge), raw = graph.Model.connections.IndexOf(edge.Model);
            int from = edge.FromPort.m_Connections.IndexOf(edge), to = edge.ToPort.m_Connections.IndexOf(edge);
            if (index < 0 || raw < 0 || from < 0 || to < 0) throw new InvalidOperationException("连线与端口记录不一致。");
            links ??= new List<Link>(selected?.Length ?? 0);
            var link = new Link(edge, index, raw, from, to);
            try { graph.DisconnectAt(edge, index, raw); }
            finally { if (edge.Owner == null) links.Add(link); }
        }

        private static void Reserve<T>(List<T> changes, int count)
        {
            if (changes != null && changes.Capacity < changes.Count + count)
                changes.Capacity = Math.Max(changes.Capacity * 2, changes.Count + count);
        }

        private void ReserveLinks(int count)
        {
            if (count == 0 || graph.ActiveChanges == null) return;
            Reserve(graph.ActiveChanges.Edges, count);
            Reserve(graph.ActiveChanges.Inputs, count);
        }

        internal void Apply(bool history)
        {
            Reserve(graph.ActiveChanges?.Removed, nodes.Length);
            ReserveLinks(selected?.Length ?? 0);
            if (selected != null)
                foreach (var edge in selected) Detach(edge);
            // 会话在提交后派发通知。降序删除不改变尚未处理的索引，只需刷新一次剩余后缀。
            bool defer = nodes.Length > 1 && graph.ActiveChanges != null;
            try
            {
                for (int i = 0; i < nodes.Length; i++)
                {
                    ref var entry = ref nodes[i];
                    Request = ids == null ? 0 : entry.Request;
                    var node = entry.Node;
                    if (history)
                    {
                        foreach (var port in node.PortValues)
                            while (port.Connections.Count != 0) Detach(port.Connections[port.Connections.Count - 1]);
                        graph.Groups.NodeGroupMap.TryGetValue(node.ID, out entry.Group);
                        entry.Member = entry.Group?.Model.nodes.IndexOf(node.ID) ?? -1;
                    }
                    try { graph.RemovePreparedNode(node, !defer); }
                    finally { if (node.Owner == null) removed = i + 1; }
                }
            }
            finally
            {
                if (defer && removed > 0) graph.RefreshNodeIndices(nodes[removed - 1].Index);
            }
        }

        private bool OriginalPort(PortProcessor port, long id, string name)
        {
            var node = port.Owner;
            if (node == null || node.ID != id || node.GetPort(name) != port) return false;
            if (graph.Nodes.TryGetValue(id, out var live)) return live == node && node.Owner == graph;
            for (int i = 0; i < removed; i++)
                if (nodes[i].Node == node) return true;
            return false;
        }

        private void CheckUndo()
        {
            int count = graph.Model.nodes.Count;
            for (int i = removed - 1; i >= 0; i--)
            {
                ref var entry = ref nodes[i];
                if (entry.Node.ID != entry.Id || entry.Node.Owner != null || graph.Nodes.ContainsKey(entry.Id) ||
                    entry.Index > count || entry.Group != null && !GraphCommandResults.Active(graph, entry.Group))
                    throw new InvalidOperationException("原节点或分组已失效，拒绝恢复。");
                count++;
            }
            if (links != null) foreach (var link in links) link.Check(this);
        }

        internal void Undo()
        {
            CheckUndo();
            Reserve(graph.ActiveChanges?.Added, removed);
            ReserveLinks(links?.Count ?? 0);
            bool defer = removed > 1 && graph.ActiveChanges != null;
            int first = removed;
            int firstLink = links?.Count ?? 0;
            try
            {
                while (first > 0)
                {
                    ref var entry = ref nodes[--first];
                    graph.InsertNode(entry.Node, entry.Index, !defer);
                    if (entry.Member >= 0) graph.Groups.InsertNode(entry.Group, entry.Node, entry.Member);
                }
                if (defer) graph.RefreshNodeIndices(nodes[removed - 1].Index);
                while (firstLink > 0)
                {
                    var link = links[--firstLink];
                    graph.RestoreConnection(link.Edge, link.Index, link.Raw, link.Output, link.Input);
                }
            }
            catch (Exception failure)
            {
                // 插入可能在挂载之后抛错。按实际归属逆序清理，单个清理失败也继续恢复其余对象。
                var errors = new List<Exception> { failure };
                for (int i = firstLink; i < (links?.Count ?? 0); i++)
                {
                    var edge = links[i].Edge;
                    try { if (edge.Owner == graph) graph.Disconnect(edge); }
                    catch (Exception error) { errors.Add(error); }
                }
                for (int i = first; i < removed; i++)
                {
                    var node = nodes[i].Node;
                    try { if (node.Owner == graph) graph.RemovePreparedNode(node, !defer); }
                    catch (Exception error) { errors.Add(error); }
                }
                if (defer) graph.RefreshNodeIndices(nodes[removed - 1].Index);
                if (errors.Count > 1) throw new AggregateException(errors);
                throw;
            }
            removed = 0;
            links?.Clear();
        }
    }
}
