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

[NodeTooltip("浮点数节点")]
[NodeMenu("Float")]
[System.Serializable, NodeTitleColor(.88f, .56f, .21f)]
public class FloatNode : BaseNode
{
    public float num;
}

[ViewModel(typeof(FloatNode))]
public class FloatNodeProcessor : BaseNodeProcessor, IGetPortValue, IGetPortValue<float>, IBlueprintHeader
{
    public string Category => "常量";
    public string IconName => "number";

    public FloatNode TModel { get; }

    public float Value
    {
        get => TModel.num;
        set => SetFieldValue(ref TModel.num, value, nameof(FloatNode.num));
    }

    public override void SetParameter(GraphNodeRegistry.Parameter parameter, object value)
    {
        if (parameter.Name == "value") Value = (float)parameter.Normalize(value);
        else base.SetParameter(parameter, value);
    }

    public FloatNodeProcessor(FloatNode model) : base(model)
    {
        TModel = model;
        AddPort(new DataflowPort(ConstValues.FLOW_OUT_PORT_NAME, BasePort.Direction.Right, BasePort.Capacity.Multi, typeof(float))
        {
            CachePerEvaluation = true
        }.BindValue(PortValueMode.OutputConstant, "value", "Value"));
    }

    public object GetValue(string port)
    {
        return TModel.num;
    }

    float IGetPortValue<float>.GetValue(string port)
    {
        return TModel.num;
    }
}
