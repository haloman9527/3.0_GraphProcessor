using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    // 迁移只操作本次读取的参数副本，未识别的字段不能静默丢弃。
    public sealed class NodeMigration
    {
        private readonly Dictionary<string, object> values;
        internal NodeMigration(Dictionary<string, object> values) => this.values = values;
        public bool Has(string name) => values.ContainsKey(name);
        public object Get(string name) => values[name];
        public void Set(string name, object value) => values[name] = value;
        public void Remove(string name) => values.Remove(name);
        public void Rename(string oldName, string name)
        {
            if (!values.TryGetValue(oldName, out var value)) return;
            if (values.ContainsKey(name)) throw new FormatException($"参数 {oldName} 和 {name} 同时存在。");
            values.Add(name, value);
            values.Remove(oldName);
        }
    }

    public sealed partial class NodeBuilder<TNode>
    {
        private readonly NodeSchema schema = new NodeSchema();
        public NodeBuilder<TNode> Version(int version)
        {
            if (version < 1) throw new ArgumentOutOfRangeException(nameof(version));
            schema.Version = version;
            return this;
        }
        public NodeBuilder<TNode> FormerKey(string oldKey) { schema.Keys.Add(oldKey); return this; }
        public NodeBuilder<TNode> ParameterAlias(string oldName, string name) { schema.Fields.Add(oldName, name); return this; }
        public NodeBuilder<TNode> PortAlias(string oldId, string id) { schema.Ports.Add(oldId, id); return this; }
        public NodeBuilder<TNode> Migrate(int from, int to, Action<NodeMigration> upgrade)
        {
            if (from < 1 || to != from + 1 || upgrade == null) throw new ArgumentException("必须提供相邻版本的迁移规则。");
            schema.Steps.Add(from, upgrade);
            return this;
        }
    }

    internal sealed class NodeSchema
    {
        internal int Version = 1;
        internal readonly List<string> Keys = new List<string>();
        internal readonly Dictionary<string,string> Fields = new Dictionary<string,string>();
        internal readonly Dictionary<string,string> Ports = new Dictionary<string,string>();
        internal readonly Dictionary<int,Action<NodeMigration>> Steps = new Dictionary<int,Action<NodeMigration>>();
        internal void Install(GraphNodeRegistry.Definition entry)
        {
            if (Steps.Count != Version - 1 || Steps.Keys.Any(k => k >= Version)) throw new ArgumentException($"{entry.Key} 迁移链不完整。");
            var keys = new HashSet<string> { entry.Key };
            foreach (var key in Keys)
                if (string.IsNullOrWhiteSpace(key) || !keys.Add(key)) throw new ArgumentException($"重复或无效的节点别名 {key}。");
            void Validate(Dictionary<string,string> aliases, Func<string,bool> exists)
            {
                foreach (var pair in aliases)
                    if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value) || exists(pair.Key) || !exists(pair.Value))
                        throw new ArgumentException($"{entry.Key} 别名冲突或目标不存在 {pair.Key} → {pair.Value}。");
            }
            Validate(Fields, entry.Parameters.ContainsKey);
            Validate(Ports, id => entry.Ports.Any(p => p.Id == id));
            // 构建器可能由宿主保留，注册完成后不再引用其可变集合。
            var snapshot = new NodeSchema { Version = Version };
            snapshot.Keys.AddRange(Keys);
            foreach (var pair in Fields) snapshot.Fields.Add(pair.Key, pair.Value);
            foreach (var pair in Ports) snapshot.Ports.Add(pair.Key, pair.Value);
            foreach (var pair in Steps) snapshot.Steps.Add(pair.Key, pair.Value);
            entry.Schema = snapshot;
        }
    }

    public sealed partial class GraphNodeRegistry
    {
        public sealed partial class Definition
        {
            internal NodeSchema Schema = new NodeSchema();
            public int Version => Schema.Version;
            public string ResolvePort(string name) => name != null && Schema.Ports.TryGetValue(name, out var current) ? current : name;
            internal void Stamp(BaseNode model) { model.typeKey = Key; model.schemaVersion = Version; }
            internal void ReadParameters(BaseNode model, int version, Dictionary<string,object> fields)
            {
                var migration = new NodeMigration(fields);
                if (version < 1 || version > Version) throw new FormatException($"#{model.id} {Key} 不支持版本 {version}，当前版本 {Version}。");
                try
                {
                    for (; version < Version; version++) Schema.Steps[version](migration);
                    foreach (var pair in Schema.Fields) migration.Rename(pair.Key, pair.Value);
                    foreach (var pair in fields)
                    {
                        if (!Parameters.TryGetValue(pair.Key, out var p)) throw new FormatException($"参数 {pair.Key} 未注册。");
                        p.Set(model, pair.Value);
                    }
                    Stamp(model);
                }
                catch (Exception e) { throw new FormatException($"#{model.id} {Key} v{version} 读取失败，{e.Message}", e); }
            }
            internal BaseNode Decode(GraphDocument.Node record)
            {
                var model = Create();
                model.id = GraphTransaction.ParseId(record.id);
                var fields = record.parameters.ToDictionary(p => p.Key, p => GraphRuntimeUtil.CloneValue(p.Value));
                ReadParameters(model, record.nodeVersion ?? 1, fields);
                if (record.pins != null) model.pins = new List<string>(record.pins);
                return model;
            }
            internal void Encode(BaseNode model, GraphDocument.Node record)
            {
                record.type = Key;
                if (Version > 1) record.nodeVersion = Version;
                if (model.pins != null && model.pins.Count != 0) record.pins = new List<string>(model.pins);
                foreach (var p in Parameters.Values) record.parameters.Add(p.Name, GraphRuntimeUtil.CloneValue(p.Read(model)));
            }
        }
    }

    [Serializable]
    public sealed class MissingGraphNode : BaseNode { }

    [Serializable]
    internal sealed class SavedNodeInfo
    {
        public long id;
        public InternalVector2Int position;
        public string key;
        public int version;
    }

    public partial class BaseGraphProcessor
    {
        private readonly List<string> upgrades = new List<string>();
        public IReadOnlyList<string> Upgrades => upgrades;
        internal void CaptureIdentities(BaseGraph snapshot)
        {
            if (!(this is IGraphProfile profile)) return;
            snapshot.identities = new List<SavedNodeInfo>(snapshot.nodes.Count);
            foreach (var node in snapshot.nodes)
            {
                profile.Registry.Find(node.GetType())?.Stamp(node);
                snapshot.identities.Add(new SavedNodeInfo { id = node.id, position = node.position, key = node.typeKey, version = node.schemaVersion });
            }
        }

        private void UpgradeNodes()
        {
            if (!(this is IGraphProfile profile) || profile.Registry == null) return;
            var registry = profile.Registry;
            // 索引仅在可读节点与保存顺序一致时可信。外部合并后不能凭位置猜测缺失对象。
            bool trusted = Model.identities?.Count == Model.nodes.Count && Model.nodes.Contains(null);
            if (trusted)
            {
                var seen = new HashSet<long>();
                for (int i = 0; i < Model.nodes.Count; i++)
                {
                    var saved = Model.identities[i];
                    if (saved != null && seen.Add(saved.id) && (Model.nodes[i] == null || Model.nodes[i].id == saved.id)) continue;
                    trusted = false;
                    break;
                }
            }
            Dictionary<long, GraphNodeRegistry.Definition> keys = null;
            for (int i = 0; i < Model.nodes.Count; i++)
            {
                var model = Model.nodes[i];
                if (model == null && trusted && Model.identities[i] is SavedNodeInfo info)
                {
                    model = new MissingGraphNode { id = info.id, position = info.position, typeKey = info.key, schemaVersion = info.version };
                    Model.nodes[i] = model;
                }
                if (model == null || model is GraphVariableNode) continue;
                var entry = registry.Find(model.GetType());
                if (entry == null || !string.IsNullOrEmpty(model.typeKey) && registry.Find(model.typeKey) != entry)
                {
                    if (model is MissingGraphNode || !string.IsNullOrEmpty(model.typeKey))
                        ReportDiagnostic($"[MissingNode] #{model.id} {model.typeKey} v{model.schemaVersion} 无法解析，请恢复原声明或脚本。");
                    continue;
                }
                if (entry.Schema.Ports.Count > 0)
                {
                    keys ??= new Dictionary<long, GraphNodeRegistry.Definition>();
                    keys[model.id] = entry;
                }
                int version = model.schemaVersion == 0 ? 1 : model.schemaVersion;
                if (version != entry.Version)
                {
                    try
                    {
                        var copy = (BaseNode)GraphRuntimeUtil.CloneValue(model);
                        entry.ReadParameters(copy, version, entry.Parameters.Values.ToDictionary(p => p.Name, p => p.Read(copy)));
                        Model.nodes[i] = model = copy;
                        upgrades.Add($"#{model.id} {entry.Key} v{version} → v{entry.Version}");
                    }
                    catch (Exception e) { ReportDiagnostic("[MigrationFailed] " + e.Message); continue; }
                }
                if (!string.IsNullOrEmpty(model.typeKey) && model.typeKey != entry.Key) upgrades.Add($"#{model.id} {model.typeKey} → {entry.Key}");
                entry.Stamp(model);
            }
            string Resolve(long id, string name)
            {
                if (!keys.TryGetValue(id, out var entry)) return name;
                var mapped = entry.ResolvePort(name);
                if (mapped != name) upgrades.Add($"#{id} 端口 {name} → {mapped}");
                return mapped;
            }
            if (keys == null) return;
            foreach (var edge in Model.connections)
            {
                if (edge == null) continue;
                edge.fromPort = Resolve(edge.fromNode, edge.fromPort);
                edge.toPort = Resolve(edge.toNode, edge.toPort);
            }
        }
    }
}
