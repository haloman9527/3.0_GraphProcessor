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
using Atom.GraphProcessor;
using UnityEngine;

public class SampleGraphTest : GraphAssetOwner<SampleGraphAsset, SampleGraphProcessor>, IGraphDebugSource
{
    private readonly GraphEvaluationContext m_Evaluation = new GraphEvaluationContext();
    public System.Func<IGraphExecutionSource, int, System.IDisposable> ObserveFrame { get; set; }
    public event System.Action Disabled;
    private void OnDisable() => Disabled?.Invoke();

    private void Update()
    {
        var graph = T_Graph;
        if (graph == null)
            return;

        m_Evaluation.BeginRound();
        using var observation = ObserveFrame?.Invoke(m_Evaluation, Time.frameCount);
        using var call = m_Evaluation.BeginCall();
        foreach (var node in graph.Nodes.Values)
        {
            if (node is LogNodeProcessor debugNode)
            {
                debugNode.DebugInput(m_Evaluation);
            }
        }
    }
}
