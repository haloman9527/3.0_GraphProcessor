using System;
using System.Collections.Generic;
using Atom.GraphProcessor;

[Serializable]
public sealed class MathOutput
{
    public string node;
    public float value;
}

[Serializable]
public sealed class MathRun
{
    public GraphReport report;
    public List<MathOutput> outputs = new List<MathOutput>();
    public int cacheHits;
    public List<GraphTraceEntry> trace;
    public bool traceTruncated;
}

public static class MathWorkflow
{
    public static GraphNodeRegistry Registry { get; } = new GraphNodeRegistry()
        .Register<FloatNode>("FloatNode", GraphNodeRegistry.Parameter.Bind<FloatNode,float>("value", "数值", n => n.num, (n,v) => n.num = v))
        .Register<AddNode>("AddNode")
        .Register<SubNode>("SubNode")
        .Register<LogNode>("LogNode");

    public static string ResultPort(Type model) => model == typeof(LogNode) ? ConstValues.FLOW_IN_PORT_NAME : null;

    public static GraphEditResult Apply(MathDocument source, IReadOnlyList<GraphEdit> edits) =>
        GraphTransaction.ApplyOwned(source.Build(), Registry, edits, graph => Validate((SampleGraphProcessor)graph));

    public static GraphReport Validate(SampleGraphProcessor graph, bool includeTopology = false)
    {
        var report = GraphWorkflow.Inspect(graph, includeTopology);
        if (!report.IsValid) return report;
        bool hasOutput = false;
        foreach (var node in graph.Nodes.Values)
        {
            var entry = Registry.Find(node.ModelType);
            if (entry == null) report.Error("UnknownNode", "此节点未注册。", GraphWorkflow.Id(node.ID));
            if (ResultPort(node.ModelType) != null) hasOutput = true;
            if (node is FloatNodeProcessor input && (float.IsInfinity(input.Value) || float.IsNaN(input.Value)))
                report.Error("InvalidNumber", "输入必须是有限浮点数。", GraphWorkflow.Id(node.ID));
            foreach (var port in node.Ports.Values)
                if (port.Direction.IsInput() && port.Connections.Count == 0)
                    report.Error("MissingInput", "必需输入未连接。", GraphWorkflow.Id(node.ID), port.Name);
        }
        if (!hasOutput) report.Error("MissingOutput", "数学图至少需要一个 Log 输出节点。");
        return report;
    }

    // 每次调用独立分配上下文，整轮成功后才对外发布结果。
    public static MathRun Run(SampleGraphProcessor graph, bool trace = false)
    {
        var run = new MathRun { report = Validate(graph) };
        if (!run.report.IsValid) return run;
        var context = new GraphEvaluationContext();
        if (trace)
        {
            context.EnableTrace();
            run.trace = context.Trace;
        }
        var ids = new List<long>(graph.Nodes.Keys);
        ids.Sort();
        foreach (var id in ids)
        {
            var log = graph.Nodes[id];
            var resultPort = ResultPort(log.ModelType);
            if (resultPort == null) continue;
            var input = log.Ports[resultPort];
            if (!context.TryRead(input, out float value) || float.IsNaN(value) || float.IsInfinity(value))
            {
                run.report.Error("EvaluationFailed", context.LastError ?? "结果超出有限浮点数范围。", GraphWorkflow.Id(id), input.Name);
                run.cacheHits = context.CacheHits;
                run.traceTruncated = context.TraceTruncated;
                run.outputs.Clear();
                return run;
            }
            run.outputs.Add(new MathOutput { node = GraphWorkflow.Id(id), value = value });
        }
        run.cacheHits = context.CacheHits;
        run.traceTruncated = context.TraceTruncated;
        return run;
    }
}
