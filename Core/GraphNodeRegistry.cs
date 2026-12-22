using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    // 由宿主显式注册，禁止按文档中的类型名反射构造节点。
    public sealed partial class GraphNodeRegistry
    {
        public sealed partial class Definition
        {
            public string Key { get; internal set; }
            internal bool Conditional;
            public Type ModelType { get; internal set; }
            public Func<BaseNode> Create { get; internal set; }
            public IReadOnlyDictionary<string,Parameter> Parameters { get; internal set; }
            public NodePresentation Presentation { get; internal set; }
            public IReadOnlyList<NodePortDefinition> Ports { get; internal set; } = Array.Empty<NodePortDefinition>();
            internal Parameter FindMember(string member)
            {
                var parameter = Find(member);
                if (parameter != null && (parameter.MemberName == null || parameter.MemberName == member)) return parameter;
                return Parameters.Values.FirstOrDefault(p => p.MemberName == member);
            }
            public Parameter Find(string name) => name != null && Parameters.TryGetValue(Schema.Fields.TryGetValue(name, out var current) ? current : name, out var value) ? value : null;
        }

        public sealed class Parameter
        {
            public string Name { get; private set; }
            public PropertyDescriptor Editor { get; private set; } = PropertyDescriptor.Default;
            public string MemberName { get; internal set; }
            public string Label { get; private set; }
            public Type ValueType { get; private set; }
            public Type ModelType { get; private set; }
            public Func<BaseNode, object> Read { get; private set; }
            private Action<BaseNode, object> write;

            public static Parameter Bind<TNode,T>(string name, string label, Func<TNode,T> get, Action<TNode,T> set,
                Action<PropertyBuilder<TNode,T>> configure = null) where TNode : BaseNode
            {
                if (string.IsNullOrWhiteSpace(name) || get == null || set == null) throw new ArgumentException("参数定义不完整。");
                var parameter = new Parameter { Name = name, Label = label, ValueType = typeof(T), ModelType = typeof(TNode),
                    Read = n => get((TNode)n), write = (n,v) => set((TNode)n, (T)v) };
                if (configure != null)
                {
                    var builder = new PropertyBuilder<TNode,T>();
                    configure(builder);
                    parameter.Editor = builder.Build(label ?? name);
                }
                return parameter;
            }

            public void Set(BaseNode model, object value) => write(model, Normalize(value));

            public object Normalize(object value)
            {
                // JSON 数值按声明类型做有界转换，拒绝字符串强转和小数截断。
                if (value is long || value is int || value is double || value is float || value is decimal)
                {
                    if (ValueType == typeof(float)) value = Convert.ToSingle(value);
                    else if (ValueType == typeof(double)) value = Convert.ToDouble(value);
                    else if ((value is int || value is long) && ValueType == typeof(int)) value = checked(Convert.ToInt32(value));
                    else if (ValueType == typeof(long) && value is int i) value = (long)i;
                }
                // 允许可选的嵌套对象恢复为 null，字符串仍沿用原有写入约束。
                if (value == null && !ValueType.IsValueType && ValueType != typeof(string))
                {
                    Editor.Validate?.Invoke(null);
                    return null;
                }
                if (!ValueType.IsInstanceOfType(value) || value is float f && (float.IsInfinity(f) || float.IsNaN(f)) ||
                    value is double d && (double.IsInfinity(d) || double.IsNaN(d)))
                    throw new ArgumentException($"{Name} 需要有效的 {ValueType.Name} 值。");
                Editor.Validate?.Invoke(value);
                return value;
            }
        }

        private readonly Dictionary<string,Definition> byKey = new Dictionary<string,Definition>(StringComparer.Ordinal);
        private readonly Dictionary<Type,Definition> byType = new Dictionary<Type,Definition>();
        private readonly List<Definition> ordered = new List<Definition>();
        public IReadOnlyList<Definition> Entries => ordered.AsReadOnly();
        public Definition Find(string key) => key != null && byKey.TryGetValue(key, out var value) ? value : null;
        public Definition Find(Type type) => byType.TryGetValue(type, out var value) ? value : null;

        public GraphNodeRegistry Register<T>(string key, params Parameter[] parameters) where T : BaseNode, new()
            => Add(Build<T>(key, parameters));

        public GraphNodeRegistry Define<T>(Action<NodeBuilder<T>> define) where T : BaseNode, new()
        {
            if (define == null) throw new ArgumentNullException(nameof(define));
            var builder = new NodeBuilder<T>();
            define(builder);
            return Add(builder.Build());
        }

        public GraphNodeRegistry Register<TDefinition>() where TDefinition : NodeDefinition, new()
        {
            new TDefinition().Install(this);
            return this;
        }

        // 仅扫描宿主指定的定义集合。先在临时注册表检查冲突，全部成功后再合并。
        public GraphNodeRegistry Discover<TFamily>()
        {
            var pending = new GraphNodeRegistry();
            foreach (var type in TypesCache.GetTypesDerivedFrom<NodeDefinition>()
                .Where(t => !t.IsAbstract && !t.ContainsGenericParameters && typeof(TFamily).IsAssignableFrom(t))
                .OrderBy(t => t.FullName, StringComparer.Ordinal))
                ((NodeDefinition)Activator.CreateInstance(type)).Install(pending);
            foreach (var entry in pending.ordered) Check(entry);
            foreach (var entry in pending.ordered) Add(entry);
            return this;
        }

        internal static Definition Build<T>(string key, IEnumerable<Parameter> parameters, NodePresentation presentation = null,
            IReadOnlyList<NodePortDefinition> ports = null) where T : BaseNode, new()
        {
            var fields = new Dictionary<string,Parameter>();
            foreach (var p in parameters)
            {
                if (p == null || !p.ModelType.IsAssignableFrom(typeof(T))) throw new ArgumentException("参数与节点类型不匹配。");
                fields.Add(p.Name, p);
            }
            var entry = new Definition { Key = key, ModelType = typeof(T),
                Parameters = new System.Collections.ObjectModel.ReadOnlyDictionary<string,Parameter>(fields) };
            entry.Create = () => { var item = new T(); entry.Stamp(item); return item; };
            entry.Presentation = presentation;
            if (ports != null) entry.Ports = ports;
            return entry;
        }

        private void Check(Definition entry)
        {
            if (string.IsNullOrWhiteSpace(entry.Key) || entry.Key == "$get" || entry.Key == "$set" || byKey.ContainsKey(entry.Key) || byType.ContainsKey(entry.ModelType) ||
                entry.Schema.Keys.Any(k => k == "$get" || k == "$set" || byKey.ContainsKey(k)))
                throw new ArgumentException($"缺失或重复的节点注册 {entry.Key}。");
        }

        private GraphNodeRegistry Add(Definition entry)
        {
            Check(entry);
            byKey.Add(entry.Key, entry);
            foreach (var alias in entry.Schema.Keys) byKey.Add(alias, entry);
            byType.Add(entry.ModelType, entry);
            ordered.Add(entry);
            return this;
        }
    }
}
