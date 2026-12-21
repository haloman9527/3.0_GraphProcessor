using System;
using System.Collections.Generic;
using Atom.GraphProcessor;

// 工作流文档只描述可执行语义。分组、坐标和其他编辑器状态由原资产持有。
[Serializable]
public sealed class MathDocument
{
    [Serializable]
    public sealed class Node
    {
        public string id;
        public string type;
        public float value;
    }

    public int version;
    public string kind;
    public List<Node> nodes;
    public List<GraphLinkInfo> connections;

    public static MathDocument Export(SampleGraphProcessor graph)
    {
        var report = GraphWorkflow.Inspect(graph);
        if (!report.IsValid) throw new InvalidOperationException(report.issues[0].message);
        var doc = new MathDocument { version = 1, kind = "math", nodes = new List<Node>(), connections = report.connections };
        foreach (var item in report.nodes)
        {
            var model = graph.Nodes[ParseId(item.id)].Model;
            var entry = MathWorkflow.Registry.Find(model.GetType()) ?? throw new NotSupportedException($"无法导出节点 {model.GetType()}");
            doc.nodes.Add(new Node { id = item.id, type = entry.Key, value = (float)(entry.Find("value")?.Read(model) ?? 0f) });
        }
        return doc;
    }

    public static long ParseId(string id) => GraphTransaction.ParseId(id);

    public SampleGraphProcessor Build()
    {
        if (version != 1 || kind != "math") throw new FormatException("需要 version=1、kind=math 的文档。");
        if (nodes == null || connections == null) throw new FormatException("必须提供 nodes 和 connections 数组。");
        var data = new SampleGraph();
        foreach (var entry in nodes)
        {
            if (entry == null) throw new FormatException("节点不能为空。");
            var definition = MathWorkflow.Registry.Find(entry.type) ?? throw new FormatException($"节点 {entry.id} 使用未知类型 '{entry.type}'。");
            var model = definition.Create();
            var parameter = definition.Find("value");
            if (parameter == null && entry.value != 0) throw new FormatException($"节点 {entry.id} 不支持设置 value。");
            parameter?.Set(model, entry.value);
            model.id = ParseId(entry.id);
            data.nodes.Add(model);
        }
        foreach (var edge in connections)
        {
            if (edge == null) throw new FormatException("连线不能为空。");
            data.connections.Add(new BaseConnection
            {
                fromNode = ParseId(edge.from), fromPort = edge.fromPort,
                toNode = ParseId(edge.to), toPort = edge.toPort
            });
        }
        return new SampleGraphProcessor(data);
    }
}
