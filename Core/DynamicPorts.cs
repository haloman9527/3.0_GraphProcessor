using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    public sealed partial class NodeBuilder<TNode>
    {
        public NodeBuilder<TNode> When(Func<TNode,bool> predicate)
        {
            if (predicate == null || ports.Count == 0 || ports.Last().Condition != null || ports.Last().InputCondition != null) throw new ArgumentException("请在端口声明后指定一个条件。");
            ports.Last().Condition = model => predicate((TNode)model);
            return this;
        }

        public NodeBuilder<TNode> WildcardInput(string id, string group = "value", string label = null, bool vertical = false, bool hideLabel = false)
            => Wildcard(id, group, InputSide(vertical), label, hideLabel);
        public NodeBuilder<TNode> WildcardOutput(string id, string group = "value", string label = null, bool vertical = false, bool hideLabel = false)
            => Wildcard(id, group, OutputSide(vertical), label, hideLabel);
        private NodeBuilder<TNode> Wildcard(string id, string group, BasePort.Direction side, string label, bool hideLabel)
        {
            if (string.IsNullOrWhiteSpace(group)) throw new ArgumentException("类型组不能为空。");
            Port(id, label, typeof(object), side, side.IsInput() ? BasePort.Capacity.Single : BasePort.Capacity.Multi, PortValueMode.None, hideLabel: hideLabel);
            ports.Last().TypeGroup = group;
            return this;
        }

        public NodeBuilder<TNode> DynamicInputs<T>(string prefix, string label, bool vertical = false, bool hideLabel = false)
            => Repeat<T>(prefix, label, InputSide(vertical), hideLabel);
        public NodeBuilder<TNode> DynamicOutputs<T>(string prefix, string label, bool vertical = false, bool hideLabel = false)
            => Repeat<T>(prefix, label, OutputSide(vertical), hideLabel);
        private NodeBuilder<TNode> Repeat<T>(string prefix, string label, BasePort.Direction side, bool hideLabel)
        {
            if (string.IsNullOrWhiteSpace(prefix) || prefix.Contains(":") || string.IsNullOrWhiteSpace(label)) throw new ArgumentException("可变端口需指定有效前缀和名称。");
            Port(prefix, label, typeof(T), side, side.IsInput() ? BasePort.Capacity.Single : BasePort.Capacity.Multi,
                PortValueMode.None, execution: typeof(T) == typeof(ExecutionSignal), hideLabel: hideLabel);
            ports.Last().Repeatable = true;
            return this;
        }
    }

    public partial class BaseNodeProcessor
    {
        internal void BuildPorts(GraphNodeRegistry.Definition definition)
        {
            foreach (var template in definition.Ports)
            {
                if (template.Repeatable) continue;
                AttachPort(template.Create());
            }
            BuildDynamicPorts();
        }

        private void BuildDynamicPorts()
        {
            if (Record.ports == null) return;
            foreach (var item in Record.ports)
            {
                if (item?.origin != PortOrigin.Dynamic || !item.Valid) continue;
                var template = RepeatTemplate(item.id);
                if (template != null && !Ports.ContainsKey(item.id)) AttachPort(template.Create(item.id, item.displayName, item.hideLabel));
            }
        }
        internal NodePortDefinition RepeatTemplate(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            int split = id.IndexOf(':');
            if (split < 1 || !Guid.TryParseExact(id.Substring(split + 1), "N", out _)) return null;
            string prefix = id.Substring(0, split);
            return Definition?.Ports.FirstOrDefault(t => t.Repeatable && t.Id == prefix);
        }
        internal void RefreshConditions()
        {
            if (Definition == null || !Definition.Conditional) return;
            foreach (var port in Ports.Values) port.RefreshCondition();
        }
    }

    public partial class PortProcessor
    {
        internal NodePortDefinition Template;
        public bool IsDynamicPort => Template?.Repeatable == true;
        public bool IsConditional => Template?.Condition != null || Template?.InputCondition != null;
        public bool IsWildcard => Template?.TypeGroup != null;
        private ConditionState lastCondition = ConditionState.Active;
        private string conditionError;
        public string ConditionError => conditionError;
        public ConditionState Condition
        {
            get
            {
                conditionError = null;
                if (Template?.InputCondition != null) return Template.InputCondition.Preview(Owner, out conditionError);
                try { return Template?.Condition?.Invoke(Owner.Model) == false ? ConditionState.Inactive : ConditionState.Active; }
                catch (Exception ex)
                {
                    conditionError = "条件求值失败，" + ex.GetBaseException().Message;
                    return ConditionState.Error;
                }
            }
        }
        public bool IsActive => !IsPlaceholder && (Condition is ConditionState.Active or ConditionState.Runtime);
        internal void RefreshCondition()
        {
            if (IsConditional) SetFieldValue(ref lastCondition, Condition, nameof(IsActive));
        }
        internal void Infer(Type type)
        {
            if (!IsWildcard) return;
            foreach (var peer in Owner.Ports.Values)
                if (peer.Template?.TypeGroup == Template.TypeGroup && peer.PortType != type)
                    peer.SetFieldValue(ref peer.inferredType, type == typeof(object) ? null : type, nameof(BasePort.portType));
        }
        internal void ResetInference()
        {
            if (!IsWildcard) return;
            foreach (var peer in Owner.Ports.Values)
                if (peer.Template?.TypeGroup == Template.TypeGroup && peer.Connections.Count != 0) return;
            Infer(typeof(object));
        }
    }

    public sealed partial class GraphEditCommand
    {
        private void EditPort(GraphEdit edit)
        {
            if (edit.HasValue || edit.x.HasValue || edit.y.HasValue || edit.type != null || edit.from != null || edit.fromPort != null ||
                edit.to != null || edit.toPort != null || edit.ids != null || edit.input != null || edit.output != null)
                throw new ArgumentException("端口编辑只接受节点 ID 和端口标识。");
            if (!graph.Nodes.TryGetValue(GraphTransaction.ParseId(edit.id), out var node)) throw new ArgumentException("找不到端口所属节点。");
            var id = edit.parameter;
            if (string.IsNullOrWhiteSpace(id) || node.InvalidPorts || node.IsReadOnly) throw new ArgumentException("端口标识或节点记录无效。");
            bool instance = edit.op is "addInstancePort" or "removeInstancePort";
            if (instance && (edit.sourceNode != node || !node.AllowsInstancePorts))
                throw new ArgumentException("实例端口只能通过未声明节点的活动引用编辑。");
            if (edit.op is "addDynamicPort" or "addInstancePort")
            {
                if (node.Ports.ContainsKey(id)) throw new ArgumentException("端口已存在。");
                if (instance)
                {
                    var spec = edit.instancePort ?? throw new ArgumentException("缺少实例端口信息。");
                    if ((uint)spec.direction > (uint)BasePort.Direction.Bottom || (uint)spec.capacity > (uint)BasePort.Capacity.Multi)
                        throw new ArgumentException("端口方向或容量无效。");
                    edit.preparedPort ??= PortProcessor.Instance(id, spec.direction, spec.capacity, spec.type, edit.portLabel, hideLabel: edit.portHidden ?? false);
                }
                else
                {
                    var template = node.RepeatTemplate(id) ?? throw new ArgumentException("可变端口标识或声明无效。");
                    edit.preparedPort ??= template.Create(id, edit.portLabel, edit.portHidden);
                }
                var added = edit.preparedPort;
                if (instance && !added.RegisteredFor(graph)) throw new ArgumentException("实例端口类型未注册，请先调用 RegisterType<T>()。");
                Record(() => { if (added.Owner == node) node.DetachPort(added); });
                node.AttachPort(added);
                return;
            }

            var port = node.GetPort(id);
            int index = node.Record.ports.FindIndex(p => p?.id == id);
            if (index < 0 || port == null || port.IsPlaceholder ||
                (instance ? edit.sourcePort != port || port.Origin != PortOrigin.Instance : !port.IsDynamicPort))
                throw new ArgumentException("端口已失效或不允许移除。");
            if (graph.QuarantinedConnections.Any(e => e.FromPort == port || e.ToPort == port))
                throw new InvalidOperationException("请先修复此端口的异常连线。");
            while (port.Connections.Count > 0) Disconnect(port.Connections[port.Connections.Count - 1]);
            Record(() => node.AttachPort(port, index));
            node.DetachPort(port);
        }
    }
}
