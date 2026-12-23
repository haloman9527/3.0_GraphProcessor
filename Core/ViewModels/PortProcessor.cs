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
    public enum PortValueMode { None, InputDefault, OutputConstant, OutputComputed }

    [ViewModel(typeof(BasePort))]
    public partial class PortProcessor : ViewModel, IGraphElementProcessor
    {
        protected override void DispatchNotification(System.Action action) => GraphEditSession.Publish(Owner?.Owner, action);

        #region Fields

        private BasePort m_Model;
        private Type m_ModelType;
        private bool m_HideLabel;

        private BaseNodeProcessor m_Owner;

        internal List<BaseConnectionProcessor> m_Connections = new List<BaseConnectionProcessor>();

        public event Action<BaseConnectionProcessor> OnConnected;
        public event Action<BaseConnectionProcessor> onDisconnected;
        public event Action OnConnectionChanged;

        #endregion

        public PortProcessor(BasePort model)
        {
            this.m_Model = model;
            this.m_ModelType = model.GetType();
        }
        
        #region Properties

        public BasePort Model
        {
            get { return m_Model; }
        }

        object IGraphElementProcessor.Model
        {
            get { return m_Model; }
        }

        public Type ModelType
        {
            get { return m_ModelType; }
        }

        public string Name
        {
            get { return m_Model.name; }
        }

        public BasePort.Direction Direction
        {
            get { return m_Model.direction; }
        }

        public BasePort.Capacity Capacity
        {
            get { return m_Model.capacity; }
        }

        // 类型推导只影响当前端口，不能改写共享的声明类型。
        private Type inferredType;
        public Type PortType => inferredType ?? m_Model.portType ?? typeof(object);

        // 绑定只引用注册参数，实际值始终存储在节点模型上。
        public PortValueMode ValueMode { get; private set; }
        public string ParameterName { get; private set; }
        private string displayName;
        public string DisplayName
        {
            get => displayName;
            internal set => SetFieldValue(ref displayName, value, nameof(DisplayName));
        }
        public bool IsExecution => m_Model.portType == typeof(ExecutionSignal);

        public PortProcessor BindValue(PortValueMode mode, string parameter = null, string label = null)
        {
            GraphEditSession.RequireAvailable(this);
            if (Owner != null || IsExecution || ValueMode != PortValueMode.None)
                throw new InvalidOperationException("请在添加数据端口前声明一次值绑定。");
            bool input = mode == PortValueMode.InputDefault;
            if ((!input && mode != PortValueMode.OutputConstant && mode != PortValueMode.OutputComputed) ||
                input != Direction.IsInput() || (input && Capacity != BasePort.Capacity.Single))
                throw new ArgumentException("默认值需要单连接输入，常量和计算结果需要输出端口。");
            if (mode == PortValueMode.OutputComputed ? parameter != null : string.IsNullOrWhiteSpace(parameter))
                throw new ArgumentException("可编辑端口必须指定参数，计算端口不能绑定可写参数。");
            ValueMode = mode;
            ParameterName = parameter;
            DisplayName = label;
            return this;
        }

        public GraphNodeRegistry.Parameter BoundParameter => ParameterName == null ? null :
            (Owner?.Definition ?? Owner?.Owner?.NodeDefinitions?.Find(Owner.ModelType))?.Find(ParameterName);

        public bool HideLabel
        {
            get => m_HideLabel;
            set => SetFieldValue(ref m_HideLabel, value, nameof(m_HideLabel));
        }

        public IReadOnlyList<BaseConnectionProcessor> Connections
        {
            get { return m_Connections; }
        }

        public BaseNodeProcessor Owner
        {
            get { return m_Owner; }
            internal set { m_Owner = value; }
        }

        #endregion

        public PortProcessor(string name, BasePort.Direction direction, BasePort.Capacity capacity, Type type = null)
        {
            this.m_Model = new BasePort(name, direction, capacity, type);
            this.m_ModelType = m_Model.GetType();
        }

        #region API

        internal void ConnectTo(BaseConnectionProcessor connection)
        {
            m_Connections.Add(connection);

            switch (this.Direction)
            {
                case BasePort.Direction.Left:
                {
                    m_Connections.QuickSort(ConnectionProcessorHorizontalComparer.ToPortSortDefault);
                    break;
                }
                case BasePort.Direction.Right:
                {
                    m_Connections.QuickSort(ConnectionProcessorHorizontalComparer.FromPortSortDefault);
                    break;
                }
                case BasePort.Direction.Top:
                {
                    m_Connections.QuickSort(ConnectionProcessorVerticalComparer.InPortSortDefault);
                    break;
                }
                case BasePort.Direction.Bottom:
                {
                    m_Connections.QuickSort(ConnectionProcessorVerticalComparer.OutPortSortDefault);
                    break;
                }
            }

            InvalidateConditionValue();
            GraphEditSession.Publish(Owner?.Owner, OnConnected, connection);
            if (OnConnectionChanged != null)
                foreach (Action callback in OnConnectionChanged.GetInvocationList()) GraphEditSession.Publish(Owner?.Owner, callback);
        }

        internal void InsertConnection(BaseConnectionProcessor connection, int index)
        {
            m_Connections.Insert(index, connection);
            InvalidateConditionValue();
            GraphEditSession.Publish(Owner?.Owner, OnConnected, connection);
            if (OnConnectionChanged != null)
                foreach (Action callback in OnConnectionChanged.GetInvocationList()) GraphEditSession.Publish(Owner?.Owner, callback);
        }

        internal void DisconnectTo(BaseConnectionProcessor connection)
        {
            m_Connections.Remove(connection);
            InvalidateConditionValue();
            GraphEditSession.Publish(Owner?.Owner, onDisconnected, connection);
            if (OnConnectionChanged != null)
                foreach (Action callback in OnConnectionChanged.GetInvocationList()) GraphEditSession.Publish(Owner?.Owner, callback);
        }

        /// <summary>
        /// 整理
        /// </summary>
        internal bool Trim()
        {
            var removeNum = m_Connections.RemoveAll(ConnectionProcessorComparer.EmptyComparer);

            switch (Direction)
            {
                case BasePort.Direction.Left:
                    return removeNum != 0 && m_Connections.QuickSort(ConnectionProcessorHorizontalComparer.ToPortSortDefault);
                case BasePort.Direction.Right:
                    return removeNum != 0 && m_Connections.QuickSort(ConnectionProcessorHorizontalComparer.FromPortSortDefault);
                case BasePort.Direction.Top:
                    return removeNum != 0 && m_Connections.QuickSort(ConnectionProcessorVerticalComparer.InPortSortDefault);
                case BasePort.Direction.Bottom:
                    return removeNum != 0 && m_Connections.QuickSort(ConnectionProcessorVerticalComparer.OutPortSortDefault);
            }

            return removeNum != 0;
        }

        #endregion
    }
}
