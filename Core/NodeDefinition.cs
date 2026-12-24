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

    public abstract class NodeDefinition<TNode> : NodeDefinition where TNode : GraphNodeData, new()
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
        public EvaluationPolicy Policy { get; }
        public bool HideLabel { get; }

        internal NodePortDefinition(string id, string label, Type type, Direction direction, Capacity capacity,
            PortValueMode mode, Parameter binding, bool execution, EvaluationPolicy policy, bool hideLabel)
        {
            Id = id;
            Label = label ?? id;
            HideLabel = hideLabel;
            ValueType = type;
            Direction = direction;
            Capacity = capacity;
            Mode = mode;
            Parameter = binding;
            IsExecution = execution;
            Policy = policy;
        }

        internal Func<GraphNodeData,bool> Condition;
        internal InputCondition InputCondition;
        internal string TypeGroup;
        public bool Repeatable { get; internal set; }
        internal PortProcessor Create(string portId = null, string label = null, bool? hideLabel = null)
        {
            string name = portId ?? Id;
            PortProcessor port = !IsExecution && Direction.IsOutput()
                ? new DataflowPort(name, Direction, Capacity, ValueType) { Policy = Policy }
                : new PortProcessor(name, Direction, Capacity, ValueType);
            port.Template = this;
            port.HideLabel = hideLabel ?? HideLabel;
            if (Mode != PortValueMode.None) port.BindValue(Mode, Parameter?.Name, Label);
            else if (portId != null) port.DisplayName = string.IsNullOrWhiteSpace(label)
                ? Label + " · " + portId.Substring(Id.Length + 1, 5) : label;
            else port.DisplayName = Label;
            return port;
        }

    }

    public sealed partial class NodeBuilder<TNode> where TNode : GraphNodeData, new()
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

        // 只参加文档交换和业务差异，不向检查器和 set 命令暴露写入入口。
        private readonly List<Parameter> persisted = new List<Parameter>();
        public NodeBuilder<TNode> Persist<T>(Expression<Func<TNode, T>> member, string name = null)
        {
            Bind(member, name, null, null, true);
            return this;
        }

        public NodeBuilder<TNode> Property<T>(Expression<Func<TNode, T>> member, string parameter = null, string label = null,
            Action<PropertyBuilder<TNode, T>> configure = null, string backingField = null)
        {
            var binding = Bind(member, parameter, label, configure);
            if (backingField != null)
            {
                if (!(((MemberExpression)member.Body).Member is PropertyInfo) ||
                    !GraphRuntimeUtil.BusinessFields(typeof(TNode)).Any(f => f.Name == backingField && f.FieldType == typeof(T)))
                    throw new ArgumentException($"属性 {binding.MemberName} 没有匹配的持久化字段 {backingField}。");
                binding.BackingField = backingField;
            }
            return this;
        }

        public NodeBuilder<TNode> Input<T>(string id, Expression<Func<TNode, T>> member, string label = null, string parameter = null,
            Action<PropertyBuilder<TNode, T>> configure = null, bool vertical = false, bool hideLabel = false)
            => Port(id, label, typeof(T), InputSide(vertical), Capacity.Single, PortValueMode.InputDefault,
                Bind(member, parameter, label, configure), hideLabel: hideLabel);

        public NodeBuilder<TNode> ConstantOutput<T>(Expression<Func<TNode, T>> member, string id = ConstValues.FLOW_OUT_PORT_NAME,
            string label = null, string parameter = null, string parameterLabel = null, Action<PropertyBuilder<TNode, T>> configure = null,
            bool vertical = false, bool hideLabel = false)
            => Port(id, label, typeof(T), OutputSide(vertical), Capacity.Multi, PortValueMode.OutputConstant,
                Bind(member, parameter, parameterLabel ?? label, configure), policy: EvaluationPolicy.Pure, hideLabel: hideLabel);

        public NodeBuilder<TNode> Output<T>(string id, string label = null, bool vertical = false, bool hideLabel = false)
            => Output<T>(id, EvaluationPolicy.Auto, label, vertical, hideLabel);

        public NodeBuilder<TNode> Output<T>(string id, EvaluationPolicy policy, string label = null, bool vertical = false, bool hideLabel = false)
        {
            if (!Enum.IsDefined(typeof(EvaluationPolicy), policy)) throw new ArgumentOutOfRangeException(nameof(policy));
            return Port(id, label, typeof(T), OutputSide(vertical), Capacity.Multi, PortValueMode.OutputComputed, policy: policy, hideLabel: hideLabel);
        }

        // 结构或事件携带的数据由宿主传递，无需求值器计算输出。
        public NodeBuilder<TNode> DataOutput<T>(string id, Capacity capacity = Capacity.Multi, bool vertical = false, string label = null, bool hideLabel = false)
            => Port(id, label, typeof(T), OutputSide(vertical), capacity, PortValueMode.None, hideLabel: hideLabel);

        public NodeBuilder<TNode> RequiredInput<T>(string id, Capacity capacity = Capacity.Single, bool vertical = false, string label = null, bool hideLabel = false)
            => Port(id, label, typeof(T), InputSide(vertical), capacity, PortValueMode.None, hideLabel: hideLabel);

        public NodeBuilder<TNode> ExecutionInput(string id, Capacity capacity = Capacity.Single, bool vertical = false, string label = null, bool? hideLabel = null)
            => Port(id, label, typeof(ExecutionSignal), InputSide(vertical), capacity, PortValueMode.None, execution: true,
                hideLabel: hideLabel ?? (vertical && label == null));

        public NodeBuilder<TNode> ExecutionOutput(string id, Capacity capacity = Capacity.Multi, bool vertical = false, string label = null, bool hideLabel = false)
            => Port(id, label, typeof(ExecutionSignal), OutputSide(vertical), capacity, PortValueMode.None, execution: true, hideLabel: hideLabel);

        private static Direction InputSide(bool vertical) => vertical ? Direction.Top : Direction.Left;
        private static Direction OutputSide(bool vertical) => vertical ? Direction.Bottom : Direction.Right;

        private NodeBuilder<TNode> Port(string id, string label, Type type, Direction direction, Capacity capacity,
            PortValueMode mode, Parameter binding = null, bool execution = false, EvaluationPolicy policy = EvaluationPolicy.Auto, bool hideLabel = false)
        {
            if (string.IsNullOrWhiteSpace(id) || ports.Any(p => p.Id == id))
                throw new ArgumentException($"{typeof(TNode).Name} 端口名为空或重复，端口 {id}。");
            ports.Add(new NodePortDefinition(id, label ?? binding?.Label, type, direction, capacity, mode, binding, execution, policy, hideLabel));
            return this;
        }

        private Parameter Bind<T>(Expression<Func<TNode, T>> select, string id, string label, Action<PropertyBuilder<TNode, T>> configure, bool storageOnly = false)
        {
            if (!(select?.Body is MemberExpression member) || member.Expression != select.Parameters[0] ||
                member.Member is FieldInfo field && field.IsInitOnly ||
                member.Member is PropertyInfo property && (property.SetMethod == null || !property.SetMethod.IsPublic))
                throw new ArgumentException("请选择模型上可写的直接业务字段或属性。");
            string name = member.Member.Name;
            if (parameters.Any(p => p.MemberName == name) || persisted.Any(p => p.MemberName == name)) throw new ArgumentException($"字段 {name} 已绑定。");
            var value = Expression.Parameter(typeof(T), "value");
            var write = Expression.Lambda<Action<TNode, T>>(Expression.Assign(member, value), select.Parameters[0], value);
            // 解释执行表达式以兼容无法动态生成 IL 的宿主，委托仅在注册时创建一次。
            var binding = Parameter.Bind(id ?? name, label ?? name, select.Compile(true), write.Compile(true), configure);
            binding.MemberName = name;
            (storageOnly ? persisted : parameters).Add(binding);
            return binding;
        }

        private int version = 1;
        public NodeBuilder<TNode> Version(int value)
        {
            if (value < 1) throw new ArgumentOutOfRangeException(nameof(value));
            version = value;
            return this;
        }

        internal GraphNodeRegistry.Definition Build()
        {
            var menu = path ?? title ?? key;
            if (string.IsNullOrWhiteSpace(menu) || menu.Split('/').Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("节点菜单路径无效。");
            var entry = GraphNodeRegistry.Build<TNode>(key, parameters, new NodePresentation(menu, title, category, icon, tooltip,
                color, keywords, hidden), Array.AsReadOnly(ports.ToArray()));
            entry.Version = version;
            entry.DocumentFields = persisted.Count == 0 ? entry.Parameters :
                new System.Collections.ObjectModel.ReadOnlyDictionary<string,Parameter>(parameters.Concat(persisted).ToDictionary(p => p.Name));
            foreach (var port in ports) port.InputCondition?.Validate(ports, port.Id);
            foreach (var parameter in parameters)
            {
                if (parameter.BackingField != null && (entry.DocumentFields.Values.Any(p => p.MemberName == parameter.BackingField) ||
                    !entry.EditableMembers.Add(parameter.BackingField)))
                    throw new ArgumentException($"存储字段 {parameter.BackingField} 已绑定。");
                parameter.Editor.VisibleInput?.Validate(ports, null);
                parameter.Editor.EnabledInput?.Validate(ports, null);
            }
            entry.HasInputConditions = ports.Any(p => p.InputCondition != null) || parameters.Any(p => p.Editor.HasInputConditions);
            entry.Conditional = ports.Any(p => p.Condition != null || p.InputCondition != null);
            return entry;
        }
    }
}
