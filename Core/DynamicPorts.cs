using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    public sealed partial class NodeBuilder<TNode>
    {
        public NodeBuilder<TNode> When(Func<TNode,bool> predicate)
        {
            if (predicate == null || ports.Count == 0 || ports.Last().Condition != null) throw new ArgumentException("请在端口声明后指定一个条件。");
            ports.Last().Condition = model => predicate((TNode)model);
            return this;
        }

        public NodeBuilder<TNode> WildcardInput(string id, string group = "value") => Wildcard(id, group, BasePort.Direction.Left);
        public NodeBuilder<TNode> WildcardOutput(string id, string group = "value") => Wildcard(id, group, BasePort.Direction.Right);
        private NodeBuilder<TNode> Wildcard(string id, string group, BasePort.Direction side)
        {
            if (string.IsNullOrWhiteSpace(group)) throw new ArgumentException("类型组不能为空。");
            Port(id, id, typeof(object), side, side.IsInput() ? BasePort.Capacity.Single : BasePort.Capacity.Multi, PortValueMode.None);
            ports.Last().TypeGroup = group;
            return this;
        }

        public NodeBuilder<TNode> VariableInputs<T>(string prefix, string label) => Repeat<T>(prefix, label, BasePort.Direction.Left);
        public NodeBuilder<TNode> VariableOutputs<T>(string prefix, string label) => Repeat<T>(prefix, label, BasePort.Direction.Right);
        private NodeBuilder<TNode> Repeat<T>(string prefix, string label, BasePort.Direction side)
        {
            if (string.IsNullOrWhiteSpace(prefix) || prefix.Contains(":") || string.IsNullOrWhiteSpace(label)) throw new ArgumentException("可变端口需指定有效前缀和名称。");
            Port(prefix, label, typeof(T), side, side.IsInput() ? BasePort.Capacity.Single : BasePort.Capacity.Multi,
                PortValueMode.None, execution: typeof(T) == typeof(ExecutionSignal));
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
                AddPort(template.Create());
            }
            if (Model.pins != null)
                foreach (var id in Model.pins)
                {
                    var template = RepeatTemplate(id);
                    if (template == null || Ports.ContainsKey(id)) { InvalidPins = true; continue; }
                    AddPort(template.Create(id));
                }
        }
        internal bool InvalidPins { get; private set; }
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
        internal void RestorePin(PortProcessor port, int index)
        {
            Model.pins.Insert(index, port.Name);
            AddPort(port);
            var list = port.Direction.IsInput() ? m_InPorts : m_OutPorts;
            for (int i = index + 1; i < Model.pins.Count; i++)
            {
                if (!Ports.TryGetValue(Model.pins[i], out var next) || next.Direction != port.Direction) continue;
                list.Remove(port);
                list.Insert(list.IndexOf(next), port);
                break;
            }
        }
    }

    public partial class PortProcessor
    {
        internal NodePortDefinition Template;
        public bool IsVariablePin => Template?.Repeatable == true;
        public bool IsConditional => Template?.Condition != null;
        public bool IsWildcard => Template?.TypeGroup != null;
        private bool active = true;
        public bool IsActive => active;
        internal void RefreshCondition()
        {
            if (IsConditional) SetFieldValue(ref active, Template.Condition(Owner.Model), nameof(IsActive));
        }
        internal void Infer(Type type)
        {
            if (!IsWildcard) return;
            foreach (var peer in Owner.Ports.Values)
                if (peer.Template?.TypeGroup == Template.TypeGroup) peer.PortType = type;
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
        private void EditPin(GraphEdit edit)
        {
            if (edit.HasValue || edit.x.HasValue || edit.y.HasValue || edit.type != null || edit.from != null || edit.fromPort != null ||
                edit.to != null || edit.toPort != null || edit.ids != null || edit.input != null || edit.output != null)
                throw new ArgumentException("端口编辑只接受节点 ID 和端口标识。");
            if (!graph.Nodes.TryGetValue(GraphTransaction.ParseId(edit.id), out var node)) throw new ArgumentException("找不到可变端口的节点。");
            var id = edit.parameter;
            var template = node.RepeatTemplate(id) ?? throw new ArgumentException("端口标识或声明无效。");
            var pins = node.Model.pins ??= new List<string>();
            if (edit.op == "addPin")
            {
                if (node.Ports.ContainsKey(id)) throw new ArgumentException("端口已存在。");
                var port = edit.preparedPin ??= template.Create(id);
                Record(() => { node.RemovePort(port); pins.Remove(id); });
                pins.Add(id);
                node.AddPort(port);
            }
            else
            {
                int index = pins.IndexOf(id);
                if (index < 0 || !node.Ports.TryGetValue(id, out var port) || !port.IsVariablePin) throw new ArgumentException("可变端口已失效。");
                while (port.Connections.Count > 0) Disconnect(port.Connections[port.Connections.Count - 1]);
                Record(() => node.RestorePin(port, index));
                pins.RemoveAt(index);
                node.RemovePort(port);
            }
        }
    }
}
