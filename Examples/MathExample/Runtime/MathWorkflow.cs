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
        .Register<AddNode>("AddNode",
            GraphNodeRegistry.Parameter.Bind<AddNode,float>("inputA", "A", n => n.inputA, (n,v) => n.inputA = v),
            GraphNodeRegistry.Parameter.Bind<AddNode,float>("inputB", "B", n => n.inputB, (n,v) => n.inputB = v))
        .Register<SubNode>("SubNode",
            GraphNodeRegistry.Parameter.Bind<SubNode,float>("inputA", "A", n => n.inputA, (n,v) => n.inputA = v),
            GraphNodeRegistry.Parameter.Bind<SubNode,float>("inputB", "B", n => n.inputB, (n,v) => n.inputB = v))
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
            if (entry == null && !(node.Model is GraphVariableNode)) report.Error("UnknownNode", "此节点未注册。", GraphWorkflow.Id(node.ID));
            if (ResultPort(node.ModelType) != null) hasOutput = true;
            if (entry != null)
                foreach (var parameter in entry.Parameters.Values)
                    if (parameter.Read(node.Model) is float number && (float.IsInfinity(number) || float.IsNaN(number)))
                        report.Error("InvalidNumber", "输入必须是有限浮点数。", GraphWorkflow.Id(node.ID), parameter.Name);
            foreach (var port in node.Ports.Values)
                if (port.Direction.IsInput() && port.Connections.Count == 0 && port.ValueMode != PortValueMode.InputDefault)
                    report.Error("MissingInput", "必需输入未连接。", GraphWorkflow.Id(node.ID), port.Name);
        }
        if (!hasOutput) report.Error("MissingOutput", "数学图至少需要一个 Log 输出节点。");
        return report;
    }

    // 每次调用独立分配上下文，整轮成功后才对外发布结果。
    public static MathRun Run(SampleGraphProcessor graph, bool trace = false) => Run(graph, new GraphEvaluationContext(), trace);

    // 传入显式上下文时，调用者使用 BeginRound 控制轮次，并可以在执行前注入输入、执行后读取输出。
    public static MathRun Run(SampleGraphProcessor graph, GraphEvaluationContext context, bool trace = false)
    {
        var run = new MathRun { report = Validate(graph) };
        if (!run.report.IsValid) return run;
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (trace)
        {
            context.EnableTrace();
            run.trace = context.Trace;
        }
        using var writes = context.BeginVariableTransaction();
        var ids = new List<long>(graph.Nodes.Keys);
        ids.Sort();
        // Set 按节点 ID 顺序执行，读取先前写入的值。日志统一读取全部写入后的结果。
        foreach (var id in ids)
        {
            if (!(graph.Nodes[id] is GraphVariableProcessor writer) || !writer.Reference.write) continue;
            if (context.TryWriteVariable(writer)) continue;
            run.report.Error("VariableWriteFailed", context.LastError, GraphWorkflow.Id(id), "Value");
            run.cacheHits = context.CacheHits;
            run.traceTruncated = context.TraceTruncated;
            return run;
        }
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
        writes.Commit();
        return run;
    }
}
