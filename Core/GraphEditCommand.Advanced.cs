using System;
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
            if (e.op != "setMany" && e.ids != null) throw new ArgumentException("此操作不接受 ids。");
            if (e.op != "setMany" && e.op != "insert") return false;
            if (e.expanded == null)
            {
                if (e.op == "insert") e.expanded = Split(e, report);
                else
                {
                    if (edge || position || e.id != null || e.type != null) throw new ArgumentException("批量操作请使用 ids。");
                    if (e.ids == null || string.IsNullOrEmpty(e.parameter) || !e.HasValue) throw new ArgumentException("setMany 需要 ids、parameter 和 value。");
                    if (e.ids.Length == 0 || e.ids.Distinct().Count() != e.ids.Length) throw new ArgumentException("ids 不能为空或重复。");
                    Type common = null;
                    foreach (var key in e.ids)
                    {
                        if (!graph.Nodes.TryGetValue(GraphTransaction.ParseId(key), out var node))
                        { report.Error("MissingNode", "所选节点不存在。", key); return true; }
                        var field = (node.Definition ?? registry?.Find(node.ModelType))?.Find(e.parameter);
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
            if (old.Model.data != null) throw new ArgumentException("自定义连线需要业务层指定拆分规则。");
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
    }
}
