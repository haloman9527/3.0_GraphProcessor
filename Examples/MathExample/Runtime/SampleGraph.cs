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
using System;
using System.Collections.Generic;

[Serializable]
public class SampleGraph : BaseGraph { }

[ViewModel(typeof(SampleGraph))]
public class SampleGraphProcessor : BaseGraphProcessor, IGraphProfile, IGraphExporter, IGraphOperations
{
    public SampleGraphProcessor(BaseGraph model) : base(model) { }

    public string Kind => "math";
    public GraphNodeRegistry Registry => MathWorkflow.Registry;
    public GraphReport Validate(bool includeTopology) => MathWorkflow.Validate(this, includeTopology);
    public object ExportDocument() => MathDocument.Export(this);
    public IReadOnlyList<string> Operations { get; } = Array.AsReadOnly(new[] { "run" });
    public object Execute(string operation, out GraphReport report)
    {
        if (operation != "run") throw new NotSupportedException(operation);
        var result = MathWorkflow.Run(this);
        report = result.report;
        return result;
    }

    public override GraphValidationResult ValidateModel()
    {
        var result = base.ValidateModel();
        // 历史图也检查环，保留原始边供定位。按入度消除无环节点，避免深递归。
        var degree = new Dictionary<long, int>();
        var sources = new Queue<BaseNodeProcessor>();
        foreach (var node in Nodes.Values)
        {
            var count = 0;
            foreach (var port in node.Ports.Values)
                if (port.Direction.IsInput()) count += port.Connections.Count;
            degree.Add(node.ID, count);
            if (count == 0) sources.Enqueue(node);
        }
        int processed = 0;
        while (sources.Count != 0)
        {
            var source = sources.Dequeue();
            processed++;
            foreach (var port in source.Ports.Values)
            {
                if (!port.Direction.IsOutput()) continue;
                foreach (var edge in port.Connections)
                    if (--degree[edge.ToNodeID] == 0) sources.Enqueue(edge.ToNode);
            }
        }
        if (processed != Nodes.Count) result.Add("[Cycle] 数学图存在循环依赖，请断开回边。");
        return result;
    }

    protected override bool CheckGraphRules(PortProcessor from, PortProcessor to, out string error)
    {
        var seen = new HashSet<BaseNodeProcessor>();
        var pending = new Stack<BaseNodeProcessor>();
        pending.Push(to.Owner);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (current == from.Owner)
            {
                error = $"节点 {from.Owner.ID} → {to.Owner.ID} 会形成循环依赖。";
                return false;
            }
            if (!seen.Add(current)) continue;
            foreach (var port in current.Ports.Values)
            {
                if (!port.Direction.IsOutput()) continue;
                foreach (var edge in port.Connections) pending.Push(edge.ToNode);
            }
        }
        error = null;
        return true;
    }
}
