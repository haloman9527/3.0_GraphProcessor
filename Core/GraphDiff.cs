using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    [Serializable]
    public sealed class GraphChange
    {
        public string op, id, parameter;
        public object before, after;
        public GraphLinkInfo link;
    }

    [Serializable]
    public sealed class GraphDiff
    {
        public List<GraphChange> changes = new List<GraphChange>();
        public bool Changed => changes.Count != 0;

        // 比较工作流可见的数据。忽略文档版本、节点存储次序和派生的端口连接计数。
        public static GraphDiff Between(GraphReport before, GraphReport after, bool layout = true)
        {
            if (before?.nodes == null || after?.nodes == null || before.connections == null || after.connections == null)
                throw new ArgumentException("比较需要两份包含拓扑的快照。");
            if (before.graphType != after.graphType) throw new ArgumentException("只能比较同类型的图。");
            var result = new GraphDiff();
            if (before.variables != null || after.variables != null)
            {
                var previous = before.variables?.ToDictionary(v => v.id) ?? new Dictionary<string, GraphVariable>();
                var current = after.variables?.ToDictionary(v => v.id) ?? new Dictionary<string, GraphVariable>();
                foreach (var key in previous.Keys.Union(current.Keys).OrderBy(k => k, StringComparer.Ordinal))
                {
                    previous.TryGetValue(key, out var a);
                    current.TryGetValue(key, out var b);
                    if (a?.SameAs(b) == true) continue;
                    result.changes.Add(new GraphChange { op = a == null ? "addVariable" : b == null ? "removeVariable" : "setVariable",
                        id = key, parameter = (b ?? a).name, before = a, after = b });
                }
            }
            var left = before.nodes.ToDictionary(n => n.id);
            var right = after.nodes.ToDictionary(n => n.id);
            foreach (var id in left.Keys.Union(right.Keys).OrderBy(GraphTransaction.ParseId))
            {
                if (!left.TryGetValue(id, out var a))
                {
                    result.changes.Add(new GraphChange { op = "add", id = id, after = right[id] });
                    continue;
                }
                if (!right.TryGetValue(id, out var b))
                {
                    result.changes.Add(new GraphChange { op = "remove", id = id, before = a });
                    continue;
                }
                if (a.type != b.type) result.changes.Add(new GraphChange { op = "replace", id = id, before = a.type, after = b.type });
                if (layout && (a.x != b.x || a.y != b.y))
                    result.changes.Add(new GraphChange { op = "move", id = id, before = new[] { a.x, a.y }, after = new[] { b.x, b.y } });
                var fields = new SortedSet<string>(StringComparer.Ordinal);
                if (a.parameters != null) fields.UnionWith(a.parameters.Keys);
                if (b.parameters != null) fields.UnionWith(b.parameters.Keys);
                foreach (var field in fields)
                {
                    object x = null, y = null;
                    bool had = a.parameters?.TryGetValue(field, out x) == true;
                    bool has = b.parameters?.TryGetValue(field, out y) == true;
                    if (had != has || !Equals(x, y))
                        result.changes.Add(new GraphChange { op = "set", id = id, parameter = field, before = x, after = y });
                }
            }
            // 只比较共有边的相对次序，增删导致的整体偏移不算重排。
            (string,string,string,string) Key(GraphLinkInfo e) => (e.from, e.fromPort, e.to, e.toPort);
            var oldLinks = before.connections.Select((e,i) => (key: Key(e), i)).ToDictionary(p => p.key, p => p.i);
            var newLinks = after.connections.Select((e,i) => (key: Key(e), i)).ToDictionary(p => p.key, p => p.i);
            var common = new Queue<int>();
            for (int i = 0; i < before.connections.Count; i++)
            {
                var e = before.connections[i];
                if (newLinks.ContainsKey(Key(e))) common.Enqueue(i);
                else result.changes.Add(new GraphChange { op = "disconnect", link = e, before = i });
            }
            for (int i = 0; i < after.connections.Count; i++)
            {
                var e = after.connections[i];
                if (!oldLinks.TryGetValue(Key(e), out var index)) result.changes.Add(new GraphChange { op = "connect", link = e, after = i });
                else if (common.Dequeue() != index) result.changes.Add(new GraphChange { op = "reorder", link = e, before = index, after = i });
            }
            return result;
        }
    }
}
