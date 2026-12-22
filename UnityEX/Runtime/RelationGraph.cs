using System;

namespace Atom.GraphProcessor
{
    // 基础关系图可表达双向引用、孤立节点和空图，无执行入口。
    [Serializable]
    public sealed class RelationGraph : BaseGraph { }

    [Serializable]
    public sealed class RelationNode : BaseNode
    {
        public string label = "条目";
        public bool enabled = true;
        public int priority;
    }

    public sealed class RelationNodeDefinition : NodeDefinition<RelationNode>
    {
        protected override void Define(NodeBuilder<RelationNode> node) => node.Key("item")
            .Menu("关系/条目").Category("关系").Icon("graph").Color(.25f, .57f, .73f)
            .Keywords("条目", "关系", "item", "relation", "引用")
            .Tooltip("表示一个关系条目，允许多个来源和去向，也可以独立存在或形成环路。")
            .RequiredInput<object>("in", BasePort.Capacity.Multi).DataOutput<object>("out")
            .Property(n => n.label, label: "名称").Property(n => n.enabled, label: "启用")
            .Property(n => n.priority, label: "优先级");
    }

    [ViewModel(typeof(RelationNode))]
    public sealed class RelationNodeProcessor : BaseNodeProcessor
    {
        public override void OnParameterChanged(string name)
        {
            if (name == "label") Title = ((RelationNode)Model).label;
        }

        public RelationNodeProcessor(RelationNode node) : base(node, RelationGraphProcessor.NodesRegistry.Find(typeof(RelationNode)))
        {
            Title = node.label;
        }
    }

    [ViewModel(typeof(RelationGraph))]
    public sealed class RelationGraphProcessor : BaseGraphProcessor, IGraphProfile, IGraphExporter, IGraphVariablePolicy
    {
        public static GraphNodeRegistry NodesRegistry { get; } = new GraphNodeRegistry()
            .Register<RelationNodeDefinition>();
        public RelationGraphProcessor(RelationGraph model) : base(model) { }
        public bool SupportsVariables => false;
        public bool SupportsVariableWrites => false;
        public string Kind => "relation";
        public GraphNodeRegistry Registry => NodesRegistry;
        public GraphReport Validate(bool includeTopology)
        {
            var report = GraphWorkflow.Inspect(this, includeTopology);
            foreach (var node in Nodes.Values)
                if (!(node.Model is RelationNode)) report.Error("UnknownNode", "关系图包含未注册的节点。", GraphWorkflow.Id(node.ID));
            return report;
        }
        public object ExportDocument() => GraphDocument.Export(this, this);
    }
}
