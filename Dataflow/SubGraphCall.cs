using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    // 只有宿主知道如何执行自己的图。每次调用都有独立的变量表，输出在整轮成功后一起发布。
    public interface ISubGraphRunner
    {
        GraphReport RunSubGraph(GraphEvaluationContext context);
    }

    public sealed partial class GraphEvaluationContext
    {
        private sealed class CallResult
        {
            internal object target;
            internal EvaluationPolicy requested, effective;
            internal long invocation;
            internal readonly Dictionary<string, object> inputs = new Dictionary<string, object>();
            internal readonly Dictionary<string, object> outputs = new Dictionary<string, object>();
        }

        private Dictionary<ISubGraphCall, CallResult> calls;
        private HashSet<object> activeGraphs;

        private bool TryCall(ISubGraphCall call, PortProcessor source, out object value)
        {
            value = null;
            if (preview) return Fail(source, "编辑预览不执行子图");
            var identity = call.TargetIdentity;
            if (identity == null) return Fail(source, "缺少子图资产");
            activeGraphs ??= new HashSet<object>();
            if (activeGraphs.Count >= 32) return Fail(source, "子图调用深度超过 32 层");
            if (activeGraphs.Contains(identity)) return Fail(source, "检测到子图循环引用");

            // 先求父图的实参。两个串联的调用节点可以合法地引用同一张子图。
            var policy = call.Policy;
            calls ??= new Dictionary<ISubGraphCall, CallResult>();
            bool reuse = calls.TryGetValue(call, out var last) && Equals(last.target, identity) && last.requested == policy;
            if (reuse && last.effective != EvaluationPolicy.Pure)
            {
                // 同一次采样先命中整组输出，不因读取另一个输出而重新触发上游随机输入。
                if (last.effective == EvaluationPolicy.PerRound || last.invocation == cache.CallId)
                {
                    Observe(last.effective);
                    return last.outputs.TryGetValue(source.Name, out value) || Fail(source, "子图输出不存在，请同步端口");
                }
                reuse = false;
            }
            var next = new CallResult { target = identity, requested = policy, invocation = cache.CallId };
            foreach (var input in source.Owner.InPorts)
            {
                if (input.Connections.Count == 0) continue;
                if (!TryRead(input, out object argument)) return false;
                next.inputs.Add(input.Name, argument);
                reuse = reuse && last.inputs.TryGetValue(input.Name, out var previous) && Equals(previous, argument);
            }
            if (reuse && last.inputs.Count == next.inputs.Count && last.outputs.TryGetValue(source.Name, out value)) return true;

            activeGraphs.Add(identity);
            try
            {
                var graph = call.CreateInvocation();
                if (!(graph is ISubGraphRunner runner)) return Fail(source, "目标图未提供子图执行器");
                var child = new GraphEvaluationContext
                {
                    activeGraphs = activeGraphs,
                    CaptureProviderErrors = CaptureProviderErrors,
                    invocationStates = States(source.Owner).Child(source.Owner.ID, identity)
                };
                if (trace.Sink != null) child.trace.AttachChild(trace, source.Owner.ID);
                foreach (var input in next.inputs) child.SetInput(graph, input.Key, input.Value);
                using var scope = child.BeginCall();
                var report = runner.RunSubGraph(child);
                if (!report.IsValid) return Fail(source, "子图执行失败，" + report.issues[0].message);
                foreach (var output in graph.Model.variables)
                    if (output.scope == VariableScope.Output) next.outputs.Add(output.id, child.ReadVariable(graph, output.id));
                if (!next.outputs.TryGetValue(source.Name, out value)) return Fail(source, "子图输出不存在，请同步端口");
                next.effective = policy == EvaluationPolicy.Auto ? child.observed : policy;
                Observe(next.effective);
                calls[call] = next;
                return true;
            }
            catch (Exception error) { return Fail(source, "子图调用失败，" + error.GetBaseException().Message); }
            finally { activeGraphs.Remove(identity); }
        }
    }
}
