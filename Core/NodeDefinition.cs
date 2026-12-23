using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Parameter = Atom.GraphProcessor.GraphNodeRegistry.Parameter;
using Direction = Atom.GraphProcessor.BasePort.Direction;
using Capacity = Atom.GraphProcessor.BasePort.Capacity;

namespace Atom.GraphProcessor
{
    // 定义类只负责构建声明。注册表持有编译后的只读描述，不保留构建器或节点实例。
    public abstract class NodeDefinition
    {
        internal abstract void Install(GraphNodeRegistry registry);
    }

    public abstract class NodeDefinition<TNode> : NodeDefinition where TNode : BaseNode, new()
    {
        protected abstract void Define(NodeBuilder<TNode> node);
        internal sealed override void Install(GraphNodeRegistry registry) => registry.Define<TNode>(Define);
    }

    public sealed class NodePresentation : IBlueprintHeader
    {
        public string Path { get; }
        public string Title { get; }
        public string Category { get; }
        public string IconName { get; }
        public string Tooltip { get; }
        public InternalColor Color { get; }
        public IReadOnlyList<string> Keywords { get; }
        public bool Hidden { get; }

        internal NodePresentation(string path, string title, string category, string icon, string tooltip,
            InternalColor color, string[] keywords, bool hidden)
        {
            Path = path;
            Title = title ?? path.Substring(path.LastIndexOf('/') + 1);
            Category = category ?? (path.Contains('/') ? path.Substring(0, path.LastIndexOf('/')) : "其他");
            IconName = icon ?? "graph";
            Tooltip = tooltip ?? string.Empty;
            Color = color;
            Keywords = Array.AsReadOnly((string[])keywords.Clone());
            Hidden = hidden;
        }
    }

    public sealed class ExecutionSignal { private ExecutionSignal() { } }

    public sealed class NodePortDefinition
    {
        public string Id { get; }
        public string Label { get; }
        public Type ValueType { get; }
        public Direction Direction { get; }
        public Capacity Capacity { get; }
        public PortValueMode Mode { get; }
        public Parameter Parameter { get; }
        public bool IsExecution { get; }
        public bool CachePerEvaluation { get; }

        internal NodePortDefinition(string id, string label, Type type, Direction direction, Capacity capacity,
            PortValueMode mode, Parameter binding, bool execution, bool cache)
        {
            Id = id;
            Label = label ?? id;
            ValueType = type;
            Direction = direction;
            Capacity = capacity;
            Mode = mode;
            Parameter = binding;
            IsExecution = execution;
            CachePerEvaluation = cache;
        }

        internal Func<BaseNode,bool> Condition;
        internal string TypeGroup;
        public bool Repeatable { get; internal set; }
        internal PortProcessor Create(string pin = null)
        {
            string name = pin ?? Id;
            PortProcessor port = IsExecution ? new ExecutionPort(name, Direction, Capacity) : Direction.IsOutput()
                ? new DataflowPort(name, Direction, Capacity, ValueType) { CachePerEvaluation = CachePerEvaluation }
                : new PortProcessor(name, Direction, Capacity, ValueType);
            port.Template = this;
            if (pin != null) port.DisplayName = Label + " · " + pin.Substring(Id.Length + 1, 5);
            if (Mode != PortValueMode.None) port.BindValue(Mode, Parameter?.Name, Label);
            return port;
        }

        private sealed class ExecutionPort : PortProcessor
        {
            public ExecutionPort(string id, Direction direction, Capacity capacity)
                : base(id, direction, capacity, typeof(ExecutionSignal)) => IsExecution = true;
        }
    }

    public sealed partial class NodeBuilder<TNode> where TNode : BaseNode, new()
    {
        private string key = typeof(TNode).Name;
        private string title, path, category, icon, tooltip;
        private bool hidden;
        private InternalColor color;
        private string[] keywords = Array.Empty<string>();
        private readonly List<Parameter> parameters = new List<Parameter>();
        private readonly List<NodePortDefinition> ports = new List<NodePortDefinition>();

        internal NodeBuilder() { }
        public NodeBuilder<TNode> Key(string value) { key = value; return this; }
        public NodeBuilder<TNode> Menu(string value, bool hidden = false) { path = value; this.hidden = hidden; return this; }
        public NodeBuilder<TNode> Title(string value) { title = value; return this; }
        public NodeBuilder<TNode> Category(string value) { category = value; return this; }
        public NodeBuilder<TNode> Icon(string value) { icon = value; return this; }
        public NodeBuilder<TNode> Tooltip(string value) { tooltip = value; return this; }
        public NodeBuilder<TNode> Color(float r, float g, float b) { color = new InternalColor(r, g, b); return this; }
        public NodeBuilder<TNode> Keywords(params string[] values) { keywords = values ?? Array.Empty<string>(); return this; }

        public NodeBuilder<TNode> Property<T>(Expression<Func<TNode, T>> member, string parameter = null, string label = null,
            Action<PropertyBuilder<TNode, T>> configure = null)
        {
            Bind(member, parameter, label, configure);
            return this;
        }

        public NodeBuilder<TNode> Input<T>(string id, Expression<Func<TNode, T>> member, string label = null, string parameter = null,
            Action<PropertyBuilder<TNode, T>> configure = null)
            => Port(id, label, typeof(T), Direction.Left, Capacity.Single, PortValueMode.InputDefault, Bind(member, parameter, label, configure));

        public NodeBuilder<TNode> ConstantOutput<T>(Expression<Func<TNode, T>> member, string id = ConstValues.FLOW_OUT_PORT_NAME,
            string label = null, string parameter = null, string parameterLabel = null, Action<PropertyBuilder<TNode, T>> configure = null)
            => Port(id, label, typeof(T), Direction.Right, Capacity.Multi, PortValueMode.OutputConstant,
                Bind(member, parameter, parameterLabel ?? label, configure), cache: true);

        public NodeBuilder<TNode> Output<T>(string id, string label = null, bool cache = false)
            => Port(id, label, typeof(T), Direction.Right, Capacity.Multi, PortValueMode.OutputComputed, cache: cache);

        // 结构或事件携带的数据由宿主传递，无需求值器计算输出。
        public NodeBuilder<TNode> DataOutput<T>(string id, Capacity capacity = Capacity.Multi)
            => Port(id, id, typeof(T), Direction.Right, capacity, PortValueMode.None);

        public NodeBuilder<TNode> RequiredInput<T>(string id, Capacity capacity = Capacity.Single)
            => Port(id, id, typeof(T), Direction.Left, capacity, PortValueMode.None);
        public NodeBuilder<TNode> ExecutionInput(string id, Capacity capacity = Capacity.Single, bool vertical = false)
            => Port(id, id, typeof(ExecutionSignal), vertical ? Direction.Top : Direction.Left, capacity, PortValueMode.None, execution: true);
        public NodeBuilder<TNode> ExecutionOutput(string id, Capacity capacity = Capacity.Multi, bool vertical = false)
            => Port(id, id, typeof(ExecutionSignal), vertical ? Direction.Bottom : Direction.Right, capacity, PortValueMode.None, execution: true);

        private NodeBuilder<TNode> Port(string id, string label, Type type, Direction direction, Capacity capacity,
            PortValueMode mode, Parameter binding = null, bool execution = false, bool cache = false)
        {
            if (string.IsNullOrWhiteSpace(id) || ports.Any(p => p.Id == id))
                throw new ArgumentException($"{typeof(TNode).Name} 端口名为空或重复，端口 {id}。");
            ports.Add(new NodePortDefinition(id, label ?? binding?.Label, type, direction, capacity, mode, binding, execution, cache));
            return this;
        }

        private Parameter Bind<T>(Expression<Func<TNode, T>> select, string id, string label, Action<PropertyBuilder<TNode, T>> configure)
        {
            if (!(select?.Body is MemberExpression member) || member.Expression != select.Parameters[0] ||
                member.Member.DeclaringType == typeof(BaseNode) || member.Member is FieldInfo field && field.IsInitOnly ||
                member.Member is PropertyInfo property && (property.SetMethod == null || !property.SetMethod.IsPublic))
                throw new ArgumentException("请选择模型上可写的直接业务字段或属性。");
            string name = member.Member.Name;
            if (parameters.Any(p => p.MemberName == name)) throw new ArgumentException($"字段 {name} 已绑定。");
            var value = Expression.Parameter(typeof(T), "value");
            var write = Expression.Lambda<Action<TNode, T>>(Expression.Assign(member, value), select.Parameters[0], value);
            // 解释执行表达式以兼容无法动态生成 IL 的宿主，委托仅在注册时创建一次。
            var binding = Parameter.Bind(id ?? name, label ?? name, select.Compile(true), write.Compile(true), configure);
            binding.MemberName = name;
            parameters.Add(binding);
            return binding;
        }

        internal GraphNodeRegistry.Definition Build()
        {
            var menu = path ?? title ?? key;
            if (string.IsNullOrWhiteSpace(menu) || menu.Split('/').Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("节点菜单路径无效。");
            var entry = GraphNodeRegistry.Build<TNode>(key, parameters, new NodePresentation(menu, title, category, icon, tooltip,
                color, keywords, hidden), Array.AsReadOnly(ports.ToArray()));
            schema.Install(entry);
            entry.Conditional = ports.Any(p => p.Condition != null);
            return entry;
        }
    }
}
