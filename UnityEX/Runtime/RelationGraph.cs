using System;

namespace Atom.GraphProcessor
{
    // 基础关系图可表达双向引用、孤立节点和空图，无执行入口。
    [Serializable]
    public sealed class RelationGraph : BaseGraph { }

    [Serializable, NodeMenu("关系/条目"), NodeTitle("条目")]
    public sealed class RelationNode : BaseNode
    {
        public string label = "条目";
        public bool enabled = true;
        public int priority;
    }

    [ViewModel(typeof(RelationNode))]
    public sealed class RelationNodeProcessor : BaseNodeProcessor
    {
        public override void OnParameterChanged(string name)
        {
            if (name == "label") Title = ((RelationNode)Model).label;
        }

        public RelationNodeProcessor(RelationNode node) : base(node)
        {
            Title = node.label;
            AddPort(new PortProcessor("in", BasePort.Direction.Left, BasePort.Capacity.Multi));
            AddPort(new PortProcessor("out", BasePort.Direction.Right, BasePort.Capacity.Multi));
        }

    }

    [ViewModel(typeof(RelationGraph))]
    public sealed class RelationGraphProcessor : BaseGraphProcessor, IGraphProfile, IGraphExporter, IGraphVariablePolicy
    {
        public static GraphNodeRegistry NodesRegistry { get; } = new GraphNodeRegistry()
            .Register<RelationNode>("item",
                GraphNodeRegistry.Parameter.Bind<RelationNode,string>("label", "名称", n => n.label, (n,v) => n.label = v),
                GraphNodeRegistry.Parameter.Bind<RelationNode,bool>("enabled", "启用", n => n.enabled, (n,v) => n.enabled = v),
                GraphNodeRegistry.Parameter.Bind<RelationNode,int>("priority", "优先级", n => n.priority, (n,v) => n.priority = v));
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
