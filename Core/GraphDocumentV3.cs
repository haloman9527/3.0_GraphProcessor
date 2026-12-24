using System;
using System.Collections.Generic;
#if UNITY_5_3_OR_NEWER
using Vector2 = UnityEngine.Vector2;
using Vector3 = UnityEngine.Vector3;
using Vector4 = UnityEngine.Vector4;
using Color = UnityEngine.Color;
#else
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;
using Color = Atom.GraphProcessor.InternalColor;
#endif

namespace Atom.GraphProcessor
{
    // 独立交换格式，避免在文档里保存运行时类型、Unity 对象或有精度风险的数字 ID。
    public sealed partial class GraphDocumentV3
    {
        public sealed class Node
        {
            public string id, type;
            public int? nodeVersion;
            public List<GraphPort> ports;
            public string title;
            public int x, y;
            public Dictionary<string,object> parameters = new Dictionary<string,object>();
        }

        public int version;
        public string kind;
        public string graphData;
        public float zoom;
        public InternalVector2Int pan;
        public List<Node> nodes;
        public List<GraphLinkInfo> connections;
        public List<Variable> variables;
        public List<Frame> groups;
        public List<Note> notes;

        public sealed class Frame
        {
            public string id, name;
            public InternalVector2Int position, size;
            public InternalColor color;
            public bool manualSize;
            public List<string> nodes;
        }

        public sealed class Note
        {
            public string id, title, content;
            public InternalVector2Int position, size;
        }

        public sealed class Variable
        {
            public string id, name, description, category, kind, scope;
            public bool readOnly, exposed;
            public object value;
            public float[] components;

            public static Variable Encode(GraphVariable v)
            {
                var item = new Variable { id = v.id, name = v.name, description = v.description, category = v.category,
                    kind = v.kind.ToString(), scope = v.scope.ToString(), readOnly = v.readOnly, exposed = v.exposed };
                switch (v.Value)
                {
#if UNITY_5_3_OR_NEWER
                    case Vector2 a: item.components = new[] { a.x, a.y }; break;
                    case Vector3 b: item.components = new[] { b.x, b.y, b.z }; break;
                    case Vector4 d: item.components = new[] { d.x, d.y, d.z, d.w }; break;
                    case Color c: item.components = new[] { c.r, c.g, c.b, c.a }; break;
#else
                    case Vector2 a: item.components = new[] { a.X, a.Y }; break;
                    case Vector3 b: item.components = new[] { b.X, b.Y, b.Z }; break;
                    case Vector4 d: item.components = new[] { d.X, d.Y, d.Z, d.W }; break;
                    case Color c: item.components = new[] { c.r, c.g, c.b, c.a }; break;
#endif
                    default: item.value = v.Value; break;
                }
                return item;
            }

            internal GraphVariable Decode()
            {
                if (!Enum.TryParse(kind, out VariableKind type) || Enum.GetName(typeof(VariableKind), type) != kind ||
                    !Enum.TryParse(scope, out VariableScope access) || Enum.GetName(typeof(VariableScope), access) != scope ||
                    (components == null) == (value == null)) throw new FormatException($"变量 {id} 的定义不完整。");
                var item = new GraphVariable { id = id, name = name, description = description, category = category,
                    readOnly = readOnly, exposed = exposed, kind = type, scope = access };
                item.Value = type switch
                {
                    VariableKind.Vector2 when components?.Length == 2 => new Vector2(components[0], components[1]),
                    VariableKind.Vector3 when components?.Length == 3 => new Vector3(components[0], components[1], components[2]),
                    VariableKind.Vector4 when components?.Length == 4 => new Vector4(components[0], components[1], components[2], components[3]),
                    VariableKind.Color when components?.Length == 4 => new Color(components[0], components[1], components[2], components[3]),
                    VariableKind.Float when value is float || value is double || value is int || value is long => Convert.ToSingle(value),
                    VariableKind.Int when value is long || value is int => Convert.ToInt32(value),
                    VariableKind.String when value is string => value,
                    VariableKind.Bool when value is bool => value,
                    _ => throw new FormatException($"变量 {id} 的默认值不符合 {type} 类型。")
                };
                return item;
            }
        }

        private static void CheckLayout(float scale, List<Frame> frames)
        {
            if (!GraphValidationUtil.ValidScale(scale)) throw new FormatException("缩放比例必须为正数。");
            foreach (var frame in frames)
            {
                if (frame?.nodes == null) throw new FormatException("分组缺失或未提供成员列表。");
                if (!GraphValidationUtil.ValidColor(frame.color)) throw new FormatException("分组颜色必须为有限数值。");
            }
        }

        private static IGraphDocumentReader Reader(GraphNodeRegistry registry, Type dataType)
        {
            var reader = registry?.Features.Get<IGraphDocumentReader>();
            if (reader == null || registry.Kind == null) throw new NotSupportedException("当前图未配置 V3 文档交换。");
            if (reader.DataType != dataType) throw new FormatException("文档适配器与图数据类型不一致。");
            return reader;
        }

        public static GraphDocumentV3 Export(BaseGraphProcessor graph)
        {
            var registry = graph?.NodeDefinitions;
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            var reader = Reader(registry, graph.ModelType);
            var report = graph.Validate(true);
            if (!report.IsValid) throw new FormatException(report.issues[0].message);
            var data = graph.Model;
            if (data.connections.Exists(e => e.data != null))
                throw new NotSupportedException("V3 不支持自定义连线业务数据，请保存原生图资产。");
            var payload = reader.Encode((GraphData)GraphRuntimeUtil.CloneValue(data.data));
            if (!GraphRuntimeUtil.SameBusinessData(data.data, reader.Decode(payload)))
                throw new NotSupportedException("图业务数据无法完整往返，请检查编解码器。");
            var doc = new GraphDocumentV3
            {
                version = 3, kind = registry.Kind, graphData = payload, zoom = data.zoom, pan = data.pan,
                variables = data.variables.ConvertAll(Variable.Encode), connections = report.connections,
                nodes = new List<Node>(data.nodes.Count),
                groups = report.groups ?? new List<Frame>(), notes = report.notes ?? new List<Note>()
            };
            CheckLayout(doc.zoom, doc.groups);
            foreach (var model in data.nodes)
            {
                var node = new Node { id = GraphWorkflow.Id(model.id), x = model.position.x, y = model.position.y };
                if (model.data is PortConversionNode conversion)
                {
                    node.type = "$convert";
                    node.parameters.Add("rule", conversion.ruleId);
                }
                else if (model.data is GraphVariableNode reference)
                {
                    node.type = reference.write ? "$set" : "$get";
                    node.parameters.Add("variableId", reference.variableId);
                }
                else
                {
                    var entry = graph.Nodes[model.id].Definition ?? registry.Find(model.data.GetType()) ?? throw new FormatException($"节点 {model.id} 未注册。");
                    entry.Encode(model.data, node);
                }
                node.title = graph.Nodes[model.id].Title;
                node.ports = model.ports.ConvertAll(p => p.Copy());
                doc.nodes.Add(node);
            }
            return doc;
        }

        public BaseGraphProcessor Build<T>(GraphNodeRegistry registry) where T : GraphData, new()
            => Build(registry, typeof(T));

        public BaseGraphProcessor Build(GraphNodeRegistry registry, Type dataType)
        {
            var reader = Reader(registry, dataType);
            var expectedKind = registry.Kind;
            if (version != 3 || kind != expectedKind || variables == null || nodes == null || connections == null || groups == null || notes == null)
                throw new FormatException($"需要完整的 {expectedKind} v3 文档。");
            CheckLayout(zoom, groups);
            var decoded = reader.Decode(graphData);
            if (decoded?.GetType() != dataType) throw new FormatException("图数据解码类型不一致。");
            var data = new Graph((GraphData)GraphRuntimeUtil.CloneValue(decoded)) { zoom = zoom, pan = pan };
            var byId = new Dictionary<string, GraphVariable>(StringComparer.Ordinal);
            foreach (var item in variables)
            {
                if (string.IsNullOrWhiteSpace(item?.id) || byId.ContainsKey(item.id)) throw new FormatException("变量 ID 缺失或重复。");
                var variable = item.Decode();
                data.variables.Add(variable);
                byId.Add(variable.id, variable);
            }
            foreach (var node in nodes)
            {
                if (node?.parameters == null) throw new FormatException("节点或参数列表缺失。");
                GraphNodeData model;
                if (node.type == "$convert")
                {
                    if (node.ports?.Exists(p => p?.origin == PortOrigin.Dynamic) == true || (node.nodeVersion ?? 1) != 1 || node.parameters.Count != 1 ||
                        !node.parameters.TryGetValue("rule", out var key) || !(key is string rule) || registry.Converters.FindExplicit(rule) == null)
                        throw new FormatException($"节点 {node.id} 的转换规则无效。");
                    model = new PortConversionNode { ruleId = rule };
                }
                else if (node.type == "$get" || node.type == "$set")
                {
                    if (node.ports?.Exists(p => p?.origin == PortOrigin.Dynamic) == true || node.nodeVersion.HasValue && node.nodeVersion != 1)
                        throw new FormatException($"变量节点 {node.id} 的版本或端口无效。");
                    if (node.parameters.Count != 1 || !node.parameters.TryGetValue("variableId", out var key) ||
                        !(key is string id) || !byId.TryGetValue(id, out var definition)) throw new FormatException($"无效的变量引用 {node.id}。");
                    model = new GraphVariableNode { variableId = id, kind = definition.kind, write = node.type == "$set" };
                }
                else
                {
                    var entry = registry.Find(node.type) ?? throw new FormatException($"节点 {node.type} 未注册。");
                    model = entry.Decode(node);
                }
                var record = registry.CreateRecord(GraphTransaction.ParseId(node.id), model, new InternalVector2Int(node.x, node.y));
                record.title = node.title;
                record.ports = node.ports?.ConvertAll(p => p?.Copy()) ?? new List<GraphPort>();
                data.nodes.Add(record);
            }
            var assigned = new GraphConnectionIds();
            foreach (var edge in connections)
                if (edge?.id != null && !assigned.Add(GraphTransaction.ParseId(edge.id)))
                    throw new FormatException($"[InvalidConnectionId] 连线 ID 重复，#{edge.id}。");
            foreach (var edge in connections)
            {
                if (edge == null) throw new FormatException("缺少连线数据。");
                data.connections.Add(new GraphConnection { id = edge.id == null ? assigned.Allocate() : GraphTransaction.ParseId(edge.id),
                    fromNode = GraphTransaction.ParseId(edge.from), fromPort = edge.fromPort,
                    toNode = GraphTransaction.ParseId(edge.to), toPort = edge.toPort });
            }
            foreach (var g in groups)
                data.groups.Add(new Group { id = GraphTransaction.ParseId(g.id), groupName = g.name, manualSize = g.manualSize,
                    position = g.position, size = g.size, backgroundColor = g.color, nodes = g.nodes.ConvertAll(GraphTransaction.ParseId) });
            foreach (var n in notes)
            {
                if (n == null) throw new FormatException("便签不能为空。");
                data.notes.Add(new StickyNote { id = GraphTransaction.ParseId(n.id), title = n.title, content = n.content, position = n.position, size = n.size });
            }
            var validation = GraphValidationUtil.Validate(data);
            if (validation.HasIssues) throw new FormatException(validation.Messages[0]);
            var result = reader.CreateProcessor(data);
            if (result == null || !ReferenceEquals(result.Model, data) || result.ModelType != dataType ||
                !ReferenceEquals(result.NodeDefinitions, registry) || !GraphRuntimeUtil.SameBusinessData(data.data, decoded))
                throw new FormatException("文档处理器、注册表或图业务数据与声明不一致。");
            if (variables.Count != 0 && !GraphCapabilities.AllowsVariables(result)) throw new FormatException("当前图不支持黑板变量。");
            return result;
        }
    }
}
