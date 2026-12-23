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
public class AddNode : GraphNodeData
{
    public float inputA, inputB;
}

public sealed class AddNodeDefinition : NodeDefinition<AddNode>
{
    protected override void Define(NodeBuilder<AddNode> node)
    {
        node.Key(nameof(AddNode)).Menu("Add").Category("纯函数").Color(.21f, .64f, .44f)
            .Icon("plus").Tooltip("计算 A 与 B 的和。未接线时使用对应输入框的默认值。").Keywords("+", "加法", "求和", "jf", "jiafa", "math", "数学")
            .Input("InputA", n => n.inputA, "A", configure: p => p.Tooltip("第一个加数，接线后使用上游值"))
            .Input("InputB", n => n.inputB, "B", configure: p => p.Tooltip("第二个加数，接线后使用上游值"))
            .Output<float>(ConstValues.FLOW_OUT_PORT_NAME, EvaluationPolicy.Pure, "Result");
    }
}

[ViewModel(typeof(AddNode))]
public class AddNodeProcessor : BaseNodeProcessor, IGetPortValue, IGetPortValue<float>
{
    public AddNodeProcessor(GraphNode record) : base(record, MathWorkflow.Registry.Find(typeof(AddNode))) { }

    public object GetValue(GraphEvaluationContext context, string port) => ((IGetPortValue<float>)this).GetValue(context, port);

    float IGetPortValue<float>.GetValue(GraphEvaluationContext context, string port)
    {
        var inputAValue = context.Read<float>(Ports["InputA"]);
        var inputBValue = context.Read<float>(Ports["InputB"]);
        return inputAValue + inputBValue;
    }
}
