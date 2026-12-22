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
public class AddNode : BaseNode
{
    public float inputA, inputB;
}

public sealed class AddNodeDefinition : NodeDefinition<AddNode>
{
    protected override void Define(NodeBuilder<AddNode> node)
    {
        node.Menu("Add").Category("纯函数").Color(.21f, .64f, .44f)
            .Icon("plus").Tooltip("加法节点").Keywords("+", "加法", "求和", "jf", "jiafa", "math", "数学")
            .Input("InputA", n => n.inputA, "A")
            .Input("InputB", n => n.inputB, "B")
            .Output<float>(ConstValues.FLOW_OUT_PORT_NAME, "Result", cache: true);
    }
}

[ViewModel(typeof(AddNode))]
public class AddNodeProcessor : BaseNodeProcessor, IGetPortValue, IGetPortValue<float>
{
    public AddNodeProcessor(BaseNode model) : base(model, MathWorkflow.Registry.Find(typeof(AddNode))) { }

    public object GetValue(string port) => ((IGetPortValue<float>)this).GetValue(port);

    float IGetPortValue<float>.GetValue(string port)
    {
        var inputAValue = Ports["InputA"].GetConnectionValue<float>();
        var inputBValue = Ports["InputB"].GetConnectionValue<float>();
        return inputAValue + inputBValue;
    }
}
