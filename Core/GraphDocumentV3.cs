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
    public sealed class GraphDocumentV3
    {
        public int version;
        public string kind;
        public float zoom;
        public InternalVector2Int pan;
        public List<GraphDocument.Node> nodes;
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
            static bool Invalid(float x) => float.IsInfinity(x) || float.IsNaN(x);
            if (Invalid(scale) || scale <= 0) throw new FormatException("缩放比例必须为正数。");
            foreach (var frame in frames)
            {
                if (frame?.nodes == null) throw new FormatException("分组缺失或未提供成员列表。");
                var c = frame.color;
                if (Invalid(c.r) || Invalid(c.g) || Invalid(c.b) || Invalid(c.a)) throw new FormatException("分组颜色必须为有限数值。");
            }
        }

        public static GraphDocumentV3 Export(BaseGraphProcessor graph)
        {
            if (!(graph is IGraphProfile profile)) throw new ArgumentException("图未声明注册表。");
            var report = profile.Validate(true);
            if (!report.IsValid) throw new FormatException(report.issues[0].message);
            var data = graph.Model;
            var doc = new GraphDocumentV3
            {
                version = 3, kind = profile.Kind, zoom = data.zoom, pan = data.pan,
                variables = data.variables.ConvertAll(Variable.Encode), connections = report.connections,
                nodes = new List<GraphDocument.Node>(data.nodes.Count),
                groups = report.groups ?? new List<Frame>(), notes = report.notes ?? new List<Note>()
            };
            CheckLayout(doc.zoom, doc.groups);
            foreach (var model in data.nodes)
            {
                var node = new GraphDocument.Node { id = GraphWorkflow.Id(model.id), x = model.position.x, y = model.position.y };
                if (model is GraphVariableNode reference)
                {
                    node.type = reference.write ? "$set" : "$get";
                    node.parameters.Add("variableId", reference.variableId);
                }
                else
                {
                    var entry = profile.Registry.Find(model.GetType()) ?? throw new FormatException($"节点 {model.id} 未注册。");
                    entry.Encode(model, node);
                }
                doc.nodes.Add(node);
            }
            return doc;
        }

        public BaseGraphProcessor Build<T>(string expectedKind, GraphNodeRegistry registry) where T : BaseGraph, new()
        {
            if (version != 3 || kind != expectedKind || variables == null || nodes == null || connections == null || groups == null || notes == null)
                throw new FormatException($"需要完整的 {expectedKind} v3 文档。");
            CheckLayout(zoom, groups);
            var data = new T { zoom = zoom, pan = pan };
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
                BaseNode model;
                if (node.type == "$get" || node.type == "$set")
                {
                    if (node.pins?.Count > 0 || node.nodeVersion.HasValue && node.nodeVersion != 1)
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
                model.id = GraphTransaction.ParseId(node.id);
                model.position = new InternalVector2Int(node.x, node.y);
                data.nodes.Add(model);
            }
            foreach (var edge in connections)
            {
                if (edge == null) throw new FormatException("缺少连线数据。");
                data.connections.Add(new BaseConnection { fromNode = GraphTransaction.ParseId(edge.from), fromPort = edge.fromPort,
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
            // 先检查原始模型，避免处理器初始化时移除有问题的分组成员或重复记录。
            var validation = GraphValidationUtil.Validate(data);
            if (validation.HasIssues) throw new FormatException(validation.Messages[0]);
            var result = (BaseGraphProcessor)ViewModelFactory.ProduceViewModel(data);
            if (variables.Count != 0 && !GraphCapabilities.AllowsVariables(result)) throw new FormatException("当前图不支持黑板变量。");
            return result;
        }
    }
}
