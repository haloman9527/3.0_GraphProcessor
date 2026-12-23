#region 注 释
/***
 *
 *  Title:
 *  
 *  Description:
 *  
 *  Date:
 *  Version:
 *  Writer: 半只龙虾人
 *  Github: https://github.com/haloman9527
 *  Blog: https://www.haloman.net/
 *
 */
#endregion

using Atom;
using Atom.GraphProcessor;

[System.Serializable]
public class SubNode : GraphNodeData
{
    public float inputA, inputB;
}

public sealed class SubNodeDefinition : NodeDefinition<SubNode>
{
    protected override void Define(NodeBuilder<SubNode> node)
    {
        node.Key(nameof(SubNode)).Menu("Sub").Category("纯函数").Color(.21f, .64f, .44f)
            .Icon("minus").Tooltip("计算 A 减去 B 的差。未接线时使用对应输入框的默认值。").Keywords("-", "减法", "subtract", "jf", "jianfa", "math", "数学")
            .Input("InputA", n => n.inputA, "A", configure: p => p.Tooltip("被减数，接线后使用上游值"))
            .Input("InputB", n => n.inputB, "B", configure: p => p.Tooltip("减数，接线后使用上游值"))
            .Output<float>(ConstValues.FLOW_OUT_PORT_NAME, EvaluationPolicy.Pure, "Result");
    }
}

[ViewModel(typeof(SubNode))]
public class SubNodeProcessor : BaseNodeProcessor, IGetPortValue, IGetPortValue<float>
{
    public SubNodeProcessor(GraphNode record) : base(record, MathWorkflow.Registry.Find(typeof(SubNode))) { }

    public object GetValue(GraphEvaluationContext context, string port) => ((IGetPortValue<float>)this).GetValue(context, port);

    float IGetPortValue<float>.GetValue(GraphEvaluationContext context, string port)
    {
        var inputAValue = context.Read<float>(Ports["InputA"]);
        var inputBValue = context.Read<float>(Ports["InputB"]);
        return inputAValue - inputBValue;
    }
}
