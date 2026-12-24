using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    // 配置由注册表持有，不把服务实例序列化到业务图。依赖必须先注册，避免循环。
    public sealed class GraphFeatures
    {
        private readonly Dictionary<Type, object> services = new Dictionary<Type, object>();
        private readonly Dictionary<Type, GraphNodeRule> rules = new Dictionary<Type, GraphNodeRule>();
        private bool frozen;
        public T Get<T>() where T : class => services.TryGetValue(typeof(T), out var value) ? (T)value : null;
        public GraphFeatures Use<T>(T service, Type[] requires = null, Type[] conflicts = null) where T : class
        {
            EnsureMutable();
            var type = typeof(T);
            if (service == null) throw new ArgumentNullException(nameof(service));
            if (services.ContainsKey(type)) throw new ArgumentException($"重复能力 {type.Name}。");
            foreach (var dependency in requires ?? Type.EmptyTypes)
                if (dependency == null) throw new ArgumentException("依赖类型不能为空。");
                else if (!services.ContainsKey(dependency)) throw new InvalidOperationException($"{type.Name} 缺少依赖 {dependency.Name}。");
            if (blocked.TryGetValue(type, out var owner)) throw new InvalidOperationException($"{type.Name} 与 {owner.Name} 冲突。");
            foreach (var other in conflicts ?? Type.EmptyTypes)
                if (other == null || other == type || services.ContainsKey(other)) throw new InvalidOperationException($"{type.Name} 的冲突声明无效或与已有能力冲突。");
            services.Add(type, service);
            foreach (var other in conflicts ?? Type.EmptyTypes) blocked[other] = type;
            return this;
        }
        private readonly Dictionary<Type, Type> blocked = new Dictionary<Type, Type>();
        private void EnsureMutable()
        {
            if (frozen) throw new InvalidOperationException("图已经加载，请在创建图处理器之前注册能力。");
        }
        internal void Freeze() => frozen = true;
        public GraphFeatures Node<T>(Func<BaseGraphProcessor,T,bool> accepts,
            Func<BaseGraphProcessor,GraphNode,BaseNodeProcessor> create = null, string editRestriction = null,
            Action<BaseGraphProcessor,BaseNodeProcessor,GraphValidationResult> validate = null,
            Action<GraphNodeData,GraphNodeInfo> describe = null) where T : GraphNodeData
        {
            EnsureMutable();
            if (accepts == null) throw new ArgumentNullException(nameof(accepts));
            rules.Add(typeof(T), new GraphNodeRule
            {
                Accepts = (g,m) => accepts(g,(T)m),
                Create = create,
                Restriction = editRestriction, Validate = validate, Describe = describe
            });
            return this;
        }
        internal GraphNodeRule Find(Type type) => rules.TryGetValue(type, out var rule) ? rule : null;
        internal static GraphFeatures Defaults()
        {
            var features = new GraphFeatures();
            GraphVariables.Register(features);
            PortConversionProcessor.Register(features);
            return features;
        }
    }

    internal sealed class GraphNodeRule
    {
        internal Func<BaseGraphProcessor,GraphNodeData,bool> Accepts;
        internal Func<BaseGraphProcessor,GraphNode,BaseNodeProcessor> Create;
        internal string Restriction;
        internal Action<BaseGraphProcessor,BaseNodeProcessor,GraphValidationResult> Validate;
        internal Action<GraphNodeData,GraphNodeInfo> Describe;
    }

    public sealed partial class GraphNodeRegistry
    {
        public GraphFeatures Features { get; } = GraphFeatures.Defaults();
        public GraphNodeRegistry Configure(Action<GraphFeatures> configure)
        {
            EnsureMutable();
            configure(Features);
            return this;
        }
    }

    public sealed class BlackboardAccess : IGraphVariablePolicy
    {
        public bool SupportsVariables { get; }
        public bool SupportsVariableWrites { get; }
        public BlackboardAccess(bool enabled, bool writable = true)
        {
            SupportsVariables = enabled;
            SupportsVariableWrites = enabled && writable;
        }
    }

    public interface IGraphDocumentReader
    {
        Type DataType { get; }
        string Encode(GraphData data);
        GraphData Decode(string payload);
        BaseGraphProcessor CreateProcessor(Graph model);
    }

    // 图级载荷由业务显式编码，文档不提供 CLR 类型名或反射构造入口。
    public sealed class GraphDocumentReader<T> : IGraphDocumentReader where T : GraphData, new()
    {
        private readonly Func<T,string> encode;
        private readonly Func<string,T> decode;
        private readonly Func<Graph,BaseGraphProcessor> create;
        public Type DataType => typeof(T);

        public GraphDocumentReader(Func<T,string> encode = null, Func<string,T> decode = null,
            Func<Graph,BaseGraphProcessor> create = null)
        {
            if ((encode == null) != (decode == null)) throw new ArgumentException("图业务数据必须同时提供编码和解码。");
            this.encode = encode;
            this.decode = decode;
            this.create = create;
        }

        private void CheckCodec()
        {
            if (encode == null && GraphRuntimeUtil.HasInstanceFields(typeof(T)))
                throw new NotSupportedException($"{typeof(T).Name} 包含业务字段，请提供图数据编解码器或保存原生资产。");
        }

        public string Encode(GraphData data)
        {
            CheckCodec();
            if (encode == null) return null;
            return encode((T)data) ?? throw new FormatException("图业务数据编码为空。");
        }

        public GraphData Decode(string payload)
        {
            CheckCodec();
            if (decode == null && payload == null) return new T();
            if (payload == null || decode == null) throw new FormatException("图业务数据与当前声明不匹配。");
            return decode(payload) ?? throw new FormatException("图业务数据解码为空。");
        }

        public BaseGraphProcessor CreateProcessor(Graph model) => create == null ? model.CreateProcessor() : create(model);
    }
}
