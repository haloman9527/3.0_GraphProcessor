using System;
using System.Linq;

namespace Atom.GraphProcessor
{
    public enum PortOrigin { Static, Dynamic, Instance, Managed }
    public enum PortKind { Data, Execution }
    public enum PortStatus { Normal, Inactive, Orphaned, Unresolved }

    // 只存结构和展示信息。业务默认值、委托、连接和条件状态均由运行时绑定。
    [Serializable]
    public sealed class GraphPort
    {
        public string id;
        public string displayName;
        public bool hideLabel;
        public string description;
        public string typeKey;
        public BasePort.Direction direction;
        public BasePort.Capacity capacity;
        public PortKind kind;
        public PortOrigin origin;

        internal GraphPort Copy() => (GraphPort)MemberwiseClone();

        // 不持久化程序集版本，也不根据外部文档中的字符串反射创建类型。
        internal static string Key(Type type)
        {
            if (type.IsArray) return Key(type.GetElementType()) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
            if (!type.IsGenericType) return type.FullName ?? type.Name;
            return type.GetGenericTypeDefinition().FullName + "<" + string.Join(",", type.GetGenericArguments().Select(Key)) + ">";
        }

        internal static GraphPort Capture(PortProcessor port) => Capture(port, null);

        // 逐项对照，未变化时沿用当前节点自己的记录，发生变化时保留旧记录供历史使用。
        internal static GraphPort Capture(PortProcessor port, GraphPort current)
        {
            string label = port.DisplayName ?? port.Template?.Label ?? port.Name;
            string tooltip = port.Description ?? string.Empty;
            string key = Key(port.Template?.ValueType ?? port.PortType);
            var portKind = port.IsExecution ? PortKind.Execution : PortKind.Data;
            if (current != null && current.id == port.Name && current.displayName == label && current.hideLabel == port.HideLabel &&
                current.description == tooltip && current.typeKey == key && current.direction == port.Direction &&
                current.capacity == port.Capacity && current.kind == portKind && current.origin == port.Origin)
                return current;
            return new GraphPort
            {
                id = port.Name, displayName = label, hideLabel = port.HideLabel, description = tooltip, typeKey = key,
                direction = port.Direction, capacity = port.Capacity, kind = portKind, origin = port.Origin
            };
        }

        internal bool Valid => !string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(typeKey) &&
            (uint)direction <= (uint)BasePort.Direction.Bottom && (uint)capacity <= (uint)BasePort.Capacity.Multi &&
            (uint)kind <= (uint)PortKind.Execution && (uint)origin <= (uint)PortOrigin.Managed &&
            (origin != PortOrigin.Dynamic || id.IndexOf(':') > 0 && Guid.TryParseExact(id.Substring(id.IndexOf(':') + 1), "N", out _));
    }
}
