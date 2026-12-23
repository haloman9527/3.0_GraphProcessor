using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Atom.GraphProcessor
{
    // 只有实现了子图执行器的资产才主动开放给调用节点。
    public interface ISubGraphAsset : IGraphAsset { }

    [Serializable]
    public sealed class SubGraphNode : GraphNodeData, INativeAssetNode
    {
        [SerializeField] internal ScriptableObject asset;
        public ScriptableObject Asset => asset;
        public EvaluationPolicy policy;
    }

    public sealed class SubGraphNodeDefinition : NodeDefinition<SubGraphNode>
    {
        protected override void Define(NodeBuilder<SubGraphNode> node) => node.Key(nameof(SubGraphNode))
            .Menu("函数/调用子图").Category("函数").Icon("graph").Color(.43f, .36f, .78f)
            .Property(n => n.policy, label: "求值策略")
            .Tooltip("在检查器选择子图资产。未接线的输入沿用子图默认值，双击标题打开子图。")
            .Keywords("子图", "调用", "函数", "SubGraph", "zitu");
    }

    [ViewModel(typeof(SubGraphNode))]
    public sealed class SubGraphProcessor : BaseNodeProcessor, ISubGraphCall
    {
        public EvaluationPolicy Policy => Call.policy;
        public SubGraphNode Call => (SubGraphNode)Model;
        public object TargetIdentity => Call.asset ? Call.asset : null;

        public SubGraphProcessor(GraphNode record) : base(record)
        {
            // 只信任变量系统支持的类型。无法还原的子图端口留给通用占位逻辑。
            if (record.ports != null)
                foreach (var item in record.ports)
                    if (item != null && item.Valid && item.origin == PortOrigin.Managed && item.kind == PortKind.Data &&
                        types.ContainsKey(item.typeKey) && !Ports.ContainsKey(item.id) &&
                        item.direction == (item.direction.IsInput() ? BasePort.Direction.Left : BasePort.Direction.Right) &&
                        item.capacity == (item.direction.IsInput() ? BasePort.Capacity.Single : BasePort.Capacity.Multi))
                        AttachPort(CreatePort(item));
            RefreshTitle();
        }

        protected override void OnEnabled() => RefreshTitle();
        internal void RefreshTitle() => Title = Call.asset ? Call.asset.name : "调用子图 · 请选择资产";

        private static readonly Dictionary<string, Type> types = Enum.GetValues(typeof(VariableKind)).Cast<VariableKind>()
            .Select(GraphVariable.TypeOf).Where(t => t != typeof(object)).Distinct().ToDictionary(GraphPort.Key);

        internal static PortProcessor CreatePort(GraphPort item)
        {
            var port = PortProcessor.Instance(item.id, item.direction, item.capacity, types[item.typeKey], item.displayName, item.description);
            port.MarkManaged();
            return port;
        }

        internal static bool Matches(GraphPort item, PortProcessor port) => port != null && !port.IsPlaceholder &&
            port.Direction == item.direction && port.Capacity == item.capacity && port.TypeKey == item.typeKey;

        internal bool MatchesInterface(Graph data)
        {
            var expected = ReadInterface(data);
            return expected.Count == Ports.Count && expected.All(item => Matches(item, GetPort(item.id)));
        }

        internal static List<GraphPort> ReadInterface(Graph data)
        {
            var result = new List<GraphPort>();
            var ids = new HashSet<string>();
            foreach (var variable in data.variables)
            {
                if (variable == null || string.IsNullOrWhiteSpace(variable.id) || !ids.Add(variable.id) ||
                    variable.ValueType == typeof(object) || !Enum.IsDefined(typeof(VariableScope), variable.scope))
                    throw new InvalidOperationException("子图变量定义无效。");
                if (variable.scope == VariableScope.Local) continue;
                bool input = variable.scope == VariableScope.Input;
                result.Add(new GraphPort { id = variable.id, displayName = variable.name, description = string.Empty,
                    origin = PortOrigin.Managed, typeKey = GraphPort.Key(variable.ValueType),
                    direction = input ? BasePort.Direction.Left : BasePort.Direction.Right,
                    capacity = input ? BasePort.Capacity.Single : BasePort.Capacity.Multi });
            }
            return result;
        }

        public BaseGraphProcessor CreateInvocation()
        {
            if (!Call.asset || !(Call.asset is ISubGraphAsset asset)) throw new InvalidOperationException("缺少可调用的子图资产。");
            var data = asset.LoadGraph() ?? throw new InvalidOperationException("子图尚未初始化。");
            if (!MatchesInterface(data))
                throw new InvalidOperationException("子图接口已变化，请在检查器同步端口。");
            return data.Clone().CreateProcessor();
        }

        // 编辑器检查整条资产引用链，包含当前尚未保存的父图引用。
        public static void CheckReference(ScriptableObject asset, IGraphAsset parent)
        {
            var path = new HashSet<ScriptableObject>();
            var visited = new HashSet<ScriptableObject>();
            void Visit(ScriptableObject target)
            {
                if (!target || !(target is ISubGraphAsset child)) throw new ArgumentException("请选择可调用的子图资产。");
                if (ReferenceEquals(parent, target) || path.Contains(target)) throw new ArgumentException("禁止子图循环引用。");
                if (path.Count >= 32) throw new ArgumentException("子图调用深度超过 32 层。");
                if (!visited.Add(target)) return;
                path.Add(target);
                var data = child.LoadGraph() ?? throw new ArgumentException("子图尚未初始化，请先保存子图。");
                foreach (var node in data.nodes.Select(n => n?.data).OfType<SubGraphNode>()) if (node.asset) Visit(node.asset);
                path.Remove(target);
            }
            Visit(asset);
        }
    }
}
