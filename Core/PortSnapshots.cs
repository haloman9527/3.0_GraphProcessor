using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    public partial class PortProcessor
    {
        internal GraphPort SavedPort { get; private set; }
        public string TypeKey => SavedPort?.typeKey ?? GraphPort.Key(Template?.ValueType ?? PortType);
        private bool managed;
        public PortOrigin Origin => SavedPort?.origin ?? (IsDynamicPort ? PortOrigin.Dynamic : Template != null ? PortOrigin.Static :
            managed ? PortOrigin.Managed : PortOrigin.Instance);

        internal void MarkManaged() => managed = true;

        internal bool RegisteredFor(BaseGraphProcessor graph) =>
            PortConverterRegistry.For(graph).ResolveInstanceType(GraphPort.Key(PortType)) == PortType;

        private string instanceDescription;
        public string Description => SavedPort?.description ?? instanceDescription ?? BoundParameter?.Editor?.Tooltip;

        internal static PortProcessor Instance(string id, BasePort.Direction direction, BasePort.Capacity capacity,
            Type type, string label = null, string description = null, bool hideLabel = false) => new PortProcessor(id, direction, capacity, type)
            {
                DisplayName = label ?? id, HideLabel = hideLabel, instanceDescription = description
            };
        private PortStatus binding;
        public bool IsPlaceholder => binding != PortStatus.Normal;
        public PortStatus Status => IsPlaceholder ? binding : IsActive ? PortStatus.Normal : PortStatus.Inactive;

        internal static PortProcessor Placeholder(GraphPort record, PortStatus status) =>
            new PortProcessor(record.id, record.direction, record.capacity,
                record.kind == PortKind.Execution ? typeof(ExecutionSignal) : typeof(object))
            {
                SavedPort = record, binding = status, HideLabel = record.hideLabel,
                DisplayName = string.IsNullOrEmpty(record.displayName) ? record.id : record.displayName
            };
    }

    public partial class BaseNodeProcessor
    {
        internal object AssemblySource { get; set; }
        internal bool PortsBound { get; private set; }
        internal bool InvalidPorts { get; private set; }

        // 声明已构建完成后再对照快照。保留孤立端口在原列表中的位置。
        internal void BindPorts(BaseGraphProcessor graph, HashSet<(long, string)> linked)
        {
            var saved = Record.ports ?? new List<GraphPort>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var missing = IsReadOnly || Definition == null && saved.Any(p => p?.origin == PortOrigin.Static || p?.origin == PortOrigin.Dynamic);
            if (missing && !string.IsNullOrEmpty(Record.title)) Title = Record.title + " · " + Record.TypeKey;
            var current = Ports.Values.Select(GraphPort.Capture).ToList();
            var types = !missing && AllowsInstancePorts ? PortConverterRegistry.For(graph) : null;
            for (int index = 0; index < saved.Count; index++)
            {
                var item = saved[index];
                if (item == null || !item.Valid || !ids.Add(item.id)) { InvalidPorts = true; continue; }
                if (Ports.ContainsKey(item.id)) continue;
                if (!missing && item.origin == PortOrigin.Static && linked?.Contains((ID, item.id)) != true) continue;
                // 声明式节点和子图各自校验接口，通用恢复只接受已注册的手工实例端口。
                var type = item.origin == PortOrigin.Instance ? types?.ResolveInstanceType(item.typeKey) : null;
                if (type != null && (item.kind == PortKind.Execution) == (type == typeof(ExecutionSignal)))
                    AttachPort(PortProcessor.Instance(item.id, item.direction, item.capacity, type, item.displayName, item.description, item.hideLabel));
                else
                    AttachPort(PortProcessor.Placeholder(item, missing ? PortStatus.Unresolved : PortStatus.Orphaned));
                current.Insert(Math.Min(index, current.Count), item);
            }
            PortsBound = true;
            if (!InvalidPorts && !IsReadOnly)
            {
                Record.ports = current;
                if (!missing) Record.title = Title;
                RestorePortOrder();
            }
        }

        internal bool AllowsInstancePorts => !IsReadOnly && Definition == null && !(this is ISubGraphCall);

        // 端口快照顺序同时约束两侧列表。通配端口保存声明类型，连线使用实际推导类型。
        internal bool HasConsistentPorts(BaseGraphProcessor graph)
        {
            var items = Record.ports;
            if (InvalidPorts || items == null || items.Count != m_Ports.Count || items.Count != m_InPorts.Count + m_OutPorts.Count) return false;
            int input = 0, output = 0;
            if (!UniquePortIds(items)) return false;
            foreach (var item in items)
            {
                if (!item.Valid || !m_Ports.TryGetValue(item.id, out var port) || port == null || port.Owner != this ||
                    port.Name != item.id || port.IsPlaceholder || port.Direction != item.direction || port.Capacity != item.capacity ||
                    port.Origin != item.origin || port.TypeKey != item.typeKey || port.IsExecution != (item.kind == PortKind.Execution) ||
                    item.origin == PortOrigin.Instance && (!AllowsInstancePorts || !port.RegisteredFor(graph)) ||
                    port.Capacity == BasePort.Capacity.Single && port.Connections.Count > 1) return false;
                if (item.direction.IsInput())
                {
                    if (input >= m_InPorts.Count || m_InPorts[input++] != port) return false;
                }
                else if (output >= m_OutPorts.Count || m_OutPorts[output++] != port) return false;
            }
            return true;
        }

        // 常见小节点直接比较。大量动态端口按线程复用集合，退出前清空 ID 引用。
        [ThreadStatic] private static HashSet<string> portIds;
        private static bool UniquePortIds(List<GraphPort> items)
        {
            if (items.Count <= 8)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i] == null) return false;
                    for (int j = 0; j < i; j++)
                        if (items[i].id == items[j].id) return false;
                }
                return true;
            }
            var ids = portIds ??= new HashSet<string>(StringComparer.Ordinal);
            try
            {
                foreach (var item in items)
                    if (item == null || !ids.Add(item.id)) return false;
                return true;
            }
            finally
            {
                // 避免一次超大图校验让工作线程长期持有大数组。
                if (ids.Count > 1024) portIds = null;
                else ids.Clear();
            }
        }

        internal void RestorePortOrder()
        {
            m_InPorts.Clear();
            m_OutPorts.Clear();
            foreach (var item in Record.ports)
                if (Ports.TryGetValue(item.id, out var port))
                    (port.Direction.IsInput() ? m_InPorts : m_OutPorts).Add(port);
        }

        internal void CapturePorts()
        {
            if (InvalidPorts || IsReadOnly) return;
            foreach (var port in m_Ports.Values)
                if (port.IsPlaceholder && port.Status == PortStatus.Unresolved) return;
            Record.title = Title;
            for (int i = 0; i < Record.ports.Count; i++)
            {
                var item = Record.ports[i];
                if (item == null || !Ports.TryGetValue(item.id, out var port) || port.IsPlaceholder) continue;
                var snapshot = GraphPort.Capture(port, item);
                if (!ReferenceEquals(snapshot, item)) Record.ports[i] = snapshot;
            }
        }
    }
}
