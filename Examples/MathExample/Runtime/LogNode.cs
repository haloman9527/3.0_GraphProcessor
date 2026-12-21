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
#if UNITY_5_3_OR_NEWER
using UnityEngine;
#endif

[NodeMenu("Log")]
public class LogNode : BaseNode { }

[ViewModel(typeof(LogNode))]
public class LogNodeProcessor : BaseNodeProcessor
{
    public LogNodeProcessor(BaseNode model) : base(model)
    {
        AddPort(new PortProcessor(ConstValues.FLOW_IN_PORT_NAME, BasePort.Direction.Left, BasePort.Capacity.Single));
    }

#if UNITY_5_3_OR_NEWER
    public void DebugInput() => DebugInput(new GraphEvaluationContext());

    public void DebugInput(GraphEvaluationContext context)
    {
        if (context.TryRead(Ports[ConstValues.FLOW_IN_PORT_NAME], out object value))
            Debug.Log(value);
        else
            Debug.LogError(context.LastError);
    }
#endif
}
