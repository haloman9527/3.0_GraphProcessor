using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    // 引用宿主资产的节点不能静默丢失引用后导出为普通文档。
    public interface INativeAssetNode { }

    // 未声明能力的既有图保持原有行为，领域图可主动禁用不支持的变量操作。
    public interface IGraphVariablePolicy
    {
        bool SupportsVariables { get; }
        bool SupportsVariableWrites { get; }
    }

    public static class GraphCapabilities
    {
        private static readonly GraphFeatures fallback = GraphFeatures.Defaults();
        public static T Get<T>(BaseGraphProcessor graph) where T : class => graph?.NodeDefinitions?.Features.Get<T>();
        internal static GraphNodeRule Rule(BaseGraphProcessor graph, GraphNodeData model) =>
            (graph?.NodeDefinitions?.Features ?? fallback).Find(model.GetType());

        public static bool AllowsVariables(BaseGraphProcessor graph, bool write = false)
        {
            if (graph == null) return false;
            var policy = Get<IGraphVariablePolicy>(graph);
            return policy == null || policy.SupportsVariables && (!write || policy.SupportsVariableWrites);
        }

        internal static void RequireAccepted(BaseGraphProcessor graph, GraphNodeData model)
        {
            var rule = Rule(graph, model);
            if (rule != null && !rule.Accepts(graph, model))
                throw new InvalidOperationException($"[NodeRejected] {model.GetType().Name} 的参数不符合当前图的节点约束。");
        }

        public static bool Accepts(BaseGraphProcessor graph, GraphNodeData model)
        {
            if (graph == null || model == null) return false;
            var registry = graph.NodeDefinitions;
            var rule = Rule(graph, model);
            if (rule != null) return rule.Accepts(graph, model);
            return registry == null || registry.Find(model.GetType()) != null;
        }
    }

    // 命令由具体图声明。基础编辑器无需实现执行器或结果端口。
    public interface IGraphOperations
    {
        IReadOnlyList<string> Operations { get; }
        object Execute(string operation, out GraphReport report);
    }
}
