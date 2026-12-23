using System;
using System.Collections.Generic;
using System.Globalization;

namespace Atom.GraphProcessor
{
    public sealed class GraphEdit
    {
        public string op, id, type, parameter;
        // 区分省略值和显式清空，避免不完整的编辑请求误删配置。
        private object suppliedValue;
        internal bool HasValue { get; private set; }
        public object value
        {
            get => suppliedValue;
            set { suppliedValue = value; HasValue = true; }
        }
        public int? x, y;
        public string from, fromPort, to, toPort;
        public string[] ids;
        public string input, output;
        // 编辑器预览和应用共享同一份画布尺寸，命令展开后仅保留移动计划。
        internal IReadOnlyDictionary<long, InternalVector2Int> layoutSizes;
        internal Dictionary<string,string> replacementPorts, replacementParameters;
        internal bool confirmLoss;
        internal GraphEdit[] expanded;
        internal (int index, int raw, int from, int to)? insertion;

        // 画布复制时保留自定义节点和连线数据，文档输入不允许注入处理器。
        internal BaseNodeProcessor preparedNode;
        internal BaseConnectionProcessor preparedEdge;
        internal PortProcessor preparedPort;
        internal PortProcessor sourcePort;
        // 实例端口仅接受代码提供的类型，不解析外部文档传入的类型字符串。
        internal (BasePort.Direction direction, BasePort.Capacity capacity, Type type)? instancePort;
        internal string portLabel;
        internal bool? portHidden;
        public static GraphEdit AddInstancePort(BaseNodeProcessor node, string name, BasePort.Direction direction,
            BasePort.Capacity capacity, Type type = null, string label = null, bool hideLabel = false) => new GraphEdit
            { op = "addInstancePort", id = GraphWorkflow.Id(node.ID), sourceNode = node, parameter = name,
                instancePort = (direction, capacity, type ?? typeof(object)), portLabel = label, portHidden = hideLabel };
        public static GraphEdit RemoveInstancePort(PortProcessor port) => RemovePort(port, "removeInstancePort");
        public static GraphEdit AddDynamicPort(BaseNodeProcessor node, string prefix, string label = null, bool? hideLabel = null) => new GraphEdit
            { op = "addDynamicPort", id = GraphWorkflow.Id(node.ID), sourceNode = node, portLabel = label, portHidden = hideLabel,
                parameter = prefix + ":" + Guid.NewGuid().ToString("N") };
        public static GraphEdit RemoveDynamicPort(PortProcessor port) => RemovePort(port, "removeDynamicPort");
        private static GraphEdit RemovePort(PortProcessor port, string op)
        {
            var node = PortOwner(port, nameof(port));
            return new GraphEdit { op = op, id = GraphWorkflow.Id(node.ID), sourceNode = node, sourcePort = port, parameter = port.Name };
        }
        // 从活动对象生成的编辑要核对引用。脚本文档只包含 ID，不能通过同名端口冒用其他图的对象。
        internal BaseNodeProcessor sourceNode;
        internal PortProcessor sourceOutput, sourceInput;
        internal BaseConnectionProcessor sourceEdge;

        internal bool Matches(BaseGraphProcessor graph)
        {
            if (graph == null) return sourceNode == null && sourceEdge == null && sourceInput == null && sourceOutput == null;
            bool Current(PortProcessor port) => port == null ||
                GraphCommandResults.Active(graph, port.Owner) && port.Owner.GetPort(port.Name) == port;
            return (sourceNode == null || GraphCommandResults.Active(graph, sourceNode) && id == GraphWorkflow.Id(sourceNode.ID)) &&
                   (sourceEdge == null || GraphCommandResults.Active(graph, sourceEdge) &&
                       from == GraphWorkflow.Id(sourceEdge.FromNodeID) && fromPort == sourceEdge.FromPortName &&
                       to == GraphWorkflow.Id(sourceEdge.ToNodeID) && toPort == sourceEdge.ToPortName) &&
                   Current(sourceOutput) && Current(sourceInput) && Current(sourcePort) &&
                   (sourcePort == null || sourcePort.Name == parameter && sourcePort.Owner == sourceNode) &&
                   (sourceOutput == null || from == GraphWorkflow.Id(sourceOutput.Owner.ID) && fromPort == sourceOutput.Name) &&
                   (sourceInput == null || to == GraphWorkflow.Id(sourceInput.Owner.ID) && toPort == sourceInput.Name);
        }
        // 在第一条操作前绑定副本对象。即使后续重建同 ID 节点或同端点连线，旧引用仍会失效。
        internal GraphEdit ForCopy(BaseGraphProcessor graph, Dictionary<(long, string, long, string), BaseConnectionProcessor> edges)
        {
            var copy = (GraphEdit)MemberwiseClone();
            if (sourceNode != null && !graph.Nodes.TryGetValue(sourceNode.ID, out copy.sourceNode)) return null;
            if (sourceEdge != null && !edges.TryGetValue((sourceEdge.FromNodeID, fromPort, sourceEdge.ToNodeID, toPort), out copy.sourceEdge)) return null;
            bool Map(PortProcessor source, out PortProcessor target)
            {
                target = null;
                return source == null || source.Owner != null && graph.Nodes.TryGetValue(source.Owner.ID, out var node) && node.Ports.TryGetValue(source.Name, out target);
            }
            if (!Map(sourceInput, out copy.sourceInput) || !Map(sourceOutput, out copy.sourceOutput) || !Map(sourcePort, out copy.sourcePort)) return null;
            return copy;
        }

        internal GraphEdit Copy()
        {
            var copy = (GraphEdit)MemberwiseClone();
            if (HasValue) copy.value = GraphRuntimeUtil.CloneValue(value);
            if (ids != null) copy.ids = (string[])ids.Clone();
            return copy;
        }

        private static BaseNodeProcessor PortOwner(PortProcessor port, string argument)
        {
            var node = port?.Owner;
            if (node == null || node.GetPort(port.Name) != port) throw new ArgumentException("端口尚未挂载或已经移除。", argument);
            return node;
        }

        public static GraphEdit Link(PortProcessor output, PortProcessor input)
        {
            var from = PortOwner(output, nameof(output));
            var to = PortOwner(input, nameof(input));
            return new GraphEdit
            {
                op = "connect", from = GraphWorkflow.Id(from.ID), fromPort = output.Name,
                to = GraphWorkflow.Id(to.ID), toPort = input.Name,
                sourceOutput = output, sourceInput = input
            };
        }

        public static GraphEdit Unlink(BaseConnectionProcessor edge) => new GraphEdit
        {
            op = "disconnect", from = GraphWorkflow.Id(edge.FromNodeID), fromPort = edge.FromPortName,
            to = GraphWorkflow.Id(edge.ToNodeID), toPort = edge.ToPortName,
            sourceEdge = edge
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
            // TryParse 还允许正号、前导零和尾部空字符。直接检查规范形式，省去重新格式化 ID。
            if (!long.TryParse(id, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ||
                id[0] == '+' || id[id.Length - 1] == '\0' || id[0] == '-' && id[1] == '0' || id.Length > 1 && id[0] == '0')
                throw new FormatException($"无效节点 ID '{id}'，请使用十进制 Int64 字符串。");
            return number;
        }

        // 只返回完整通过校验的副本，原图不会收到中间事件。
        public static GraphEditResult Apply(Graph source, IReadOnlyList<GraphEdit> edits,
            Func<BaseGraphProcessor, GraphReport> validate = null)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (edits == null || edits.Count == 0) return Rejected("事务不能为空。");
            for (int i = 0; i < edits.Count; i++)
            {
                var edit = edits[i];
                if (edit == null) continue;
                var origin = edit.sourceNode?.Owner ?? edit.sourceEdge?.Owner ?? edit.sourceOutput?.Owner?.Owner ?? edit.sourceInput?.Owner?.Owner;
                if (origin != null && !ReferenceEquals(origin.Model, source) || !edit.Matches(origin))
                    return Rejected("编辑目标已失效或不属于源图。", i);
            }
            var copy = GraphRuntimeUtil.Clone(source).CreateProcessor();
            var translated = Translate(copy, edits, out var failure);
            return failure ?? ApplyOwned(copy, translated, validate);
        }

        internal static GraphEdit[] Translate(BaseGraphProcessor graph, IReadOnlyList<GraphEdit> edits, out GraphEditResult failure)
        {
            var translated = new GraphEdit[edits.Count];
            Dictionary<(long, string, long, string), BaseConnectionProcessor> edges = null;
            for (int i = 0; i < edits.Count; i++)
            {
                var edit = edits[i];
                if (edit == null) continue;
                if (edit.sourceEdge != null && edges == null)
                {
                    edges = new Dictionary<(long, string, long, string), BaseConnectionProcessor>();
                    foreach (var edge in graph.Connections)
                        edges[(edge.FromNodeID, edge.FromPortName, edge.ToNodeID, edge.ToPortName)] = edge;
                }
                translated[i] = edit.ForCopy(graph, edges);
                if (translated[i] != null) continue;
                failure = Rejected("无法在副本中定位编辑目标。", i);
                return null;
            }
            failure = null;
            return translated;
        }

        internal static GraphEditResult Rejected(string reason, int? index = null)
        {
            var report = new GraphReport();
            report.Error("InvalidEdit", reason);
            return new GraphEditResult { Report = report, FailedIndex = index };
        }

        // 调用者必须独占草稿。失败时应丢弃整份草稿，不可将编辑中的活动图传入此方法。
        public static GraphEditResult ApplyOwned(BaseGraphProcessor draft, IReadOnlyList<GraphEdit> edits,
            Func<BaseGraphProcessor, GraphReport> validate)
        {
            if (edits == null || edits.Count == 0) return Rejected("事务不能为空。");
            if (draft == null) throw new ArgumentNullException(nameof(draft));
            if (draft.NodeDefinitions == null) return Rejected("当前图未声明节点注册表。");
            if (GraphEditSession.Find(draft.Model) != null) return Rejected("活动文档请通过编辑会话提交。");
            for (int i = 0; i < edits.Count; i++)
                if (edits[i] != null && !edits[i].Matches(draft)) return Rejected("编辑目标已失效或属于其他图。", i);
            var command = new GraphEditCommand(draft, edits, validate, keepHistory: false);
            command.Execute();
            return command.Result;
        }
    }
}
