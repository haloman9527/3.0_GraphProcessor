using Atom.GraphProcessor;
using Atom;
using System;

[Serializable]
public class BTMotionNode : BTBaseNode
{
    public string configmotionName = string.Empty;
    public string resPath = string.Empty;
}

public sealed class BTMotionNodeDefinition : NodeDefinition<BTMotionNode>
{
    protected override void Define(NodeBuilder<BTMotionNode> node) => node.Key(nameof(BTMotionNode))
        .Menu("动画状态").Category("流程").Icon("layers").Color(.22f, .53f, .86f)
        .Keywords("动作", "动画", "motion", "animation", "dhzt")
        .Tooltip("配置动画名称并查看资源路径。示例执行时继续向下游分发信号。")
        .ExecutionInput(ConstValues.FLOW_IN_PORT_NAME, BasePort.Capacity.Multi)
        .ExecutionOutput(ConstValues.FLOW_OUT_PORT_NAME)
        .Property(n => n.configmotionName, label: "动画名称")
        .Property(n => n.resPath, label: "资源路径", configure: p => p.EnabledWhen(_ => false))
        .Property(n => n.comment, label: "节点注释", configure: p => p.Multiline());
}

[ViewModel(typeof(BTMotionNode))]
public class BTMotionNodeProcessor : BTBaseNodeProcessor
{
    public BTMotionNodeProcessor(BTMotionNode model) : base(model)
    {
        
    }

    protected override void Execute()
    {
        FlowNext();
    }
}
