using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    [Serializable]
    public sealed class PortConversionNode : GraphNodeData
    {
        public string ruleId;
    }

    public sealed partial class PortConversionProcessor : BaseNodeProcessor, IBlueprintHeader
    {
        internal static void Register(GraphFeatures features) => features.Node<PortConversionNode>(
            (graph, model) => PortConverterRegistry.For(graph).FindExplicit(model.ruleId) != null,
            (graph, record) => new PortConversionProcessor(record, PortConverterRegistry.For(graph).FindExplicit(((PortConversionNode)record.data).ruleId)),
            "请通过重新连接更换转换规则。",
            (graph, node, result) =>
            {
                if (!(node is PortConversionProcessor processor) || processor.Rule == null ||
                    processor.Rule != PortConverterRegistry.For(graph).FindExplicit(((PortConversionNode)node.Model).ruleId) ||
                    node.GetPort("In")?.PortType != processor.Rule.Source || node.GetPort("Out")?.PortType != processor.Rule.Target)
                    result.Add($"[ConversionMismatch] 节点 #{node.ID} 的转换规则或端口失效。");
            },
            (model, info) =>
            {
                info.type = "$convert";
                info.parameters = new Dictionary<string, object> { ["rule"] = ((PortConversionNode)model).ruleId };
            });

        public string Category => "转换";
        public string IconName => "path";
        public IPortValueConverter Rule { get; }
        internal PortConversionProcessor(GraphNode record, IPortValueConverter rule) : base(record)
        {
            Rule = rule;
            Title = rule?.Label ?? "缺少转换规则";
            TitleColor = new InternalColor(.19f, .55f, .55f);
            Tooltip = rule == null ? ((PortConversionNode)Model).ruleId : $"{rule.Source.Name} → {rule.Target.Name} · {rule.Label}";
            if (rule == null) return;
            AddPort(new PortProcessor("In", BasePort.Direction.Left, BasePort.Capacity.Single, rule.Source) { DisplayName = rule.Source.Name });
            AddPort(new DataflowPort("Out", BasePort.Direction.Right, BasePort.Capacity.Multi, rule.Target)
                { Policy = rule.CanPreview ? EvaluationPolicy.Pure : EvaluationPolicy.Auto }
                .BindValue(PortValueMode.OutputComputed, label: rule.Target.Name));
        }

        // 旧边、占用的单连接端口和新节点在一次事务内处理，失败时恢复原始拓扑。
        public static GraphEditCommand Insert(PortProcessor from, PortProcessor to, string ruleId, InternalVector2Int position,
            BaseConnectionProcessor previous = null)
        {
            var graph = from?.Owner?.Owner;
            if (graph == null || to?.Owner?.Owner != graph || !from.IsActive || !to.IsActive ||
                previous != null && (previous.Owner != graph || previous.FromPort != from && previous.ToPort != to) ||
                !BaseGraphProcessor.PortCompatibility(from, to).Choices.Any(r => r.Id == ruleId))
                throw new ArgumentException("端口或转换规则已失效。");
            var node = graph.CreateProcessor(graph.CreateRecord(GraphProcessorUtil.GenerateId(), new PortConversionNode { ruleId = ruleId }, position));
            var edits = new List<GraphEdit>();
            var removed = new HashSet<BaseConnectionProcessor>();
            void Detach(BaseConnectionProcessor edge) { if (removed.Add(edge)) edits.Add(GraphEdit.Unlink(edge)); }
            if (previous != null) Detach(previous);
            if (from.Capacity == BasePort.Capacity.Single) foreach (var edge in from.Connections) Detach(edge);
            if (to.Capacity == BasePort.Capacity.Single) foreach (var edge in to.Connections) Detach(edge);
            edits.Add(GraphEdit.Add(node));
            edits.Add(GraphEdit.Link(from, node.Ports["In"]));
            edits.Add(GraphEdit.Link(node.Ports["Out"], to));
            return new GraphEditCommand(graph, edits);
        }
    }
}
