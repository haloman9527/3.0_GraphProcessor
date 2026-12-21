using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    // 图处理器按需提供可编辑的节点集合。未接入的已有图依然可以检查拓扑。
    public interface IGraphProfile
    {
        string Kind { get; }
        GraphNodeRegistry Registry { get; }
        GraphReport Validate(bool includeTopology);
    }

    // 未声明能力的既有图保持原有行为，领域图可主动禁用不支持的变量操作。
    public interface IGraphVariablePolicy
    {
        bool SupportsVariables { get; }
        bool SupportsVariableWrites { get; }
    }

    public static class GraphCapabilities
    {
        public static bool AllowsVariables(BaseGraphProcessor graph, bool write = false) => graph != null &&
            (!(graph is IGraphVariablePolicy policy) || policy.SupportsVariables && (!write || policy.SupportsVariableWrites));

        public static bool Accepts(BaseGraphProcessor graph, BaseNode model, GraphNodeRegistry registry = null)
        {
            if (graph == null || model == null) return false;
            if (model is GraphVariableNode link) return AllowsVariables(graph, link.write);
            registry ??= (graph as IGraphProfile)?.Registry;
            return registry == null || registry.Find(model.GetType()) != null;
        }
    }

    public interface IGraphExporter
    {
        object ExportDocument();
    }

    // 命令由具体图声明。基础编辑器无需实现执行器或结果端口。
    public interface IGraphOperations
    {
        IReadOnlyList<string> Operations { get; }
        object Execute(string operation, out GraphReport report);
    }

    // 通用文档只持久化注册参数、节点位置和拓扑，保留有语义的连线顺序。
    public sealed class GraphDocument
    {
        public sealed class Node
        {
            public string id, type;
            public int x, y;
            public Dictionary<string,object> parameters = new Dictionary<string,object>();
        }

        public int version;
        public string kind;
        public List<Node> nodes;
        public List<GraphLinkInfo> connections;

        public BaseGraphProcessor Build<T>(string expectedKind, GraphNodeRegistry registry) where T : BaseGraph, new()
        {
            if (version != 1 || kind != expectedKind || nodes == null || connections == null)
                throw new FormatException($"需要完整的 {expectedKind} v1 文档。");
            var model = new T();
            foreach (var node in nodes)
            {
                if (node?.parameters == null) throw new FormatException("节点或参数集合为空。");
                var entry = registry.Find(node.type) ?? throw new FormatException($"未注册节点 {node.type}。");
                var data = entry.Create();
                data.id = GraphTransaction.ParseId(node.id);
                data.position = new InternalVector2Int(node.x, node.y);
                foreach (var pair in node.parameters)
                {
                    var p = entry.Find(pair.Key) ?? throw new FormatException($"{node.id} 参数 {pair.Key} 未注册。");
                    p.Set(data, pair.Value);
                }
                model.nodes.Add(data);
            }
            foreach (var edge in connections)
            {
                if (edge == null) throw new FormatException("连线不能为空。");
                model.connections.Add(new BaseConnection { fromNode = GraphTransaction.ParseId(edge.from), fromPort = edge.fromPort,
                    toNode = GraphTransaction.ParseId(edge.to), toPort = edge.toPort });
            }
            return (BaseGraphProcessor)ViewModelFactory.ProduceViewModel(model);
        }

        public static GraphDocument Export(BaseGraphProcessor graph, IGraphProfile profile)
        {
            if (graph.Model.variables.Count != 0) throw new NotSupportedException("v1 文档无法表示黑板变量，请保存原生图资产。");
            var report = profile.Validate(true);
            if (!report.IsValid) throw new InvalidOperationException(report.issues[0].message);
            var result = new GraphDocument { version = 1, kind = profile.Kind, nodes = new List<Node>(), connections = report.connections };
            foreach (var info in report.nodes)
            {
                var model = graph.Nodes[GraphTransaction.ParseId(info.id)].Model;
                var entry = profile.Registry.Find(model.GetType()) ?? throw new InvalidOperationException("节点未注册。");
                var node = new Node { id = info.id, type = entry.Key, x = model.position.x, y = model.position.y };
                foreach (var parameter in entry.Parameters.Values) node.parameters.Add(parameter.Name, parameter.Read(model));
                result.nodes.Add(node);
            }
            return result;
        }
    }
}
