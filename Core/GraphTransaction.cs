using System;
using System.Collections.Generic;
using System.Globalization;

namespace Atom.GraphProcessor
{
    public sealed class GraphEdit
    {
        public string op, id, type, parameter;
        public object value;
        public int? x, y;
        public string from, fromPort, to, toPort;
        public string[] ids;
        public string input, output;
        // 编辑器预览和应用共享同一份画布尺寸，命令展开后仅保留移动计划。
        internal IReadOnlyDictionary<long, InternalVector2Int> layoutSizes;
        internal GraphEdit[] expanded;
        internal (int index, int raw, int from, int to)? insertion;

        // 画布复制时保留自定义节点和连线数据，文档输入不允许注入处理器。
        internal BaseNodeProcessor preparedNode;
        internal BaseConnectionProcessor preparedEdge;
        // 从活动对象生成的编辑要核对引用。脚本文档只包含 ID，不能通过同名端口冒用其他图的对象。
        internal BaseNodeProcessor sourceNode;
        internal PortProcessor sourceOutput, sourceInput;
        internal BaseConnectionProcessor sourceEdge;

        internal bool Matches(BaseGraphProcessor graph)
        {
            bool Current(PortProcessor port) => port == null ||
                GraphCommandResults.Active(graph, port.Owner) && port.Owner.GetPort(port.Name) == port;
            return (sourceNode == null || GraphCommandResults.Active(graph, sourceNode)) &&
                   (sourceEdge == null || GraphCommandResults.Active(graph, sourceEdge)) &&
                   Current(sourceOutput) && Current(sourceInput);
        }
        internal GraphEdit Copy()
        {
            var copy = (GraphEdit)MemberwiseClone();
            if (ids != null) copy.ids = (string[])ids.Clone();
            return copy;
        }

        public static GraphEdit Link(PortProcessor output, PortProcessor input) => new GraphEdit
        {
            op = "connect", from = GraphWorkflow.Id(output.Owner.ID), fromPort = output.Name,
            to = GraphWorkflow.Id(input.Owner.ID), toPort = input.Name,
            sourceOutput = output, sourceInput = input
        };

        public static GraphEdit Unlink(BaseConnectionProcessor edge) => new GraphEdit
        {
            op = "disconnect", from = GraphWorkflow.Id(edge.FromNodeID), fromPort = edge.FromPortName,
            to = GraphWorkflow.Id(edge.ToNodeID), toPort = edge.ToPortName,
            sourceEdge = edge.Owner == null ? null : edge
        };

        public static GraphEdit Move(BaseNodeProcessor node, InternalVector2Int position) => new GraphEdit
            { op = "move", id = GraphWorkflow.Id(node.ID), x = position.x, y = position.y, sourceNode = node };

        internal static GraphEdit Add(BaseNodeProcessor node) => new GraphEdit
            { op = "add", id = GraphWorkflow.Id(node.ID), preparedNode = node };
    }

    public sealed class GraphEditResult
    {
        public GraphReport Report { get; internal set; }
        public GraphDiff Diff { get; internal set; }
        public int? FailedIndex { get; internal set; }
        public BaseGraphProcessor Graph { get; internal set; }
    }

    public static class GraphTransaction
    {
        public static long ParseId(string id)
        {
            if (!long.TryParse(id, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) || GraphWorkflow.Id(number) != id)
                throw new FormatException($"无效节点 ID '{id}'，请使用十进制 Int64 字符串。");
            return number;
        }

        // 只返回完整通过校验的副本，原图不会收到中间事件。
        public static GraphEditResult Apply(BaseGraph source, GraphNodeRegistry registry, IReadOnlyList<GraphEdit> edits,
            Func<BaseGraphProcessor, GraphReport> validate = null)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            var copy = (BaseGraphProcessor)ViewModelFactory.ProduceViewModel(GraphRuntimeUtil.Clone(source));
            return ApplyOwned(copy, registry, edits, validate);
        }

        // 调用者必须独占草稿。失败时应丢弃整份草稿，不可将编辑中的活动图传入此方法。
        public static GraphEditResult ApplyOwned(BaseGraphProcessor draft, GraphNodeRegistry registry, IReadOnlyList<GraphEdit> edits,
            Func<BaseGraphProcessor, GraphReport> validate)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            if (edits == null || edits.Count == 0) throw new ArgumentException("事务不能为空。");
            var command = new GraphEditCommand(draft, edits, registry, validate, keepHistory: false);
            command.Execute();
            return command.Result;
        }
    }
}
