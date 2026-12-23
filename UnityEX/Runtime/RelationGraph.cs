using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Atom.GraphProcessor
{
    // 基础关系图可表达双向引用、孤立节点和空图，无执行入口。
    [Serializable]
    public sealed class RelationGraph : GraphData { }

    [Serializable]
    public sealed class RelationNode : GraphNodeData
    {
        public string label = "条目";
        public bool enabled = true;
        public int priority;
    }

    public sealed class RelationNodeDefinition : NodeDefinition<RelationNode>
    {
        protected override void Define(NodeBuilder<RelationNode> node) => node.Key("item")
            .Menu("关系/条目").Category("关系").Icon("graph").Color(.25f, .57f, .73f)
            .Keywords("条目", "关系", "item", "relation", "引用")
            .Tooltip("表示一个关系条目，允许多个来源和去向，也可以独立存在或形成环路。")
            .RequiredInput<object>("in", BasePort.Capacity.Multi).DataOutput<object>("out")
            .Property(n => n.label, label: "名称").Property(n => n.enabled, label: "启用")
            .Property(n => n.priority, label: "优先级");
    }

    [ViewModel(typeof(RelationNode))]
    public sealed class RelationNodeProcessor : BaseNodeProcessor
    {
        public override void OnParameterChanged(string name)
        {
            if (name == "label") Title = ((RelationNode)Model).label;
        }

        public RelationNodeProcessor(GraphNode record) : base(record, RelationGraphProcessor.NodesRegistry.Find(typeof(RelationNode)))
        {
            Title = ((RelationNode)Model).label;
        }
    }

    [ViewModel(typeof(RelationGraph))]
    public sealed class RelationGraphProcessor : BaseGraphProcessor
    {
        public static GraphNodeRegistry NodesRegistry { get; } = new GraphNodeRegistry("relation")
            .Register<RelationNodeDefinition>()
            .Configure(f => f.Use<IGraphVariablePolicy>(new BlackboardAccess(false))
                .Use<GraphValidator>(ValidateRelations)
                .Use<IGraphDocumentReader>(new GraphDocumentReader<RelationGraph>()));
        static RelationGraphProcessor() => NodesRegistry.Formats.Register("items", "关系条目表", "tsv",
            RelationTable.Export, RelationTable.Import);
        public RelationGraphProcessor(Graph model) : base(model) { }
        public override GraphNodeRegistry NodeDefinitions => NodesRegistry;
        private static void ValidateRelations(BaseGraphProcessor graph, GraphReport report)
        {
            foreach (var node in graph.Nodes.Values)
                if (!(node.Model is RelationNode)) report.Error("UnknownNode", "关系图包含未注册的节点。", GraphWorkflow.Id(node.ID));
        }
    }

    // 只更新已有条目的显式参数。ID 带 #，避免表格软件把长整数截断。
    internal static class RelationTable
    {
        private const string Header = "id\tenabled\tpriority\tlabel";
        private static string Encode(string name)
        {
            if (name == null) return @"\N";
            var value = name.Replace("\\", "\\\\").Replace("\r", @"\r").Replace("\n", @"\n").Replace("\t", @"\t");
            return value.Length > 0 && "=+-@\"".Contains(value[0]) ? "\\" + value : value;
        }

        private static string Decode(string name, int line)
        {
            if (name == @"\N") return null;
            var result = new StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                if (name[i] != '\\') { result.Append(name[i]); continue; }
                if (++i >= name.Length) throw new FormatException($"第 {line} 行名称转义不完整。");
                result.Append(name[i] switch
                {
                    'n' => '\n', 'r' => '\r', 't' => '\t', '\\' => '\\',
                    '=' or '+' or '-' or '@' or '"' => name[i],
                    _ => throw new FormatException($"第 {line} 行名称转义无效。")
                });
            }
            return result.ToString();
        }

        internal static string Export(GraphReport report)
        {
            var result = new StringBuilder(Header).AppendLine();
            foreach (var node in report.nodes)
            {
                var p = node.parameters;
                result.Append('#').Append(node.id).Append('\t').Append((bool)p["enabled"] ? "1" : "0").Append('\t')
                    .Append(((int)p["priority"]).ToString(CultureInfo.InvariantCulture)).Append('\t').AppendLine(Encode((string)p["label"]));
            }
            return result.ToString();
        }

        internal static IReadOnlyList<GraphEdit> Import(GraphReport report, string text)
        {
            using var input = new StringReader(text);
            if (input.ReadLine() != Header) throw new FormatException("需要关系条目表，列为 id、enabled、priority、label。");
            var remaining = report.nodes.ToDictionary(n => "#" + n.id);
            var edits = new List<GraphEdit>();
            int line = 1;
            string row;
            while ((row = input.ReadLine()) != null)
            {
                line++;
                if (row.Length == 0) continue;
                var fields = row.Split('\t');
                if (fields.Length != 4 || !remaining.TryGetValue(fields[0], out var node))
                    throw new FormatException($"第 {line} 行列数错误、ID 重复或当前图不存在此条目。");
                remaining.Remove(fields[0]);
                if (fields[1] != "1" && fields[1] != "0") throw new FormatException($"第 {line} 行启用状态须为 1 或 0。");
                if (!int.TryParse(fields[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var priority))
                    throw new FormatException($"第 {line} 行优先级须为 Int32 整数。");
                void Set(string key, object value)
                {
                    if (!Equals(node.parameters[key], value)) edits.Add(new GraphEdit { op = "set", id = node.id, parameter = key, value = value });
                }
                Set("enabled", fields[1] == "1");
                Set("priority", priority);
                Set("label", Decode(fields[3], line));
            }
            return edits;
        }
    }
}
