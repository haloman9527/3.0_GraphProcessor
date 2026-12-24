using System;
using System.Collections.Generic;
using Atom.GraphProcessor;
using Atom;
using Sirenix.OdinInspector;
using UnityEngine;

[CreateAssetMenu]
public class BTFlowGraphAsset : ScriptableObject, IGraphAsset
{
    [SerializeField] 
    private Graph data = new Graph(new FlowGraph());

    public Type GraphType => typeof(FlowGraph);

    public void SaveGraph(Graph graph) => this.data = graph;

    public Graph LoadGraph() => data;

    [Button]
    public void Reset()
    {
        SaveGraph(new Graph(new FlowGraph()));
    }
}

[Serializable]
public class FlowGraph : GraphData
{
    public long startNodeID;
}

[ViewModel(typeof(FlowGraph))]
public class FlowGraphProcessor : BaseGraphProcessor
{
    public static GraphNodeRegistry Definitions { get; } = new GraphNodeRegistry("flow")
        .Register<BTStartNodeDefinition>()
        .Register<BTMotionNodeDefinition>()
        .Configure(f => f.Use<IGraphDocumentReader>(new GraphDocumentReader<FlowGraph>(
            data => GraphWorkflow.Id(data.startNodeID),
            value => new FlowGraph { startNodeID = GraphTransaction.ParseId(value) })));
    public override GraphNodeRegistry NodeDefinitions => Definitions;

    private BTStartNodeProcessor StartNode { get; }
    private readonly List<BTBaseNodeProcessor> m_Pending = new List<BTBaseNodeProcessor>();
    private bool m_Dispatching;
    private int m_Remaining;

    public int StepBudget { get; set; } = 1024;
    public event Action<string> BudgetExceeded;

    // 每步把新增分支逆序压栈，按连线顺序深度优先执行。总量预算同时限制环与扇出。
    internal void Dispatch(PortProcessor output)
    {
        if (m_Dispatching)
        {
            Schedule(output);
            return;
        }

        m_Dispatching = true;
        m_Remaining = Math.Max(1, StepBudget);
        try
        {
            Schedule(output);
            m_Pending.Reverse();
            while (m_Pending.Count > 0)
            {
                var index = m_Pending.Count - 1;
                var next = m_Pending[index];
                m_Pending.RemoveAt(index);
                next.ExecuteStep();
                if (m_Pending.Count > index)
                    m_Pending.Reverse(index, m_Pending.Count - index);
            }
        }
        finally
        {
            m_Pending.Clear();
            m_Dispatching = false;
        }
    }

    private void Schedule(PortProcessor output)
    {
        foreach (var connection in output.Connections)
        {
            if (!(connection.ToNode is BTBaseNodeProcessor next))
                continue;
            if (m_Remaining == 0)
            {
                var message = $"[FlowBudget] 已达到单轮上限，停止在节点 {output.Owner.ID} 的 {output.Name}。";
                ReportDiagnostic(message);
                m_Pending.Clear();
                if (BudgetExceeded != null) BudgetExceeded(message);
                else Debug.LogError(message);
                return;
            }
            m_Remaining--;
            m_Pending.Add(next);
        }
    }

    public FlowGraphProcessor(Graph model) : base(model)
    {
        var flow = (FlowGraph)model.data;
        if (Nodes.TryGetValue(flow.startNodeID, out var _node) && _node is BTStartNodeProcessor)
        {
            StartNode = _node as BTStartNodeProcessor;
        }

        if (StartNode == null)
        {
            StartNode = AddNode<BTStartNode>(new InternalVector2Int(100, 100)) as BTStartNodeProcessor;
            flow.startNodeID = StartNode.ID;
        }
    }
}
