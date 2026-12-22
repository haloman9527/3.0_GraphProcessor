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
    private FlowGraph data;

    public Type GraphType => typeof(FlowGraph);

    public void SaveGraph(BaseGraph graph) => this.data = (FlowGraph)graph;

    public BaseGraph LoadGraph() => data;

    [Button]
    public void Reset()
    {
        SaveGraph(new FlowGraph());
    }
}

[Serializable]
public class FlowGraph : BaseGraph
{
    public long startNodeID;
}

[ViewModel(typeof(FlowGraph))]
public class FlowGraphProcessor : BaseGraphProcessor, IGraphProfile
{
    internal static GraphNodeRegistry Definitions { get; } = new GraphNodeRegistry()
        .Register<BTStartNodeDefinition>()
        .Register<BTMotionNodeDefinition>();
    public GraphNodeRegistry Registry => Definitions;
    public string Kind => "flow";
    public GraphReport Validate(bool includeTopology) => GraphWorkflow.Inspect(this, includeTopology);

    private BTStartNodeProcessor StartNode { get; }
    private readonly List<BTBaseNodeProcessor> m_Pending = new List<BTBaseNodeProcessor>();
    private bool m_Dispatching;
    private int m_Remaining;

    public int StepBudget { get; set; } = 1024;
    public event Action<string> BudgetExceeded;

    // 每步把新增分支逆序压栈，保持旧图深度优先顺序。总量预算同时限制环与扇出。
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

    public FlowGraphProcessor(FlowGraph model) : base(model)
    {
        if (Nodes.TryGetValue(model.startNodeID, out var _node) && _node is BTStartNodeProcessor)
        {
            StartNode = _node as BTStartNodeProcessor;
        }

        if (StartNode == null)
        {
            StartNode = AddNode(new BTStartNode() { position = new InternalVector2Int(100, 100) }) as BTStartNodeProcessor;
            model.startNodeID = StartNode.ID;
        }
    }
}
