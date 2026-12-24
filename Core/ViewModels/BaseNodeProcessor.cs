#region 注 释

/***
 *
 *  Title:
 *
 *  Description:
 *
 *  Date:
 *  Version:
 *  Writer: 半只龙虾人
 *  Github: https://github.com/haloman9527
 *  Blog: https://www.haloman.net/
 *
 */

#endregion

using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    [ViewModel(typeof(GraphNodeData))]
    public partial class BaseNodeProcessor : ViewModel, IGraphElementProcessor, IGraphElementProcessor_Scope
    {
        protected override void DispatchNotification(System.Action action) => GraphEditSession.Publish(Owner, action);

        public GraphNode Record { get; }

        private readonly GraphNodeData m_Data;
        private readonly Type m_DataType;
        private string m_Title;
        private string m_Tooltip;
        private InternalColor m_TitleColor;

        private readonly List<PortProcessor> m_InPorts;
        private readonly List<PortProcessor> m_OutPorts;
        private readonly Dictionary<string, PortProcessor> m_Ports;

        private BaseGraphProcessor m_Owner;
        private int m_Index;
        
        public GraphNodeRegistry.Definition Definition { get; private set; }
        public IBlueprintHeader Header => Definition?.Presentation ?? this as IBlueprintHeader;

        protected BaseNodeProcessor(GraphNode record, GraphNodeRegistry.Definition definition) : this(record)
        {
            ApplyDefinition(definition);
        }

        internal void ApplyDefinition(GraphNodeRegistry.Definition definition)
        {
            if (definition?.Presentation == null || ReferenceEquals(Definition, definition)) return;
            if (Definition != null || definition.ModelType != ModelType)
                throw new InvalidOperationException($"节点 {ModelType.Name} 与当前图的定义不一致。");
            foreach (var port in definition.Ports)
                if (m_Ports.ContainsKey(port.Id)) throw new InvalidOperationException($"{ModelType.Name} 重复创建端口 {port.Id}。");
            Definition = definition;
            var display = definition.Presentation;
            m_Title = display.Title;
            m_Tooltip = display.Tooltip;
            m_TitleColor = display.Color;
            BuildPorts(definition);
        }

        public bool IsReadOnly => Model is MissingGraphNode;

        internal void RequireEditable(BaseGraphProcessor restoring = null)
        {
            if (Owner == null) GraphEditSession.RequireRecordAvailable(Record, restoring);
            else if (GraphEditSession.Find(Owner.Model) == null)
            {
                GraphEditSession.RequireOwner(Owner, Record);
                GraphEditSession.RequireOwner(Owner, Model);
            }
            if (IsReadOnly) throw new InvalidOperationException($"节点 #{ID} 身份异常，请恢复脚本或声明并重新加载。");
        }

        public BaseNodeProcessor(GraphNode record) : this(record, false) { }

        internal BaseNodeProcessor(GraphNode record, bool readOnly)
        {
            Record = record ?? throw new ArgumentNullException(nameof(record));
            m_Data = readOnly || record.data == null ? new MissingGraphNode() : record.data;
            m_DataType = m_Data.GetType();
            
            m_InPorts = new List<PortProcessor>();
            m_OutPorts = new List<PortProcessor>();
            m_Ports = new Dictionary<string, PortProcessor>();

            m_Title = m_DataType.Name;
            m_Tooltip = string.Empty;
        }
        
        // 注册参数变更后允许节点更新标题等派生显示信息。
        public virtual void OnParameterChanged(string name) { }

        public virtual void SetParameter(GraphNodeRegistry.Parameter parameter, object value) => WriteParameter(parameter, value, false);

        internal void ApplyParameter(GraphNodeRegistry.Parameter parameter, object value, bool restoring)
        {
            if (restoring) WriteParameter(parameter, value, true);
            else SetParameter(parameter, value);
        }

        private void WriteParameter(GraphNodeRegistry.Parameter parameter, object value, bool restoring)
        {
            GraphEditSession.RequireWrite(Owner);
            RequireEditable();
            if (restoring) parameter.Restore(Model, value);
            else parameter.Set(Model, value);
            RefreshConditions();
            if (parameter.MemberName != null) OnPropertyChanged(parameter.MemberName);
            OnParameterChanged(parameter.Name);
        }

        public event Action<PortProcessor> onPortAdded;
        public event Action<PortProcessor> onPortRemoved;
        public event Action<int, int> onIndexChanged;

        public GraphNodeData Model
        {
            get { return m_Data; }
        }

        public Type ModelType
        {
            get { return m_DataType; }
        }

        object IGraphElementProcessor.Model
        {
            get { return m_Data; }
        }
        
        /// <summary> 唯一标识 </summary>
        public long ID
        {
            get { return Record.id; }
        }

        public virtual InternalVector2Int Position
        {
            get => Record.position;
            set
            {
                if (Record.position == value) return;
                RequireEditable();
                GraphEditSession.RequireWrite(Owner);
                SetFieldValue(ref Record.position, value, nameof(GraphNode.position));
            }
        }

        public virtual string Title
        {
            get => m_Title;
            set => SetFieldValue(ref m_Title, value, ConstValues.NODE_TITLE_NAME);
        }

        public virtual InternalColor TitleColor
        {
            get => m_TitleColor;
            set => SetFieldValue(ref m_TitleColor, value, ConstValues.NODE_TITLE_COLOR_NAME);
        }

        public virtual string Tooltip
        {
            get => m_Tooltip;
            set => SetFieldValue(ref m_Tooltip, value, ConstValues.NODE_TOOLTIP_NAME);
        }

        public IReadOnlyList<PortProcessor> InPorts
        {
            get { return m_InPorts; }
        }

        public IReadOnlyList<PortProcessor> OutPorts
        {
            get { return m_OutPorts; }
        }

        internal Dictionary<string, PortProcessor>.ValueCollection PortValues => m_Ports.Values;

        public IReadOnlyDictionary<string, PortProcessor> Ports
        {
            get { return m_Ports; }
        }

        public BaseGraphProcessor Owner
        {
            get => m_Owner;
            internal set { m_Owner = value; IsDetached = value == null; }
        }

        // 从未入图的独立样例仍可预览，已移除的节点必须等到重新入图。
        public bool IsDetached { get; private set; }

        public int Index
        {
            get
            {
                // 批量操作结束时才刷新索引缓存，回调内按实际记录位置读取。
                if (Owner?.InLifecycle == true && ((uint)m_Index >= (uint)Owner.Model.nodes.Count ||
                    !ReferenceEquals(Owner.Model.nodes[m_Index], Record))) return Owner.Model.nodes.IndexOf(Record);
                return m_Index;
            }
            set
            {
                if (Owner?.InLifecycle == true) throw new InvalidOperationException("生命周期回调中禁止改写节点索引。");
                if (m_Index == value)
                    return;

                var oldIndex = m_Index;
                m_Index = value;
                if (onIndexChanged != null) NotifyIndexChanged(oldIndex, value);
            }
        }

        private void NotifyIndexChanged(int oldIndex, int newIndex)
        {
            foreach (Action<int, int> callback in onIndexChanged.GetInvocationList())
                GraphEditSession.Publish(Owner, () => callback(oldIndex, newIndex));
        }

        internal void Enable()
        {
            foreach (var port in m_Ports.Values)
            {
                if (port.m_Connections.Count > 1)
                    port.Trim();
            }

            using (new BaseGraphProcessor.LifecycleScope(Owner)) OnEnabled();
        }

        internal void Disable()
        {
            using (new BaseGraphProcessor.LifecycleScope(Owner)) OnDisabled();
        }

        #region API

        public PortProcessor GetPort(string portName)
        {
            return m_Ports.GetValueOrDefault(portName);
        }

        public IEnumerable<BaseNodeProcessor> GetPortConnections(string portName)
        {
            var port = GetPort(portName);
            if (port == null)
            {
                yield break;
            }

            foreach (var connection in port.Connections)
            {
                if (!connection.IsActive) continue;
                yield return port.Direction.IsInput() ? connection.FromNode : connection.ToNode;
            }
        }

        public PortProcessor AddPort(BasePort port)
        {
            var portVM = ViewModelFactory.ProduceViewModel(port) as PortProcessor;
            AddPort(portVM);
            return portVM;
        }

        public void AddPort(PortProcessor port)
        {
            if (port == null) throw new ArgumentNullException(nameof(port));
            RequireEditable();
            GraphEditSession.RequireAvailable(port);
            if (port.Owner != null || port.IsPlaceholder || port.Origin != PortOrigin.Instance)
                throw new InvalidOperationException("只能添加未挂载的实例端口。");
            if (Owner != null && (!AllowsInstancePorts || GraphEditSession.Find(Owner.Model) != null))
                throw new InvalidOperationException("当前节点不允许直接添加端口，实例端口请通过编辑会话添加。");
            AttachPort(port);
        }

        internal void AttachPort(PortProcessor port, int index = -1)
        {
            GraphEditSession.RequireWrite(Owner);
            if (IsReadOnly && port.Status != PortStatus.Unresolved) RequireEditable();
            GraphEditSession.RequireAvailable(port, Owner);
            if (port.Owner != null || port.Connections.Count != 0 || m_Ports.ContainsKey(port.Name))
                throw new InvalidOperationException("端口已挂载、仍有关联连线或标识重复。");
            if (string.IsNullOrWhiteSpace(port.Name) || (uint)port.Direction > (uint)BasePort.Direction.Bottom ||
                (uint)port.Capacity > (uint)BasePort.Capacity.Multi || index < -1 || index >= 0 && index > Record.ports.Count)
                throw new ArgumentException("端口标识、方向、容量或插入位置无效。");
            if (Owner != null && !port.IsPlaceholder && port.Origin == PortOrigin.Instance &&
                (!AllowsInstancePorts || !port.RegisteredFor(Owner)))
                throw new InvalidOperationException("当前节点不允许该实例端口，或端口类型未注册。");
            if (!PortsBound && GetType() != typeof(BaseNodeProcessor) && port.Origin == PortOrigin.Instance && !port.IsPlaceholder)
                port.MarkManaged();
            m_Ports.Add(port.Name, port);
            (port.Direction.IsInput() ? m_InPorts : m_OutPorts).Add(port);
            port.Owner = this;
            GraphEditSession.TrackPort(port, Owner, true);
            if (PortsBound && !IsReadOnly)
            {
                var item = port.SavedPort ?? GraphPort.Capture(port);
                if (index < 0) Record.ports.Add(item);
                else { Record.ports.Insert(index, item); RestorePortOrder(); }
            }
            port.RefreshCondition();
            if (Owner?.ActiveChanges != null) Owner.ActiveChanges.Full = true;
            GraphEditSession.Publish(Owner, onPortAdded, port);
        }

        public void RemovePort(string portName)
        {
            if (!m_Ports.TryGetValue(portName, out var port))
                return;

            RemovePort(port);
        }

        public void RemovePort(PortProcessor port)
        {
            RequireEditable();
            if (port == null || port.Owner != this || GetPort(port.Name) != port) return;
            if (Owner != null && GraphEditSession.Find(Owner.Model) != null)
                throw new InvalidOperationException("请通过编辑会话移除端口。");
            if (port.IsPlaceholder || PortsBound && port.Origin != PortOrigin.Instance)
                throw new InvalidOperationException("固定端口由声明或处理器管理，动态端口和异常端口请使用对应编辑命令。");
            DetachPort(port);
        }

        internal void DetachPort(PortProcessor port)
        {
            GraphEditSession.RequireWrite(Owner);
            RequireEditable();
            if (port.Owner != this || GetPort(port.Name) != port) throw new InvalidOperationException("端口已失效或不属于当前节点。");
            if (Owner != null)
            {
                foreach (var pending in Owner.QuarantinedConnections)
                    if (pending.FromPort == port || pending.ToPort == port)
                        throw new InvalidOperationException("请先修复此端口的异常连线。");
                Owner.Disconnect(port);
            }
            m_Ports.Remove(port.Name);
            if (PortsBound) Record.ports.RemoveAll(p => p?.id == port.Name);
            (port.Direction.IsInput() ? m_InPorts : m_OutPorts).Remove(port);
            GraphEditSession.TrackPort(port, Owner, false);
            port.Owner = null;
            if (Owner?.ActiveChanges != null) Owner.ActiveChanges.Full = true;
            GraphEditSession.Publish(Owner, onPortRemoved, port);
        }

        #endregion

        #region Overrides

        protected virtual void OnEnabled()
        {
        }

        protected virtual void OnDisabled()
        {
        }

        #endregion
    }
}
