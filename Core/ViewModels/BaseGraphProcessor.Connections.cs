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
    public partial class BaseGraphProcessor
    {
        #region Fields

        private List<BaseConnectionProcessor> m_Connections;

        #endregion

        #region Properties

        public IReadOnlyList<BaseConnectionProcessor> Connections
        {
            get { return m_Connections; }
        }

        #endregion

        private void BeginInitConnections()
        {
            // 先收集合法候选边，再按端口容量隔离冲突。加载期间保留全部原始记录。
            m_Connections = new List<BaseConnectionProcessor>(Model.connections.Count);
            var candidates = new List<(BaseConnection data, PortProcessor from, PortProcessor to)>();
            var keys = new HashSet<(long, string, long, string)>();
            var occupied = new HashSet<PortProcessor>();
            var conflicts = new HashSet<PortProcessor>();
            void CountSingle(PortProcessor port)
            {
                if (port.Capacity == BasePort.Capacity.Single && !occupied.Add(port))
                    conflicts.Add(port);
            }

            for (int i = 0; i < Model.connections.Count; i++)
            {
                var edge = Model.connections[i];
                if (edge == null)
                {
                    ReportDiagnostic($"[MissingConnection] 第 {i + 1} 条连线为空。");
                    continue;
                }
                var key = (edge.fromNode, edge.fromPort, edge.toNode, edge.toPort);
                if (!keys.Add(key))
                {
                    ReportDiagnostic($"[DuplicateConnection] 重复连线 {key}");
                    continue;
                }
                if (string.IsNullOrEmpty(edge.fromPort) || string.IsNullOrEmpty(edge.toPort) ||
                    !m_Nodes.TryGetValue(edge.fromNode, out var source) ||
                    !m_Nodes.TryGetValue(edge.toNode, out var target) ||
                    !source.Ports.TryGetValue(edge.fromPort, out var from) ||
                    !target.Ports.TryGetValue(edge.toPort, out var to))
                {
                    ReportDiagnostic($"[MissingConnection] 连线端点缺失 {key}");
                    continue;
                }
                if (!TryValidateConnection(from, to, out var error))
                {
                    ReportDiagnostic($"[InvalidConnection] {key} {error}");
                    continue;
                }
                CountSingle(from);
                CountSingle(to);
                candidates.Add((edge, from, to));
            }
            foreach (var (edge, from, to) in candidates)
            {
                if (conflicts.Contains(from) || conflicts.Contains(to))
                {
                    ReportDiagnostic($"[CapacityConflict] 单连接端口冲突 {edge.fromNode}:{edge.fromPort} → {edge.toNode}:{edge.toPort}");
                    continue;
                }
                if (!TryValidateConnection(from, to, out var reason))
                {
                    ReportDiagnostic($"[InvalidConnection] {edge.fromNode} → {edge.toNode} {reason}");
                    continue;
                }
                from.Infer(to.PortType);
                to.Infer(from.PortType);
                var connection = (BaseConnectionProcessor)ViewModelFactory.ProduceViewModel(edge);
                connection.Owner = this;
                from.m_Connections.Add(connection);
                to.m_Connections.Add(connection);
                m_Connections.Add(connection);
            }
        }

        private void EndInitConnections()
        {
            foreach (var connection in m_Connections)
            {
                connection.Enable();
            }
        }

        #region API

        public BaseConnectionProcessor Connect(PortProcessor fromPort, PortProcessor toPort)
        {
            GraphEditSession.RequireWrite(this);
            if (!CanConnect(fromPort, toPort, out _))
                return null;

            // 直接查找存在的连接，避免 LINQ
            foreach (var conn in fromPort.Connections)
            {
                if (conn.FromPort == fromPort && conn.ToPort == toPort)
                    return conn;
            }

            var connection = NewConnection(fromPort, toPort);
            InternalConnect(fromPort, toPort, connection);
            return connection;
        }

        public void Connect(BaseConnectionProcessor connection)
        {
            GraphEditSession.RequireWrite(this);
            if (connection == null)
                return;

            if (!Nodes.TryGetValue(connection.FromNodeID, out var fromNode) ||
                !fromNode.Ports.TryGetValue(connection.FromPortName, out var fromPort) ||
                !Nodes.TryGetValue(connection.ToNodeID, out var toNode) ||
                !toNode.Ports.TryGetValue(connection.ToPortName, out var toPort))
                return;

            if (!CanConnect(fromPort, toPort, out _))
                return;
            
            // 直接查找存在的连接，避免 LINQ
            foreach (var conn in fromPort.Connections)
            {
                if (conn.ToPort == toPort)
                    return;
            }

            InternalConnect(fromPort, toPort, connection);
        }

        // 撤销时保留序列化顺序和两端的遍历顺序，包括具有分支顺序语义的图。
        internal void RestoreConnection(BaseConnectionProcessor edge, int index, int modelIndex, int fromIndex, int toIndex)
        {
            var from = Nodes[edge.FromNodeID].Ports[edge.FromPortName];
            var to = Nodes[edge.ToNodeID].Ports[edge.ToPortName];
            if (edge.Owner != null || from.Capacity == BasePort.Capacity.Single && from.Connections.Count != 0 ||
                to.Capacity == BasePort.Capacity.Single && to.Connections.Count != 0)
                throw new InvalidOperationException("端口已被占用，无法恢复原连线。");
            if (!TryValidateConnection(from, to, out var reason)) throw new InvalidOperationException(reason);
            from.Infer(to.PortType);
            to.Infer(from.PortType);
            edge.Owner = this;
            edge.Enable();
            m_Connections.Insert(index, edge);
            Model.connections.Insert(modelIndex, edge.Model);
            from.InsertConnection(edge, fromIndex);
            to.InsertConnection(edge, toIndex);
            ActiveChanges?.Edge(edge, true, from.IsExecution);
            m_GraphEvents.Publish(new AddConnectionEventArgs(edge));
        }

        internal int ConnectionIndex(BaseConnectionProcessor edge) => m_Connections.IndexOf(edge);

        public void Disconnect(BaseConnectionProcessor connection)
        {
            GraphEditSession.RequireWrite(this);
            if (connection == null || connection.Owner != this)
                return;

            if (connection.FromNode.Ports.TryGetValue(connection.FromPortName, out PortProcessor fromPort))
            {
                fromPort.DisconnectTo(connection);
            }

            if (connection.ToNode.Ports.TryGetValue(connection.ToPortName, out PortProcessor toPort))
            {
                toPort.DisconnectTo(connection);
            }

            m_Connections.Remove(connection);
            fromPort?.ResetInference();
            toPort?.ResetInference();
            Model.connections.Remove(connection.Model);
            ActiveChanges?.Edge(connection, false, fromPort?.IsExecution == true);
            connection.Owner = null;
            m_GraphEvents.Publish(new RemoveConnectionEventArgs(connection));
        }

        public void Disconnect(BaseNodeProcessor node)
        {
            GraphEditSession.RequireWrite(this);
            if (node == null || node.Owner != this)
                return;

            foreach (var port in node.Ports.Values)
                if (port.Connections.Count != 0) Disconnect(port);
        }

        public void Disconnect(PortProcessor port)
        {
            GraphEditSession.RequireWrite(this);
            if (port?.Owner?.Owner != this)
                return;

            while (port.m_Connections.Count > 0)
            {
                var connection = port.m_Connections[port.m_Connections.Count - 1];
                if (connection?.Owner != this)
                {
                    port.m_Connections.RemoveAt(port.m_Connections.Count - 1);
                    continue;
                }

                Disconnect(connection);
            }
        }

        public void RevertDisconnect(BaseConnectionProcessor connection)
        {
            GraphEditSession.RequireWrite(this);
            if (connection == null ||
                !m_Nodes.TryGetValue(connection.FromNodeID, out var fromNode) ||
                !fromNode.Ports.TryGetValue(connection.FromPortName, out var fromPort) ||
                !m_Nodes.TryGetValue(connection.ToNodeID, out var toNode) ||
                !toNode.Ports.TryGetValue(connection.ToPortName, out var toPort) ||
                !CanConnect(fromPort, toPort, out _))
                return;

            // 直接查找存在的连接，避免 LINQ
            foreach (var conn in fromPort.Connections)
            {
                if (conn.ToNodeID == connection.ToNodeID && conn.ToPortName == connection.ToPortName)
                    return;
            }

            InternalConnect(fromPort, toPort, connection);
        }

        /// <summary> 提取公共连接逻辑，消除 Connect/RevertDisconnect 代码重复 </summary>
        private void InternalConnect(PortProcessor fromPort, PortProcessor toPort, BaseConnectionProcessor connection)
        {
            if (connection == null)
                throw new ArgumentNullException(nameof(connection));

            if (connection.Owner != null) throw new InvalidOperationException("连接已经属于另一张图或已挂载。");
            if (!CanConnect(fromPort, toPort, out var error))
                throw new InvalidOperationException(error);

            if (fromPort.Capacity == BasePort.Capacity.Single)
                Disconnect(fromPort);
            if (toPort.Capacity == BasePort.Capacity.Single)
                Disconnect(toPort);

            fromPort.Infer(toPort.PortType);
            toPort.Infer(fromPort.PortType);
            connection.Owner = this;
            connection.Enable();
            m_Connections.Add(connection);
            Model.connections.Add(connection.Model);

            fromPort.ConnectTo(connection);
            toPort.ConnectTo(connection);

            ActiveChanges?.Edge(connection, true, connection.FromPort.IsExecution);
            m_GraphEvents.Publish(new AddConnectionEventArgs(connection));
        }

        public virtual BaseConnectionProcessor NewConnection(PortProcessor from, PortProcessor to)
        {
            var connection = new BaseConnection()
            {
                fromNode = from.Owner.ID,
                fromPort = from.Name,
                toNode = to.Owner.ID,
                toPort = to.Name
            };
            return ViewModelFactory.ProduceViewModel(connection) as BaseConnectionProcessor;
        }

        public bool CanConnect(PortProcessor fromPort, PortProcessor toPort, out string error)
        {
            if (!IsActivePort(fromPort) || !IsActivePort(toPort))
            {
                error = "Ports must belong to this graph";
                return false;
            }

            if (!fromPort.IsActive || !toPort.IsActive) { error = "条件端口已停用。"; return false; }
            if (!TryValidateConnection(fromPort, toPort, out error)) return false;
            return CheckGraphRules(fromPort, toPort, out error);
        }

        // 业务图可声明额外的拓扑约束。状态机和流程图默认允许回边。
        protected virtual bool CheckGraphRules(PortProcessor from, PortProcessor to, out string error)
        {
            error = null;
            return true;
        }

        private bool IsActivePort(PortProcessor port)
        {
            return port?.Owner?.Owner == this && m_Nodes.TryGetValue(port.Owner.ID, out var node) &&
                   node == port.Owner && node.Ports.TryGetValue(port.Name, out var current) && current == port;
        }

        // 节点库的临时节点还没有加入图，只检查端口自身的连接契约。
        public static bool ArePortsCompatible(PortProcessor from, PortProcessor to)
        {
            return from?.IsActive == true && to?.IsActive == true && TryValidateConnection(from, to, out _);
        }

        private static bool TryValidateConnection(PortProcessor fromPort, PortProcessor toPort, out string error)
        {
            if (fromPort == null || toPort == null)
            {
                error = "Port is null";
                return false;
            }

            if (fromPort.Owner == null || toPort.Owner == null)
            {
                error = "Port owner is null";
                return false;
            }

            if (ReferenceEquals(fromPort, toPort))
            {
                error = "Cannot connect a port to itself";
                return false;
            }

            if (fromPort.Owner == toPort.Owner && fromPort.Name == toPort.Name)
            {
                error = "Cannot connect the same node port to itself";
                return false;
            }

            if (!fromPort.Direction.IsOutput() || !toPort.Direction.IsInput())
            {
                error = $"Invalid direction pair {fromPort.Direction}->{toPort.Direction}";
                return false;
            }

            if (fromPort.IsExecution != toPort.IsExecution ||
                !ArePortTypesCompatible(fromPort, toPort))
            {
                error = $"Incompatible port types {fromPort.PortType?.Name ?? "Any"}->{toPort.PortType?.Name ?? "Any"}";
                return false;
            }

            error = null;
            return true;
        }

        private static bool ArePortTypesCompatible(PortProcessor from, PortProcessor to)
        {
            if (from.IsWildcard || to.IsWildcard)
            {
                if (from.IsWildcard && to.IsWildcard) return false;
                var variable = from.IsWildcard ? from : to;
                var type = from.IsWildcard ? to.PortType : from.PortType;
                return type != typeof(object) && !typeof(BaseNodeProcessor).IsAssignableFrom(type) &&
                    (variable.PortType == typeof(object) || variable.PortType == type);
            }
            // 行为树等结构端口指定的是对端处理器约束，数据端口则指定传递的值类型。
            if (typeof(BaseNodeProcessor).IsAssignableFrom(from.PortType) &&
                typeof(BaseNodeProcessor).IsAssignableFrom(to.PortType))
                return from.PortType.IsInstanceOfType(to.Owner) && to.PortType.IsInstanceOfType(from.Owner);

            return to.PortType.IsAssignableFrom(from.PortType);
        }

        #endregion
    }
}
