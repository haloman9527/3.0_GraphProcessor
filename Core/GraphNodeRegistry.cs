using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    // 由宿主显式注册，禁止按文档中的类型名反射构造节点。
    public sealed class GraphNodeRegistry
    {
        public sealed class Definition
        {
            public string Key { get; internal set; }
            public Type ModelType { get; internal set; }
            public Func<BaseNode> Create { get; internal set; }
            public IReadOnlyDictionary<string,Parameter> Parameters { get; internal set; }
            public Parameter Find(string name) => Parameters.TryGetValue(name, out var value) ? value : null;
        }

        public sealed class Parameter
        {
            public string Name { get; private set; }
            public string Label { get; private set; }
            public Type ValueType { get; private set; }
            public Type ModelType { get; private set; }
            public Func<BaseNode, object> Read { get; private set; }
            private Action<BaseNode, object> write;

            public static Parameter Bind<TNode,T>(string name, string label, Func<TNode,T> get, Action<TNode,T> set) where TNode : BaseNode
            {
                if (string.IsNullOrWhiteSpace(name) || get == null || set == null) throw new ArgumentException("参数定义不完整。");
                return new Parameter { Name = name, Label = label, ValueType = typeof(T), ModelType = typeof(TNode),
                    Read = n => get((TNode)n), write = (n,v) => set((TNode)n, (T)v) };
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
                if (!ValueType.IsInstanceOfType(value) || value is float f && (float.IsInfinity(f) || float.IsNaN(f)) ||
                    value is double d && (double.IsInfinity(d) || double.IsNaN(d)))
                    throw new ArgumentException($"{Name} 需要有效的 {ValueType.Name} 值。");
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
        {
            if (string.IsNullOrWhiteSpace(key) || byKey.ContainsKey(key) || byType.ContainsKey(typeof(T)))
                throw new ArgumentException($"缺失或重复的节点注册 {key}。");
            var fields = new Dictionary<string,Parameter>();
            foreach (var p in parameters)
            {
                if (p == null || !p.ModelType.IsAssignableFrom(typeof(T))) throw new ArgumentException("参数与节点类型不匹配。");
                fields.Add(p.Name, p);
            }
            var entry = new Definition { Key = key, ModelType = typeof(T), Create = () => new T(),
                Parameters = new System.Collections.ObjectModel.ReadOnlyDictionary<string,Parameter>(fields) };
            byKey.Add(key, entry);
            byType.Add(typeof(T), entry);
            ordered.Add(entry);
            return this;
        }
    }
}
