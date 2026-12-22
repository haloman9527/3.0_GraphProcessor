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

using System.Collections.Generic;
using Atom;
using Atom.GraphProcessor;

[System.Serializable]
public class SubNode : BaseNode
{
    public float inputA, inputB;
    public List<string> ports = new List<string>();
}

public sealed class SubNodeDefinition : NodeDefinition<SubNode>
{
    protected override void Define(NodeBuilder<SubNode> node)
    {
        node.Menu("Sub").Category("纯函数").Color(.21f, .64f, .44f)
            .Icon("minus").Tooltip("减法节点").Keywords("-", "减法", "subtract", "jf", "jianfa", "math", "数学")
            .Input("InputA", n => n.inputA, "A")
            .Input("InputB", n => n.inputB, "B")
            .Output<float>(ConstValues.FLOW_OUT_PORT_NAME, "Result", cache: true);
    }
}

[ViewModel(typeof(SubNode))]
public class SubNodeProcessor : BaseNodeProcessor, IGetPortValue, IGetPortValue<float>
{
    public SubNodeProcessor(BaseNode model) : base(model, MathWorkflow.Registry.Find(typeof(SubNode))) { }

    public object GetValue(string port) => ((IGetPortValue<float>)this).GetValue(port);

    float IGetPortValue<float>.GetValue(string port)
    {
        var inputAValue = Ports["InputA"].GetConnectionValue<float>();
        var inputBValue = Ports["InputB"].GetConnectionValue<float>();
        return inputAValue - inputBValue;
    }
}
