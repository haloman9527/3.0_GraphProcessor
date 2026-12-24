using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    // 返回 null 时按默认深比较处理。只作用于差异展示，不参与保存或文档校验。
    public delegate bool? GraphFieldComparison(string scope, string id, string field, object before, object after);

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

        private static void ComparePorts(string id, List<GraphPortInfo> source, List<GraphPortInfo> target, List<GraphChange> changes)
        {
            bool Editable(GraphPortInfo p) => p.dynamicPort || p.instancePort;
            if (!source.Exists(Editable) && !target.Exists(Editable)) return;
            var oldPorts = source.Where(Editable).ToDictionary(p => p.name);
            var newPorts = target.Where(Editable).ToDictionary(p => p.name);
            foreach (var port in oldPorts.Values)
            {
                if (!newPorts.TryGetValue(port.name, out var next))
                    changes.Add(new GraphChange { op = port.dynamicPort ? "removeDynamicPort" : "removeInstancePort",
                        id = id, parameter = port.name, before = port });
                else if (port.displayName != next.displayName || port.hideLabel != next.hideLabel || port.description != next.description ||
                         port.dynamicPort != next.dynamicPort || port.type != next.type || port.capacity != next.capacity ||
                         port.direction != next.direction || port.execution != next.execution)
                    changes.Add(new GraphChange { op = "setPort", id = id, parameter = port.name, before = port, after = next });
            }
            foreach (var port in newPorts.Values)
                if (!oldPorts.ContainsKey(port.name))
                    changes.Add(new GraphChange { op = port.dynamicPort ? "addDynamicPort" : "addInstancePort",
                        id = id, parameter = port.name, after = port });
            var oldOrder = source.Where(p => p.dynamicPort).Select(p => p.name).ToArray();
            var newOrder = target.Where(p => p.dynamicPort).Select(p => p.name).ToArray();
            if (!oldOrder.Intersect(newOrder).SequenceEqual(newOrder.Intersect(oldOrder)))
                changes.Add(new GraphChange { op = "reorderDynamicPorts", id = id, before = oldOrder, after = newOrder });
        }

        // 比较工作流可见的数据。忽略节点存储次序和派生的端口连接计数，保留连线顺序变化。
        public static GraphDiff Between(GraphReport before, GraphReport after, bool layout = true, bool useDisplayRules = true)
        {
            if (before?.nodes == null || after?.nodes == null || before.connections == null || after.connections == null)
                throw new ArgumentException("比较需要两份包含拓扑的快照。");
            if (before.graphType != after.graphType) throw new ArgumentException("只能比较同类型的图。");
            var result = new GraphDiff();
            var comparison = useDisplayRules && before.compareField == after.compareField ? before.compareField : null;
            bool Equal(string scope, string id, string field, object a, object b) =>
                comparison?.Invoke(scope, id, field, a, b) ?? GraphRuntimeUtil.SameValue(a, b);
            var fieldNames = new List<string>();
            List<string> Fields(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                fieldNames.Clear();
                if (a != null) fieldNames.AddRange(a.Keys);
                if (b != null)
                    foreach (var key in b.Keys)
                        if (a == null || !a.ContainsKey(key)) fieldNames.Add(key);
                if (fieldNames.Count > 1) fieldNames.Sort(StringComparer.Ordinal);
                return fieldNames;
            }
            void CompareFields(string scope, string id, string op)
            {
                if (before.business == null && after.business == null) return;
                Dictionary<string,object> a = null, b = null;
                before.business?.TryGetValue((scope, id), out a);
                after.business?.TryGetValue((scope, id), out b);
                if (a == null && b == null) return;
                foreach (var name in Fields(a, b))
                {
                    object x = null, y = null;
                    bool had = a?.TryGetValue(name, out x) == true, has = b?.TryGetValue(name, out y) == true;
                    if (had != has || !Equal(scope, id, name, x, y))
                        result.changes.Add(new GraphChange { op = op, id = id, parameter = name, before = x, after = y });
                }
            }
            CompareFields("graph", null, "setGraphData");
            // 分组和便签属于编辑文档，语义比较不包含这些信息。
            if (layout)
            {
                CompareAnnotations(before.groups, after.groups, g => g.id, "Group", (a, b) =>
                    a.name == b.name && a.position.Equals(b.position) && a.size.Equals(b.size) &&
                    a.manualSize == b.manualSize && a.color.Equals(b.color) && a.nodes.SequenceEqual(b.nodes));
                CompareAnnotations(before.notes, after.notes, n => n.id, "Note", (a, b) =>
                    a.title == b.title && a.content == b.content && a.position.Equals(b.position) && a.size.Equals(b.size));
            }
            void CompareAnnotations<T>(List<T> source, List<T> target, Func<T, string> key, string type, Func<T, T, bool> equal) where T : class
            {
                if (source == null && target == null) return;
                var oldItems = source?.ToDictionary(key) ?? new Dictionary<string, T>();
                var newItems = target?.ToDictionary(key) ?? new Dictionary<string, T>();
                foreach (var id in oldItems.Keys.Union(newItems.Keys).OrderBy(GraphTransaction.ParseId))
                {
                    oldItems.TryGetValue(id, out var a);
                    newItems.TryGetValue(id, out var b);
                    if (a != null && b != null && equal(a, b)) continue;
                    result.changes.Add(new GraphChange { id = id, op = (a == null ? "add" : b == null ? "remove" : "set") + type, before = a, after = b });
                }
            }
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
                if (a.type != b.type) result.changes.Add(new GraphChange { op = "changeNodeType", id = id, before = a.type, after = b.type });
                if (a.type == b.type) CompareFields("node", id, "setNodeData");
                ComparePorts(id, a.ports, b.ports, result.changes);
                if (layout && (a.x != b.x || a.y != b.y))
                    result.changes.Add(new GraphChange { op = "move", id = id, before = new[] { a.x, a.y }, after = new[] { b.x, b.y } });
                foreach (var field in Fields(a.parameters, b.parameters))
                {
                    object x = null, y = null;
                    bool had = a.parameters?.TryGetValue(field, out x) == true;
                    bool has = b.parameters?.TryGetValue(field, out y) == true;
                    if (had != has || !Equal("parameter", id, field, x, y))
                        result.changes.Add(new GraphChange { op = "set", id = id, parameter = field, before = x, after = y });
                }
            }
            // 只比较共有边的相对次序，增删导致的整体偏移不算重排。
            string Key(GraphLinkInfo e) => e.id;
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
                else
                {
                    CompareFields("connection", e.id, "setConnectionData");
                    var prior = before.connections[index];
                    if (prior.from != e.from || prior.fromPort != e.fromPort || prior.to != e.to || prior.toPort != e.toPort)
                        result.changes.Add(new GraphChange { op = "reconnect", link = e, before = prior, after = e });
                    if (common.Dequeue() != index)
                        result.changes.Add(new GraphChange { op = "reorder", link = e, before = index, after = i });
                }
            }
            return result;
        }
    }
}
