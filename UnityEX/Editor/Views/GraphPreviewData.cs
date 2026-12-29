#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Atom.GraphProcessor.Editors
{
    // 预览仅持有显示值。业务模块可以直接构建，不需要创建资产或注册处理器。
    [Serializable]
    public sealed class GraphPreviewData
    {
        [Serializable]
        internal sealed class Item
        {
            public long id;
            public string title, details;
            public Vector2 position;
            public List<Socket> ports = new();
        }

        [Serializable]
        internal sealed class Socket
        {
            public string key, label, type;
            public bool input;
        }

        [Serializable]
        internal sealed class Link
        {
            public long from, to;
            public string output, input;
        }

        [Serializable]
        internal sealed class Annotation
        {
            public string title, text;
            public Rect rect;
            public bool note;
        }

        [SerializeField] internal string title, details;
        [SerializeField] internal List<Item> nodes = new();
        [SerializeField] internal List<Link> links = new();
        [SerializeField] internal List<Annotation> annotations = new();

        public GraphPreviewData(string title = null) => this.title = title;

        public GraphPreviewData AddNode(long id, string title, Vector2 position, string details = null)
        {
            nodes.Add(new Item { id = id, title = title, position = position, details = details });
            return this;
        }

        public GraphPreviewData Connect(long from, long to, string output = "输出", string input = "输入")
        {
            links.Add(new Link { from = from, to = to, output = output, input = input });
            return this;
        }

        internal static GraphPreviewData Capture(IGraphAsset asset)
        {
            if (asset == null || asset is UnityEngine.Object obj && !obj) throw new ArgumentException("预览资产已失效。");
            var copy = asset.LoadCloneOrCreate(out var message);
            if (copy == null) throw new InvalidOperationException(message);
            var result = Capture(copy.CreateProcessor());
            if (asset is UnityEngine.Object source) result.title = source.name;
            return result;
        }

        internal static GraphPreviewData Capture(Graph graph) => Capture(graph.Clone().CreateProcessor());

        internal static GraphPreviewData Capture(BaseGraphProcessor graph)
        {
            var data = new GraphPreviewData(graph.ModelType.Name);
            foreach (var node in graph.Nodes.Values)
            {
                var info = GraphWorkflow.Describe(node);
                var lines = new List<string> { info.type };
                if (!string.IsNullOrEmpty(node.Tooltip)) lines.Add(node.Tooltip);
                if (info.parameters != null)
                    foreach (var pair in info.parameters)
                        lines.Add($"{pair.Key}    {Convert.ToString(pair.Value, CultureInfo.InvariantCulture)}");
                var item = new Item { id = node.ID, title = info.title, position = new Vector2(info.x, info.y), details = string.Join("\n", lines) };
                foreach (var port in info.ports)
                    item.ports.Add(new Socket { key = port.name, label = port.displayName, type = port.type, input = port.direction == "input" });
                data.nodes.Add(item);
            }
            foreach (var edge in graph.Model.connections)
                if (edge != null) data.Connect(edge.fromNode, edge.toNode, edge.fromPort, edge.toPort);
            foreach (var group in graph.Model.groups)
                if (group != null) data.annotations.Add(new Annotation { title = group.groupName,
                    rect = new Rect(group.position.x, group.position.y, group.size.x, group.size.y) });
            foreach (var note in graph.Model.notes)
                if (note != null) data.annotations.Add(new Annotation { title = note.title, text = note.content, note = true,
                    rect = new Rect(note.position.x, note.position.y, note.size.x, note.size.y) });
            data.details = string.Join("\n", graph.Model.variables.Where(v => v != null).Select(v => $"{v.name}    {v.Value}"));
            return data;
        }

        internal GraphPreviewData Copy()
        {
            var copy = new GraphPreviewData(title) { details = details };
            foreach (var node in nodes)
                copy.nodes.Add(new Item { id = node.id, title = node.title, details = node.details, position = node.position,
                    ports = new List<Socket>(node.ports) });
            copy.links.AddRange(links);
            copy.annotations.AddRange(annotations);
            return copy;
        }

        // 允许先连线后添加节点。所有校验都在替换旧画布之前完成。
        internal void Prepare()
        {
            var byId = new Dictionary<long, Item>();
            foreach (var item in nodes)
            {
                if (!byId.TryAdd(item.id, item)) throw new ArgumentException($"预览节点 ID 重复 #{item.id}");
                if (!float.IsFinite(item.position.x) || !float.IsFinite(item.position.y))
                    throw new ArgumentException($"预览节点 #{item.id} 坐标无效。");
            }
            void RequirePort(long id, string key, bool input)
            {
                if (!byId.TryGetValue(id, out var node)) throw new ArgumentException($"预览连线引用了不存在的节点 #{id}");
                if (string.IsNullOrEmpty(key)) throw new ArgumentException($"预览节点 #{id} 缺少端口名。");
                if (!node.ports.Exists(p => p.input == input && p.key == key))
                    node.ports.Add(new Socket { key = key, input = input });
            }
            foreach (var link in links)
            {
                RequirePort(link.from, link.output, false);
                RequirePort(link.to, link.input, true);
            }
        }
    }
}
#endif
