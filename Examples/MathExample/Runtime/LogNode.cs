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

[System.Serializable]
public class LogNode : GraphNodeData { }

public sealed class LogNodeDefinition : NodeDefinition<LogNode>
{
    protected override void Define(NodeBuilder<LogNode> node)
    {
        node.Key(nameof(LogNode)).Menu("Log").Category("输出").Icon("log").Color(.22f, .53f, .86f)
            .Keywords("调试", "输出", "日志", "rz", "debug", "print", "math", "数学")
            .Tooltip("读取上游数据并输出日志。输入端口可接收任意普通数据类型，必须连接来源。")
            .RequiredInput<object>(ConstValues.FLOW_IN_PORT_NAME);
    }
}

[ViewModel(typeof(LogNode))]
public class LogNodeProcessor : BaseNodeProcessor
{
    public LogNodeProcessor(GraphNode record) : base(record, MathWorkflow.Registry.Find(typeof(LogNode))) { }

#if UNITY_5_3_OR_NEWER
    public void DebugInput() => DebugInput(new GraphEvaluationContext());

    public void DebugInput(GraphEvaluationContext context)
    {
        if (context.TryRead(Ports[ConstValues.FLOW_IN_PORT_NAME], out object value))
        {
            context.DebugOutput(ID, ConstValues.FLOW_IN_PORT_NAME, value);
            Debug.Log(value);
        }
        else
            Debug.LogError(context.LastError);
    }
#endif
}
