#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Atom.GraphProcessor.Editors
{
    // 仅 apply 和 import-v3 允许另存新资产。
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
            public object document;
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

        public static string SerializeV3(GraphDocumentV3 document) => JsonConvert.SerializeObject(
            document ?? throw new ArgumentNullException(nameof(document)),
            new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.None, NullValueHandling = NullValueHandling.Ignore });

        public static Item ImportV3(string templatePath, string destination, string json)
            => EditAsset(templatePath, destination, null, false, json ?? throw new ArgumentNullException(nameof(json)));

        private static BaseGraphProcessor DecodeV3(string json, BaseGraphProcessor template, IGraphProfile profile)
        {
            using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
            var token = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (reader.Read()) throw new FormatException("图文档之后存在额外数据。");
            var doc = token.ToObject<GraphDocumentV3>(JsonSerializer.Create(new JsonSerializerSettings
            {
                TypeNameHandling = TypeNameHandling.None, MissingMemberHandling = MissingMemberHandling.Error,
                MetadataPropertyHandling = MetadataPropertyHandling.Ignore, DateParseHandling = DateParseHandling.None
            }));
            if (template is SampleGraphProcessor) return doc.Build<SampleGraph>(profile.Kind, profile.Registry);
            if (template is RelationGraphProcessor) return doc.Build<RelationGraph>(profile.Kind, profile.Registry);
            throw new NotSupportedException("当前图没有 v3 交换适配器。");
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
                    || !(asset.LoadGraph() is BaseGraph data) || !asset.GraphType.IsInstanceOfType(data))
                {
                    item.report.Error("InvalidAsset", "需要可完整加载的图主资产。");
                    return item;
                }
                var draft = (BaseGraphProcessor)ViewModelFactory.ProduceViewModel(GraphRuntimeUtil.Clone(data));
                if (!(draft is IGraphProfile profile))
                {
                    item.report.Error("UnsupportedOperation", "该图未声明可编辑的节点集合。");
                    return item;
                }
                item.kind = profile.Kind;
                if (document != null)
                {
                    var imported = DecodeV3(document, draft, profile);
                    item.report = ((IGraphProfile)imported).Validate(false);
                    if (item.report.IsValid) WriteCopy(source, imported.Model, destination, item);
                    return item;
                }
                var before = GraphWorkflow.Inspect(draft);
                var result = GraphTransaction.ApplyOwned(draft, profile.Registry, edits, _ => profile.Validate(false));
                item.report = result.Report;
                item.failedIndex = result.FailedIndex ?? -1;
                if (result.Graph == null) return item;
                var model = result.Graph.Model;
                // 只为没有指定位置的新增节点提供默认位置，保留插入中点和布局结果。
                var unplaced = new HashSet<long>();
                foreach (var edit in edits)
                {
                    if (edit.op == "add" && !edit.x.HasValue) unplaced.Add(GraphTransaction.ParseId(edit.id));
                    else if (edit.op == "layout")
                    {
                        if (edit.ids == null) unplaced.Clear();
                        else unplaced.ExceptWith(edit.ids.Select(GraphTransaction.ParseId));
                    }
                    else if (edit.id != null && (edit.x.HasValue || edit.op == "remove")) unplaced.Remove(GraphTransaction.ParseId(edit.id));
                }
                int x = 0, y = 0;
                foreach (var node in model.nodes) if (!unplaced.Contains(node.id)) x = Math.Max(x, node.position.x);
                foreach (var node in model.nodes)
                    if (unplaced.Contains(node.id)) { node.position = new InternalVector2Int(checked(x + 280), y); y += 160; }
                item.diff = GraphDiff.Between(before, GraphWorkflow.Inspect(result.Graph));
                if (preview) { item.ok = true; return item; }
                WriteCopy(source, model, destination, item);
            }
            catch (Exception ex) { item.report.Error("AssetError", ex.GetBaseException().Message); }
            return item;
        }

        private static void WriteCopy(ScriptableObject source, BaseGraph model, string destination, Item item)
        {
            var copy = UnityEngine.Object.Instantiate(source);
            try
            {
                ((IGraphAsset)copy).SaveGraph(model);
                // 在独立临时路径写入，移动时由 AssetDatabase 再次检查目标冲突。
                var temp = "Assets/AtomGraph_" + Guid.NewGuid().ToString("N") + ".asset";
                try
                {
                    AssetDatabase.CreateAsset(copy, temp);
                    if (AssetDatabase.GetAssetPath(copy) != temp) throw new IOException("创建临时资产失败。");
                    AssetDatabase.SaveAssetIfDirty(copy);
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
                if (model == null || !asset.GraphType.IsInstanceOfType(model))
                {
                    item.report.Error("InvalidAsset", "资产未初始化或图类型不匹配。");
                    return item;
                }
                var graph = ViewModelFactory.ProduceViewModel(GraphRuntimeUtil.Clone(model)) as BaseGraphProcessor;
                if (graph == null) throw new InvalidOperationException("未注册图处理器。");
                var profile = graph as IGraphProfile;
                item.kind = profile?.Kind;
                var commands = new List<string> { "inspect", "validate", "diff" };
                if (profile != null && source is ScriptableObject) commands.AddRange(new[] { "apply", "preview" });
                item.report = profile?.Validate(operation == "inspect") ?? GraphWorkflow.Inspect(graph, operation == "inspect");
                bool supportsV3 = graph is SampleGraphProcessor || graph is RelationGraphProcessor;
                if (item.report.IsValid && graph is IGraphExporter && graph.Model.variables.Count == 0) commands.Add("export");
                if (supportsV3 && source is ScriptableObject) commands.Add("import-v3");
                if (supportsV3 && item.report.IsValid) commands.Add("export-v3");
                if (graph is IGraphOperations declared) commands.AddRange(declared.Operations);
                item.operations = commands.ToArray();
                if (operation != "inspect" && operation != "validate")
                {
                    if (operation == "export-v3" && supportsV3)
                    {
                        if (item.report.IsValid) item.document = GraphDocumentV3.Export(graph);
                    }
                    else if (operation == "export" && graph is IGraphExporter exporter)
                    {
                        if (graph.Model.variables.Count != 0) item.report.Error("UnsupportedOperation", "旧版文档无法保存黑板变量，请使用 export-v3。");
                        else if (item.report.IsValid) item.document = exporter.ExportDocument();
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
                if (operation != "import-v3" && documentFile != null) throw new ArgumentException("仅 import-v3 接受 -graphDocument。");
                if (operation == "import-v3")
                {
                    if (paths.Count != 1 || editFile != null || string.IsNullOrEmpty(destination) || !Path.IsPathRooted(documentFile))
                        throw new ArgumentException("import-v3 需要单个模板资产、-graphDocument 绝对路径及 -graphDestination 新资产路径。");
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
                    var item = operation == "import-v3" ? ImportV3(path, destination, File.ReadAllText(documentFile)) :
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
                var json = JsonConvert.SerializeObject(response, new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.None,
                    NullValueHandling = NullValueHandling.Ignore, Converters = { new VariableWriter() } });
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
