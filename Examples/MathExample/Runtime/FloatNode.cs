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
public class FloatNode : BaseNode
{
    public float num;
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

    public FloatNodeProcessor(FloatNode model) : base(model, MathWorkflow.Registry.Find(typeof(FloatNode))) => TModel = model;

    public object GetValue(string port)
    {
        return TModel.num;
    }

    float IGetPortValue<float>.GetValue(string port)
    {
        return TModel.num;
    }
}
