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
    public static GraphNodeRegistry Registry { get; } = new GraphNodeRegistry("math")
#if UNITY_5_3_OR_NEWER
        .Register<SubGraphNodeDefinition>()
        .Register<RandomSampleNodeDefinition>()
#endif
        .Register<FloatNodeDefinition>()
        .Register<AddNodeDefinition>()
        .Register<SubNodeDefinition>()
        .Register<LogNodeDefinition>()
        .Configure(f => f.Use<IGraphDocumentReader>(new GraphDocumentReader<SampleGraph>())
            .Use<GraphValidator>(ValidateMath)
            .Use<Func<IGraphValuePreview>>(GraphEvaluationContext.CreatePreview));

    public static string ResultPort(Type model) => model == typeof(LogNode) ? ConstValues.FLOW_IN_PORT_NAME : null;

    private static void ValidateMath(BaseGraphProcessor graph, GraphReport report)
    {
        bool hasOutput = graph.Model.variables.Exists(v => v.scope == VariableScope.Output);
        foreach (var node in graph.Nodes.Values)
        {
            var entry = node.Definition;
            if (!GraphCapabilities.Accepts(graph, node.Model)) report.Error("UnknownNode", "此节点未注册。", GraphWorkflow.Id(node.ID));
            if (ResultPort(node.ModelType) != null) hasOutput = true;
            if (entry != null)
                foreach (var parameter in entry.Parameters.Values)
                    if (parameter.Read(node.Model) is float number && (float.IsInfinity(number) || float.IsNaN(number)))
                        report.Error("InvalidNumber", "输入必须是有限浮点数。", GraphWorkflow.Id(node.ID), parameter.Name);
            foreach (var port in node.Ports.Values)
                if (port.Direction.IsInput() && port.Connections.Count == 0 && port.Condition == ConditionState.Active && port.ValueMode != PortValueMode.InputDefault && !(node is ISubGraphCall))
                    report.Error("MissingInput", "必需输入未连接。", GraphWorkflow.Id(node.ID), port.Name);
        }
        if (!hasOutput) report.Error("MissingOutput", "数学图至少需要一个 Log 节点或输出参数。");
    }

    // 每次调用独立分配上下文，整轮成功后才对外发布结果。
    public static MathRun Run(SampleGraphProcessor graph, bool trace = false) => Run(graph, new GraphEvaluationContext(), trace);

    // 传入显式上下文时，调用者使用 BeginRound 控制轮次，并可以在执行前注入输入、执行后读取输出。
    public static MathRun Run(SampleGraphProcessor graph, GraphEvaluationContext context, bool trace = false) =>
        RunCore(graph, context, trace, false);

    // 调试遵循场景 Log 的任意类型输入，保留常规数学接口的浮点结果契约。
    public static void DebugRun(SampleGraphProcessor graph, GraphEvaluationContext context)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));
        var run = RunCore(graph, context, false, true);
        foreach (var issue in run.report.issues)
            context.DebugError(long.TryParse(issue.node, out var id) ? id : (long?)null, issue.port, issue.message);
        if (!run.report.IsValid) return;
        foreach (var variable in graph.Model.variables)
            if (variable.scope == VariableScope.Output)
                context.DebugOutput(null, variable.name, context.ReadVariable(graph, variable.id));
    }

    private static MathRun RunCore(SampleGraphProcessor graph, GraphEvaluationContext context, bool trace, bool debug)
    {
        var run = new MathRun { report = graph.Validate() };
        if (!run.report.IsValid) return run;
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (trace)
        {
            context.EnableTrace();
            run.trace = context.Trace;
        }
        using var call = context.BeginCall();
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
            float value = default;
            bool success;
            if (debug)
            {
                success = context.TryRead(input, out object raw) &&
                    (!(raw is float number) || !float.IsNaN(number) && !float.IsInfinity(number));
                if (success) context.DebugOutput(id, input.Name, raw);
            }
            else success = context.TryRead(input, out value) && !float.IsNaN(value) && !float.IsInfinity(value);
            if (!success)
            {
                run.report.Error("EvaluationFailed", context.LastError ?? "结果超出有限浮点数范围。", GraphWorkflow.Id(id), input.Name);
                run.cacheHits = context.CacheHits;
                run.traceTruncated = context.TraceTruncated;
                run.outputs.Clear();
                return run;
            }
            if (!debug) run.outputs.Add(new MathOutput { node = GraphWorkflow.Id(id), value = value });
        }
        run.cacheHits = context.CacheHits;
        run.traceTruncated = context.TraceTruncated;
        writes.Commit();
        return run;
    }
}
