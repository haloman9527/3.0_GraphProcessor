using Atom.GraphProcessor;
using Atom;

[System.Serializable]
public class BTStartNode : BTBaseNode
{    
    public float CD;
}

public sealed class BTStartNodeDefinition : NodeDefinition<BTStartNode>
{
    protected override void Define(NodeBuilder<BTStartNode> node) => node.Key(nameof(BTStartNode))
        .Menu("行为开始节点").Category("流程").Icon("path").Color(.91f, .26f, .32f)
        .Keywords("入口", "开始", "start", "flow", "xwks")
        .Tooltip("行为流程的起点。沿执行输出依次进入各个分支。")
        .ExecutionInput(ConstValues.FLOW_IN_PORT_NAME, BasePort.Capacity.Multi)
        .ExecutionOutput(ConstValues.FLOW_OUT_PORT_NAME)
        .Property(n => n.CD, label: "冷却时间", configure: p => p.Tooltip("示例配置，单位为秒"))
        .Property(n => n.comment, label: "节点注释", configure: p => p.Multiline());
}

[ViewModel(typeof(BTStartNode))]
public class BTStartNodeProcessor : BTBaseNodeProcessor
{
    public BTStartNodeProcessor(BTStartNode model) : base(model)
    {
    }

    protected override void Execute()
    {
        FlowNext();
    }
}