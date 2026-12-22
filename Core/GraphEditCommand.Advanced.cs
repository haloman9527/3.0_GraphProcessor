using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    public sealed partial class GraphEditCommand
    {
        private bool Advanced(GraphEdit e, GraphReport report)
        {
            bool edge = e.from != null || e.to != null || e.fromPort != null || e.toPort != null;
            bool position = e.x.HasValue || e.y.HasValue;
            if (e.op != "insert" && (e.input != null || e.output != null)) throw new ArgumentException("只有 insert 可以指定中间端口。");
            if (e.op != "layout" && e.op != "setMany" && e.ids != null) throw new ArgumentException("此操作不接受 ids。");
            if (e.op == "replace")
            {
                if (edge || position || e.HasValue || e.parameter != null) throw new ArgumentException("replace 仅接受 id 和 type。");
                Replace(e, report);
                return true;
            }
            if (e.op != "layout" && e.op != "setMany" && e.op != "insert") return false;
            if (e.expanded == null)
            {
                if (e.op == "insert") e.expanded = Split(e, report);
                else
                {
                    if (edge || position || e.id != null || e.type != null) throw new ArgumentException("批量操作请使用 ids。");
                    if (e.ids != null && (e.ids.Length == 0 || e.ids.Distinct().Count() != e.ids.Length)) throw new ArgumentException("ids 不能为空或重复。");
                    if (e.ids != null)
                        foreach (var key in e.ids)
                            if (!graph.Nodes.ContainsKey(GraphTransaction.ParseId(key))) { report.Error("MissingNode", "所选节点不存在。", key); return true; }
                    if (e.op == "layout")
                    {
                        if (e.HasValue || e.parameter != null) throw new ArgumentException("layout 仅接受可选的 ids。");
                        e.expanded = GraphLayout.Arrange(graph, e.ids?.Select(GraphTransaction.ParseId), e.layoutSizes);
                        e.layoutSizes = null;
                    }
                    else
                    {
                        if (e.ids == null || string.IsNullOrEmpty(e.parameter) || !e.HasValue) throw new ArgumentException("setMany 需要 ids、parameter 和 value。");
                        Type common = null;
                        foreach (var key in e.ids)
                        {
                            var node = graph.Nodes[GraphTransaction.ParseId(key)];
                            var field = registry?.Find(node.ModelType)?.Find(e.parameter);
                            if (field == null) { report.Error("UnknownParameter", $"参数 {e.parameter} 不可写。", key); return true; }
                            if (common != null && field.ValueType != common) { report.Error("ParameterTypeMismatch", $"参数 {e.parameter} 类型不一致。", key); return true; }
                            common = field.ValueType;
                            try { field.Normalize(e.value); }
                            catch (Exception ex) when (ex is ArgumentException || ex is OverflowException)
                            { report.Error("InvalidEdit", ex.Message, key); return true; }
                        }
                        e.expanded = e.ids.Select(key => new GraphEdit { op = "set", id = key, parameter = e.parameter, value = e.value }).ToArray();
                    }
                }
            }
            if (!report.IsValid) return true;
            foreach (var item in e.expanded)
            {
                Edit(item, report);
                if (!report.IsValid) break;
            }
            return true;
        }

        private GraphEdit[] Split(GraphEdit e, GraphReport report)
        {
            if (e.x.HasValue != e.y.HasValue || string.IsNullOrEmpty(e.input) || string.IsNullOrEmpty(e.output))
                throw new ArgumentException("insert 需要 input、output，坐标需要成对指定。");
            var source = GraphTransaction.ParseId(e.from);
            var target = GraphTransaction.ParseId(e.to);
            var old = graph.Connections.FirstOrDefault(c => c.FromNodeID == source && c.ToNodeID == target && c.FromPortName == e.fromPort && c.ToPortName == e.toPort);
            if (old == null) { report.Error("MissingConnection", "原连线不存在。", e.to, e.toPort); return null; }
            if (old.Model.GetType() != typeof(BaseConnection)) throw new ArgumentException("自定义连线需要业务层指定拆分规则。");
            var index = graph.ConnectionIndex(old);
            var raw = graph.Model.connections.IndexOf(old.Model);
            var fromIndex = old.FromPort.m_Connections.IndexOf(old);
            var toIndex = old.ToPort.m_Connections.IndexOf(old);
            var a = old.FromNode.Position;
            var b = old.ToNode.Position;
            var add = new GraphEdit { op = "add", type = e.type, id = e.id, parameter = e.parameter,
                x = e.x ?? (int)(((long)a.x + b.x) / 2), y = e.y ?? (int)(((long)a.y + b.y) / 2) };
            if (e.HasValue) add.value = e.value;
            return new[]
            {
                add,
                GraphEdit.Unlink(old),
                new GraphEdit { op = "connect", from = e.from, fromPort = e.fromPort, to = e.id, toPort = e.input, insertion = (index, raw, fromIndex, 0) },
                new GraphEdit { op = "connect", from = e.id, fromPort = e.output, to = e.to, toPort = e.toPort, insertion = (index + 1, raw + 1, 0, toIndex) }
            };
        }

        private void Replace(GraphEdit e, GraphReport report)
        {
            var id = GraphTransaction.ParseId(e.id);
            if (!graph.Nodes.TryGetValue(id, out var old)) { report.Error("MissingNode", "待替换节点不存在。", e.id); return; }
            var entry = registry?.Find(e.type);
            if (entry == null) { report.Error("UnknownNode", "目标类型未注册。", e.id); return; }
            if (registry.Find(old.ModelType) == null) { report.Error("UnknownNode", "原节点未注册。", e.id); return; }
            if (entry.ModelType == old.ModelType) throw new ArgumentException("请选择不同的节点类型。");
            if (e.preparedNode == null)
            {
                var model = entry.Create();
                model.id = id;
                model.position = old.Position;
                foreach (var parameter in registry.Find(old.ModelType).Parameters.Values)
                {
                    var dest = entry.Find(parameter.Name);
                    if (dest?.ValueType == parameter.ValueType) dest.Set(model, GraphRuntimeUtil.CloneValue(parameter.Read(old.Model)));
                }
                e.preparedNode = graph.CreateProcessor(model);
            }
            var replacement = e.preparedNode;
            var links = graph.Connections.Where(c => c.FromNodeID == id || c.ToNodeID == id).ToArray();
            foreach (var port in old.Ports.Values)
            {
                if (port.Connections.Count == 0) continue;
                if (!replacement.Ports.TryGetValue(port.Name, out var match) || match.Direction.IsInput() != port.Direction.IsInput())
                { report.Error("MissingPort", "目标节点缺少同名同向端口。", e.id, port.Name); return; }
                if (match.Capacity == BasePort.Capacity.Single && port.Connections.Count > 1)
                { report.Error("CapacityConflict", "目标端口容量不足。", e.id, port.Name); return; }
            }
            foreach (var link in links)
            {
                var from = link.FromNodeID == id ? replacement.Ports[link.FromPortName] : link.FromPort;
                var to = link.ToNodeID == id ? replacement.Ports[link.ToPortName] : link.ToPort;
                if (!BaseGraphProcessor.ArePortsCompatible(from, to))
                { report.Error("InvalidConnection", "目标端口类型不兼容。", e.id, link.FromNodeID == id ? from.Name : to.Name); return; }
            }
            var index = old.Index;
            graph.Groups.NodeGroupMap.TryGetValue(id, out var group);
            var member = group?.Model.nodes.IndexOf(id) ?? -1;
            // 记录断开时的索引，按逆序插回，保留边模型、分组和遍历顺序。
            var removed = new Stack<Action>();
            foreach (var link in links) removed.Push(Detach(link));
            Record(() =>
            {
                if (graph.Nodes.TryGetValue(id, out var active) && active == replacement) graph.RemoveNode(replacement);
                if (!graph.Nodes.ContainsKey(id)) graph.InsertNode(old, index);
                if (member >= 0) graph.Groups.InsertNode(group, old, member);
            });
            graph.RemoveNode(old);
            graph.InsertNode(replacement, index);
            if (member >= 0) graph.Groups.InsertNode(group, replacement, member);
            foreach (var restore in removed) restore();
            foreach (var link in links)
                if (!graph.CanConnect(link.FromPort, link.ToPort, out var reason))
                { report.Error("InvalidConnection", reason, e.id, link.FromNodeID == id ? link.FromPortName : link.ToPortName); return; }
        }
    }
}
