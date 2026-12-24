#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Token = Atom.GraphProcessor.GraphDocumentV3.Token;
using Newtonsoft.Json.Serialization;
using UnityEditor;
using UnityEngine;

namespace Atom.GraphProcessor.Editors
{
    // 仅 apply 和 import 允许另存新资产。
    public static class GraphBatch
    {
        [Serializable]
        public sealed class Item
        {
            public string asset;
            public string savedAsset;
            public int failedIndex = -1;
            public bool ok;
            public GraphReport report;
            public GraphDiff diff;
            public object evaluation;
            public GraphDocumentV3 document;
            public string kind;
            public string[] operations;
        }

        [Serializable]
        private sealed class Response
        {
            public int version = 1;
            public bool ok = true;
            public int exitCode;
            public string error;
            public List<Item> results = new List<Item>();
        }

        // 差异中的变量使用可移植值，避免序列化 Unity 向量的自引用属性。
        private sealed class VariableWriter : JsonConverter
        {
            public override bool CanRead => false;
            public override bool CanConvert(Type type) => type == typeof(GraphVariable);
            public override object ReadJson(JsonReader reader, Type type, object value, JsonSerializer serializer) => throw new NotSupportedException();
            public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer) =>
                serializer.Serialize(writer, GraphDocumentV3.Variable.Encode((GraphVariable)value));
        }

        // 事务始终写入新资产，拒绝原位覆盖和无效源图。
        public static Item SaveCopy(string path, string destination, IReadOnlyList<GraphEdit> edits)
            => EditAsset(path, destination, edits, false);

        public static Item Preview(string path, IReadOnlyList<GraphEdit> edits) => EditAsset(path, null, edits, true);

        // Unity 数值类型包含会返回同类对象的计算属性，只交换实际分量。
        private sealed class DocumentResolver : DefaultContractResolver
        {
            protected override IList<JsonProperty> CreateProperties(Type type, MemberSerialization mode)
            {
                if (type == typeof(Vector2) || type == typeof(Vector3) || type == typeof(Vector4) || type == typeof(Color))
                    return type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                        .Select(field => base.CreateProperty(field, mode)).ToList();
                return base.CreateProperties(type, mode);
            }
        }

        [Serializable]
        private sealed class CurveData { public AnimationCurve curve; }

        private sealed class CurveConverter : JsonConverter
        {
            public override bool CanConvert(Type type) => type == typeof(AnimationCurve);
            public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer) =>
                JObject.Parse(JsonUtility.ToJson(new CurveData { curve = (AnimationCurve)value }))["curve"].WriteTo(writer);
            public override object ReadJson(JsonReader reader, Type type, object value, JsonSerializer serializer)
            {
                if (reader.TokenType == JsonToken.Null) return null;
                var wrapper = new JObject { ["curve"] = JObject.Load(reader) };
                return JsonUtility.FromJson<CurveData>(wrapper.ToString(Formatting.None)).curve;
            }
        }

        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            TypeNameHandling = TypeNameHandling.None, MissingMemberHandling = MissingMemberHandling.Error,
            MetadataPropertyHandling = MetadataPropertyHandling.Ignore, DateParseHandling = DateParseHandling.None,
            NullValueHandling = NullValueHandling.Ignore, ObjectCreationHandling = ObjectCreationHandling.Replace,
            ContractResolver = new DocumentResolver(), Converters = { new VariableWriter(), new CurveConverter() }
        };

        public static string Serialize(GraphDocumentV3 document) => JsonConvert.SerializeObject(
            document ?? throw new ArgumentNullException(nameof(document)), Settings);

        public static Item Import(string templatePath, string destination, string json)
            => EditAsset(templatePath, destination, null, false, json ?? throw new ArgumentNullException(nameof(json)));

        // Newtonsoft 默认允许忽略大小写匹配。文档结构严格按契约匹配，参数字典由节点声明校验。
        private static void CheckNames(JToken token, Type type, IContractResolver resolver)
        {
            if (token is JObject obj && resolver.ResolveContract(type) is JsonObjectContract contract)
            {
                foreach (var field in obj.Properties())
                {
                    var property = contract.Properties.GetProperty(field.Name, StringComparison.Ordinal);
                    if (property == null || property.Ignored || !property.Writable)
                        throw new FormatException($"未知字段 {field.Path}。");
                    CheckNames(field.Value, property.PropertyType, resolver);
                }
            }
            else if (token is JArray array && resolver.ResolveContract(type) is JsonArrayContract list)
                foreach (var value in array) CheckNames(value, list.CollectionItemType, resolver);
        }

        // 按实际编码结果递归核对，覆盖向量、曲线及业务自定义转换器。允许整数表示浮点值。
        private static void CheckParameter(JToken input, JToken encoded, string path)
        {
            if (input is JObject obj && encoded is JObject result)
            {
                foreach (var property in result.Properties())
                {
                    if (!obj.TryGetValue(property.Name, StringComparison.Ordinal, out var value))
                        throw new FormatException($"缺少字段 {path}.{property.Name}。");
                    CheckParameter(value, property.Value, path + "." + property.Name);
                }
                if (obj.Count == result.Count) return;
            }
            else if (input is JArray items && encoded is JArray values && items.Count == values.Count)
            {
                for (int i = 0; i < items.Count; i++) CheckParameter(items[i], values[i], $"{path}[{i}]");
                return;
            }
            else if (encoded.Type == JTokenType.Float && input.Type is JTokenType.Integer or JTokenType.Float)
            {
                double number = encoded.Value<double>();
                if (!double.IsNaN(number) && !double.IsInfinity(number) &&
                    (((JValue)encoded).Value is float ? input.Value<float>() == (float)number : input.Value<double>() == number)) return;
            }
            else if (input.Type == encoded.Type && JToken.DeepEquals(input, encoded)) return;
            throw new FormatException($"参数 {path} 类型错误、数值无效或读回值发生变化。");
        }

        private static BaseGraphProcessor Decode(string json, BaseGraphProcessor template)
        {
            using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
            var token = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (reader.Read()) throw new FormatException("图文档之后存在额外数据。");
            GraphDocumentV3.CheckInput<JToken>(token, (o, key) => o[key], v => v?.Type switch
            {
                null => Token.Missing, JTokenType.Object => Token.Object, JTokenType.Array => Token.Array,
                JTokenType.String => Token.String, JTokenType.Integer => Token.Integer, JTokenType.Float => Token.Number,
                JTokenType.Boolean => Token.Boolean, _ => Token.Null
            }, v => v.Children());
            var serializer = JsonSerializer.Create(Settings);
            serializer.NullValueHandling = NullValueHandling.Include;
            CheckNames(token, typeof(GraphDocumentV3), serializer.ContractResolver);
            var doc = token.ToObject<GraphDocumentV3>(serializer);
            // 仅按当前图已注册的字段类型还原复杂参数。标量继续由参数的有界转换规则校验。
            foreach (var node in doc.nodes ?? throw new FormatException("缺少节点列表。"))
            {
                if (node?.parameters == null) throw new FormatException("缺少节点参数。");
                var definition = template.NodeDefinitions.Find(node.type);
                foreach (var key in node.parameters.Keys.ToArray())
                {
                    if (!(node.parameters[key] is JToken raw)) continue;
                    var type = definition?.FindDocumentField(key)?.ValueType;
                    if (type == null || type == typeof(object) || type.IsPrimitive || type == typeof(string) || typeof(UnityEngine.Object).IsAssignableFrom(type))
                        throw new FormatException($"参数 {node.type}.{key} 不接受复杂值。");
                    var decoded = raw.ToObject(type, serializer);
                    if (decoded == null) throw new FormatException($"参数 {node.type}.{key} 无法还原。");
                    CheckParameter(raw, JToken.FromObject(decoded, serializer), $"#{node.id}.{key}");
                    node.parameters[key] = decoded;
                }
            }
            var imported = doc.Build(template.NodeDefinitions, template.ModelType);
            if (imported.GetType() != template.GetType()) throw new FormatException("导入图与目标处理器类型不一致。");
            return imported;
        }

        private static Item EditAsset(string path, string destination, IReadOnlyList<GraphEdit> edits, bool preview, string document = null)
        {
            var item = new Item { asset = path, report = new GraphReport() };
            try
            {
                if (!preview && (string.IsNullOrEmpty(destination) || !destination.StartsWith("Assets/", StringComparison.Ordinal) ||
                    !destination.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) || destination.Contains("\\") ||
                    Array.Exists(destination.Split('/'), part => part == ".." || part == "." || part.Length == 0 || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) ||
                    !AssetDatabase.IsValidFolder(destination.Substring(0, destination.LastIndexOf('/')))))
                    throw new ArgumentException("目标必须位于已存在的 Assets 子目录内，扩展名为 .asset。");
                if (!preview && (File.Exists(destination) || File.Exists(destination + ".meta") || !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(destination))))
                {
                    item.report.Error("DestinationExists", "目标已存在，拒绝覆盖。");
                    return item;
                }
                var source = AssetDatabase.LoadMainAssetAtPath(path) as ScriptableObject;
                if (!source || !(source is IGraphAsset asset) || UnityEditor.SerializationUtility.HasManagedReferencesWithMissingTypes(source)
                    || !(asset.LoadGraph() is Graph data) || !asset.GraphType.IsInstanceOfType(data.data))
                {
                    item.report.Error("InvalidAsset", "需要可完整加载的图主资产。");
                    return item;
                }
                var draft = GraphRuntimeUtil.Clone(data).CreateProcessor();
                if (draft?.NodeDefinitions == null)
                {
                    item.report.Error("UnsupportedOperation", "该图未声明可编辑的节点集合。");
                    return item;
                }
                item.kind = draft.NodeDefinitions.Kind;
                if (document != null)
                {
                    var imported = Decode(document, draft);
                    item.report = imported.Validate();
                    if (item.report.IsValid) WriteCopy(source, imported, destination, item);
                    return item;
                }
                var before = GraphWorkflow.Inspect(draft);
                var result = GraphTransaction.ApplyOwned(draft, edits, g => g.Validate());
                item.report = result.Report;
                item.failedIndex = result.FailedIndex ?? -1;
                if (result.Graph == null) return item;
                var model = result.Graph.Model;
                // 只为没有指定位置的新增节点提供默认位置，保留插入中点和显式坐标。
                var unplaced = new HashSet<long>();
                foreach (var edit in edits)
                {
                    if (edit.op == "add" && !edit.x.HasValue) unplaced.Add(GraphTransaction.ParseId(edit.id));
                    else if (edit.id != null && (edit.x.HasValue || edit.op == "remove")) unplaced.Remove(GraphTransaction.ParseId(edit.id));
                }
                int x = 0, y = 0;
                foreach (var node in model.nodes) if (!unplaced.Contains(node.id)) x = Math.Max(x, node.position.x);
                foreach (var node in model.nodes)
                    if (unplaced.Contains(node.id)) { node.position = new InternalVector2Int(checked(x + 280), y); y += 160; }
                item.diff = GraphDiff.Between(before, GraphWorkflow.Inspect(result.Graph), useDisplayRules: false);
                if (preview) { item.ok = true; return item; }
                WriteCopy(source, result.Graph, destination, item);
            }
            catch (Exception ex) { item.report.Error("AssetError", ex.GetBaseException().Message); }
            return item;
        }

        private static void WriteCopy(ScriptableObject source, BaseGraphProcessor graph, string destination, Item item)
        {
            var model = graph.CreateSaveSnapshot();
            var copy = UnityEngine.Object.Instantiate(source);
            try
            {
                var asset = (IGraphAsset)copy;
                asset.SaveGraph(model);
                graph.ValidateSnapshot(asset.LoadGraph());
                // 在独立临时路径写入，移动时由 AssetDatabase 再次检查目标冲突。
                var temp = "Assets/AtomGraph_" + Guid.NewGuid().ToString("N") + ".asset";
                try
                {
                    AssetDatabase.CreateAsset(copy, temp);
                    if (AssetDatabase.GetAssetPath(copy) != temp) throw new IOException("创建临时资产失败。");
                    AssetDatabase.SaveAssetIfDirty(copy);
                    if (EditorUtility.IsDirty(copy)) throw new IOException("临时资产尚未写入完成。");
                    graph.ValidateSnapshot(asset.LoadGraph());
                    var error = AssetDatabase.MoveAsset(temp, destination);
                    if (!string.IsNullOrEmpty(error)) throw new IOException(error);
                    item.savedAsset = destination;
                    item.ok = true;
                }
                finally
                {
                    if (AssetDatabase.GetAssetPath(copy) == temp) AssetDatabase.DeleteAsset(temp);
                }
            }
            finally { if (copy && !EditorUtility.IsPersistent(copy)) UnityEngine.Object.DestroyImmediate(copy); }
        }

        public static Item Compare(string path, string other)
        {
            var a = Process(path, "inspect");
            if (!a.ok) return a;
            var b = Process(other, "inspect");
            if (!b.ok) return b;
            if (a.kind != b.kind || a.report.graphType != b.report.graphType)
            {
                a.ok = false;
                a.report.Error("KindMismatch", "只能比较相同类型的图。");
                return a;
            }
            a.diff = GraphDiff.Between(a.report, b.report);
            return a;
        }

        public static Item Process(string path, string operation)
        {
            var item = new Item { asset = path, report = new GraphReport() };
            try
            {
                var source = AssetDatabase.LoadMainAssetAtPath(path);
                if (!(source is IGraphAsset asset))
                {
                    item.report.Error("NotGraphAsset", "找不到图资产或主资产未实现 IGraphAsset。");
                    return item;
                }
                if (UnityEditor.SerializationUtility.HasManagedReferencesWithMissingTypes(source))
                {
                    item.report.Error("MissingType", "资产存在无法反序列化的节点类型。");
                    return item;
                }
                var model = asset.LoadGraph();
                if (model == null || !asset.GraphType.IsInstanceOfType(model.data))
                {
                    item.report.Error("InvalidAsset", "资产未初始化或图类型不匹配。");
                    return item;
                }
                var graph = GraphRuntimeUtil.Clone(model).CreateProcessor();
                if (graph == null) throw new InvalidOperationException("未注册图处理器。");
                item.kind = graph.NodeDefinitions?.Kind;
                var commands = new List<string> { "inspect", "validate", "diff" };
                if (graph.NodeDefinitions != null && source is ScriptableObject) commands.AddRange(new[] { "apply", "preview" });
                if (operation == "validate" || operation == "inspect")
                {
                    item.report = GraphAssetDiagnostics.Check(graph, asset, operation == "inspect");
                    GraphAssetDiagnostics.CheckSavedReferences(source, item.report);
                }
                else item.report = graph.Validate();
                bool supportsExchange = item.kind != null && GraphCapabilities.Get<IGraphDocumentReader>(graph)?.DataType == graph.ModelType;
                if (supportsExchange && source is ScriptableObject) commands.Add("import");
                if (supportsExchange && item.report.IsValid) commands.Add("export");
                if (graph is IGraphOperations declared) commands.AddRange(declared.Operations);
                item.operations = commands.ToArray();
                if (operation != "inspect" && operation != "validate")
                {
                    if (operation == "export" && supportsExchange)
                    {
                        if (item.report.IsValid) item.document = GraphDocumentV3.Export(graph);
                    }
                    else if (graph is IGraphOperations operations && operations.Operations.Contains(operation))
                    {
                        if (item.report.IsValid) item.evaluation = operations.Execute(operation, out item.report);
                    }
                    else item.report.Error("UnsupportedOperation", $"此图不支持 {operation}。");
                }
                item.ok = item.report.IsValid;
            }
            catch (Exception e) { item.report.Error("AssetError", e.GetBaseException().Message); }
            return item;
        }

        public static void Execute()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("请通过 Unity -batchmode 调用。");
            var response = new Response();
            string output = null;
            try
            {
                var args = Environment.GetCommandLineArgs();
                string operation = "validate", editFile = null, destination = null, other = null, documentFile = null;
                var paths = new SortedSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < args.Length; i++)
                {
                    if (args[i] == "-graphCompare") other = args[++i];
                    else if (args[i] == "-graphDocument") documentFile = args[++i];
                    else if (args[i] == "-graphEdits") editFile = args[++i];
                    else if (args[i] == "-graphDestination") destination = args[++i];
                    else if (args[i] == "-graphAsset") paths.Add(args[++i]);
                    else if (args[i] == "-graphOperation") operation = args[++i];
                    else if (args[i] == "-graphReport") output = args[++i];
                }
                if (output != null && (!Path.IsPathRooted(output) || !output.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || File.Exists(output)))
                    throw new IOException("请指定尚不存在的绝对 .json 报告路径。");
                GraphEdit[] edits = null;
                if (operation == "diff" ? paths.Count != 1 || string.IsNullOrEmpty(other) : other != null)
                    throw new ArgumentException("diff 需要单个源资产和 -graphCompare 目标资产。");
                if (operation != "import" && documentFile != null) throw new ArgumentException("仅 import 接受 -graphDocument。");
                if (operation == "import")
                {
                    if (paths.Count != 1 || editFile != null || string.IsNullOrEmpty(destination) || !Path.IsPathRooted(documentFile))
                        throw new ArgumentException("import 需要单个模板资产、-graphDocument 绝对路径及 -graphDestination 新资产路径。");
                }
                else if (operation == "apply" || operation == "preview")
                {
                    if (paths.Count != 1 || (operation == "apply" ? string.IsNullOrEmpty(destination) : destination != null) || string.IsNullOrEmpty(editFile) || !Path.IsPathRooted(editFile))
                        throw new ArgumentException("需要单个源资产和 -graphEdits 绝对路径，且仅 apply 必须提供 -graphDestination 新资产路径。");
                    using var reader = new JsonTextReader(File.OpenText(editFile)) { DateParseHandling = DateParseHandling.None, CloseInput = true };
                    var array = JArray.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                    if (reader.Read()) throw new FormatException("操作数组之后存在额外数据。");
                    foreach (var token in array)
                    {
                        if (!(token is JObject obj)) throw new FormatException("每项操作必须为对象。");
                        foreach (var p in obj.Properties())
                        {
                            if (p.Name == "ids")
                            {
                                if (!(p.Value is JArray ids) || ids.Any(id => id.Type != JTokenType.String)) throw new FormatException("ids 必须为字符串数组。");
                                continue;
                            }
                            if ((p.Name == "value"
                                ? p.Value.Type != JTokenType.Null && p.Value.Type != JTokenType.Float && p.Value.Type != JTokenType.Integer && p.Value.Type != JTokenType.Boolean && p.Value.Type != JTokenType.String
                                : typeof(GraphEdit).GetField(p.Name) == null || (p.Name == "x" || p.Name == "y" ? p.Value.Type != JTokenType.Integer : p.Value.Type != JTokenType.String)))
                                throw new FormatException($"操作字段无效 {p.Name}");
                        }
                    }
                    if (array.Count == 0) throw new FormatException("事务不能为空。");
                    edits = array.ToObject<GraphEdit[]>(JsonSerializer.Create(new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.None }));
                }
                else if (paths.Count == 0 || editFile != null || destination != null || string.IsNullOrWhiteSpace(operation))
                    throw new ArgumentException("需要 -graphAsset Assets/... 和有效的 -graphOperation。");
                foreach (var path in paths)
                {
                    var item = operation == "import" ? Import(path, destination, File.ReadAllText(documentFile)) :
                        operation == "apply" ? SaveCopy(path, destination, edits) :
                        operation == "preview" ? Preview(path, edits) : operation == "diff" ? Compare(path, other) : Process(path, operation);
                    response.results.Add(item);
                    if (!item.ok) response.exitCode = 1;
                }
            }
            catch (IOException e) { response.exitCode = 3; response.error = e.Message; }
            catch (Exception e) { response.exitCode = 2; response.error = e.Message; }
            response.ok = response.exitCode == 0;
            try
            {
                var json = JsonConvert.SerializeObject(response, Settings);
                if (output != null)
                {
                    if (!Path.IsPathRooted(output) || !output.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                        throw new IOException("报告路径必须是绝对 .json 路径。");
                    using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
                    using var writer = new StreamWriter(stream);
                    writer.Write(json);
                }
                Debug.Log("ATOM_GRAPH_RESULT " + json);
            }
            catch (Exception e) { Debug.LogError(e.Message); response.exitCode = 3; }
            EditorApplication.Exit(response.exitCode);
        }
    }
}
#endif
