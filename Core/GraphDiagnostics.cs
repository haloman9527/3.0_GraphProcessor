using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    // 规则属于图类型的注册表，不写入节点或资产。仅显式诊断调用，避免在求值和历史操作中重复执行。
    public sealed partial class GraphNodeRegistry
    {
        public GraphDiagnosticRules Rules { get; } = new GraphDiagnosticRules();
    }

    public sealed class GraphDiagnosticRules
    {
        private bool frozen;
        internal void Freeze() => frozen = true;

        private readonly List<(string name, Action<BaseGraphProcessor, GraphReport> check)> rules =
            new List<(string, Action<BaseGraphProcessor, GraphReport>)>();

        public GraphDiagnosticRules Register(string name, Action<BaseGraphProcessor, GraphReport> check)
        {
            if (frozen) throw new InvalidOperationException("图配置已经冻结。");
            if (string.IsNullOrWhiteSpace(name) || rules.Exists(r => r.name == name))
                throw new ArgumentException("诊断规则名称不能为空或重复。", nameof(name));
            rules.Add((name, check ?? throw new ArgumentNullException(nameof(check))));
            return this;
        }

        internal void Apply(BaseGraphProcessor graph, GraphReport result)
        {
            foreach (var rule in rules.ToArray())
            {
                // 每个规则独立收集问题，异常不能清除其他规则的结果。
                var findings = new GraphReport();
                try { rule.check(graph.ValidationCopy(), findings); }
                catch (Exception ex) { result.Error("RuleFailed", $"规则 {rule.name} 失败，{ex.GetBaseException().Message}"); }
                result.issues.AddRange(findings.issues);
                result.warnings.AddRange(findings.warnings);
            }
        }
    }

    public static class GraphDiagnostics
    {
        public static GraphReport Check(BaseGraphProcessor graph, GraphDiagnosticRules extra = null, bool includeTopology = false)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            GraphReport report;
            try { report = graph.Validate(includeTopology); }
            catch (Exception ex)
            {
                report = new GraphReport { graphType = graph.ModelType.FullName };
                report.Error("ValidationFailed", ex.GetBaseException().Message);
            }
            var registered = graph.NodeDefinitions?.Rules;
            registered?.Apply(graph, report);
            if (extra != registered) extra?.Apply(graph, report);
            Deduplicate(report.issues);
            Deduplicate(report.warnings);
            return report;
        }

        private static void Deduplicate(List<GraphIssue> issues)
        {
            if (issues.Count < 2) return;
            var seen = new HashSet<(string, string, string, string)>();
            issues.RemoveAll(item => !seen.Add((item.code, item.node, item.port, item.message)));
        }

        // 部分数据图允许单独存在的节点，此规则由业务选择启用。
        public static void IsolatedNodes(BaseGraphProcessor graph, GraphReport report)
        {
            foreach (var node in graph.Nodes.Values)
            {
                bool connected = false;
                foreach (var port in node.Ports.Values)
                    if (port.Connections.Count > 0) { connected = true; break; }
                if (!connected) report.Warn("IsolatedNode", "节点没有连接。", GraphWorkflow.Id(node.ID));
            }
        }

        // 结构依赖包含停用线和执行线。按最短距离遍历，同一节点只出现一次，回边不返回起点。
        public static IReadOnlyList<(long id, int depth)> Dependencies(BaseNodeProcessor start, bool upstream)
        {
            if (start == null) throw new ArgumentNullException(nameof(start));
            var result = new List<(long, int)>();
            var seen = new HashSet<long> { start.ID };
            var pending = new Queue<(BaseNodeProcessor node, int depth)>();
            pending.Enqueue((start, 0));
            while (pending.Count != 0)
            {
                var (node, depth) = pending.Dequeue();
                foreach (var port in upstream ? node.InPorts : node.OutPorts)
                    foreach (var edge in port.Connections)
                    {
                        var next = upstream ? edge.FromNode : edge.ToNode;
                        if (next == null || !seen.Add(next.ID)) continue;
                        result.Add((next.ID, depth + 1));
                        pending.Enqueue((next, depth + 1));
                    }
            }
            return result;
        }
    }
}
