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

[NodeMenu("Sub")]
[System.Serializable, NodeTitleColor(.21f, .64f, .44f)]
public class SubNode : BaseNode
{
    public float inputA, inputB;
    public List<string> ports = new List<string>();
}

[ViewModel(typeof(SubNode))]
public class SubNodeProcessor : BaseNodeProcessor, IGetPortValue, IGetPortValue<float>, IBlueprintHeader
{
    public string Category => "纯函数";
    public string IconName => "minus";

    public SubNodeProcessor(BaseNode model) : base(model)
    {
        AddPort(new PortProcessor("InputA", BasePort.Direction.Left, BasePort.Capacity.Single, typeof(float))
            .BindValue(PortValueMode.InputDefault, "inputA", "A"));
        AddPort(new PortProcessor("InputB", BasePort.Direction.Left, BasePort.Capacity.Single, typeof(float))
            .BindValue(PortValueMode.InputDefault, "inputB", "B"));
        AddPort(new DataflowPort(ConstValues.FLOW_OUT_PORT_NAME, BasePort.Direction.Right, BasePort.Capacity.Multi, typeof(float))
        {
            CachePerEvaluation = true
        }.BindValue(PortValueMode.OutputComputed, label: "Result"));
    }

    public object GetValue(string port) => ((IGetPortValue<float>)this).GetValue(port);

    float IGetPortValue<float>.GetValue(string port)
    {
        var inputAValue = Ports["InputA"].GetConnectionValue<float>();
        var inputBValue = Ports["InputB"].GetConnectionValue<float>();
        return inputAValue - inputBValue;
    }
}
