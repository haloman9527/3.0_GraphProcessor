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
public class FloatNode : GraphNodeData
{
    public float num;
}

public sealed class FloatNodeDefinition : NodeDefinition<FloatNode>
{
    protected override void Define(NodeBuilder<FloatNode> node)
    {
        node.Key(nameof(FloatNode)).Menu("Float").Category("常量").Icon("number").Color(.88f, .56f, .21f)
            .Keywords("浮点数", "fds", "常量", "数值", "constant", "math", "数学")
            .Tooltip("输出一个浮点常量。可在输出端口旁直接输入或拖动调值。")
            .ConstantOutput(n => n.num, label: "Value", parameter: "value", parameterLabel: "数值",
                configure: p => p.Step(.05).Tooltip("左右拖动调值，Shift 加速，Esc 取消"));
    }
}

[ViewModel(typeof(FloatNode))]
public class FloatNodeProcessor : BaseNodeProcessor, IGetPortValue, IGetPortValue<float>
{
    public FloatNode TModel { get; }

    public float Value
    {
        get => TModel.num;
        set => SetFieldValue(ref TModel.num, value, nameof(FloatNode.num));
    }

    public FloatNodeProcessor(GraphNode record) : base(record, MathWorkflow.Registry.Find(typeof(FloatNode))) => TModel = (FloatNode)Model;

    public object GetValue(GraphEvaluationContext context, string port)
    {
        return TModel.num;
    }

    float IGetPortValue<float>.GetValue(GraphEvaluationContext context, string port)
    {
        return TModel.num;
    }
}
