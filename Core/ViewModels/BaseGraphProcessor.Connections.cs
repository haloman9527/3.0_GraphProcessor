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
        private GraphConnectionIds connectionIds;

        private void RequireDetachedConnection(GraphConnection record)
        {
            GraphEditSession.RequireAvailable(record, this);
            if (!ValidConnectionData(record) || record.id <= 0 || connectionIds.Contains(record.id))
                throw new InvalidOperationException("连线身份无效或业务数据不匹配。");
        }

        internal long AllocateConnectionId() => connectionIds.Allocate();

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
            var candidates = new List<(GraphConnection data, PortProcessor from, PortProcessor to)>();
            connectionIds = new GraphConnectionIds();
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
                if (!connectionIds.Add(edge.id) || !ValidConnectionData(edge))
                {
                    ReportConnectionIssue($"[InvalidConnection] 连线 #{edge.id} 身份重复、无效或业务数据缺失。", edge);
                    continue;
                }
                var key = (edge.fromNode, edge.fromPort, edge.toNode, edge.toPort);
                if (string.IsNullOrWhiteSpace(edge.fromPort) || string.IsNullOrWhiteSpace(edge.toPort) ||
                    !m_Nodes.TryGetValue(edge.fromNode, out var source) || !m_Nodes.TryGetValue(edge.toNode, out var target))
                {
                    ReportConnectionIssue($"[MissingConnection] 连线端点缺失 {key}", edge);
                    continue;
                }
                var from = ResolveEndpoint(source, edge.fromPort, BasePort.Direction.Right);
                var to = ResolveEndpoint(target, edge.toPort, BasePort.Direction.Left);
                if (!from.Direction.IsOutput() || !to.Direction.IsInput())
                {
                    ReportConnectionIssue($"[InvalidConnection] 连线方向错误 {key}", edge);
                    continue;
                }
                if (!keys.Add(key))
                {
                    QuarantineConnection(edge, from, to, $"[DuplicateConnection] 重复连线 #{edge.id} {key}");
                    continue;
                }
                if (from.IsPlaceholder || to.IsPlaceholder)
                {
                    QuarantineConnection(edge, from, to, $"[MissingConnection] 连线 #{edge.id} 端口缺失 {key}");
                    continue;
                }
                if (!TryValidateConnection(from, to, out var error))
                {
                    QuarantineConnection(edge, from, to, $"[InvalidConnection] {key} {error}");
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
                    QuarantineConnection(edge, from, to, $"[CapacityConflict] 单连接端口冲突 {edge.fromNode}:{edge.fromPort} → {edge.toNode}:{edge.toPort}");
                    continue;
                }
                if (!TryValidateConnection(from, to, out var reason))
                {
                    QuarantineConnection(edge, from, to, $"[InvalidConnection] {edge.fromNode} → {edge.toNode} {reason}");
                    continue;
                }
                from.Infer(to.PortType);
                to.Infer(from.PortType);
                var connection = edge.CreateProcessor();
                connection.Owner = this;
                from.m_Connections.Add(connection);
                to.m_Connections.Add(connection);
                m_Connections.Add(connection);
            }
            // 两轮校验产生的隔离连线仍按原记录排列，保证撤销和菜单顺序稳定。
            if (quarantined.Count > 1)
            {
                var pending = new Dictionary<GraphConnection, BaseConnectionProcessor>();
                foreach (var link in quarantined) pending.Add(link.Model, link);
                quarantined.Clear();
                foreach (var item in Model.connections)
                    if (item != null && pending.TryGetValue(item, out var link) && pending.Remove(item)) quarantined.Add(link);
            }
        }

        private PortProcessor ResolveEndpoint(BaseNodeProcessor node, string id, BasePort.Direction direction)
        {
            if (node.Ports.TryGetValue(id, out var existing)) return existing;
            // 连线只能证明方向和标识。禁止将未知类型当作可连接的通配端口。
            var record = new GraphPort { id = id, displayName = id, typeKey = "Unknown", direction = direction,
                capacity = BasePort.Capacity.Multi, origin = PortOrigin.Instance, description = "缺少端口记录，类型未知" };
            var port = PortProcessor.Placeholder(record, node.IsReadOnly ? PortStatus.Unresolved : PortStatus.Orphaned);
            node.AttachPort(port);
            detachedPorts.Add(port);
            return port;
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
            GraphEditSession.RequireWrite(this);
            RequireDetachedConnection(edge.Model);
            var from = Nodes[edge.FromNodeID].Ports[edge.FromPortName];
            var to = Nodes[edge.ToNodeID].Ports[edge.ToPortName];
            if (edge.Owner != null || from.Capacity == BasePort.Capacity.Single && from.Connections.Count != 0 ||
                to.Capacity == BasePort.Capacity.Single && to.Connections.Count != 0)
                throw new InvalidOperationException("端口已被占用，无法恢复原连线。");
            if (!TryValidateConnection(from, to, out var reason)) throw new InvalidOperationException(reason);
            if ((uint)index > m_Connections.Count || (uint)modelIndex > Model.connections.Count ||
                (uint)fromIndex > from.m_Connections.Count || (uint)toIndex > to.m_Connections.Count)
                throw new InvalidOperationException("原连线位置已失效。");
            EnableConnection(edge, from, to);
            connectionIds.Add(edge.ID);
            m_Connections.Insert(index, edge);
            Model.connections.Insert(modelIndex, edge.Model);
            from.InsertConnection(edge, fromIndex);
            to.InsertConnection(edge, toIndex);
            ActiveChanges?.Edge(edge, true, from.IsExecution);
            m_GraphEvents.Publish(new AddConnectionEventArgs(edge));
        }

        private void EnableConnection(BaseConnectionProcessor edge, PortProcessor from, PortProcessor to)
        {
            from.Infer(to.PortType);
            to.Infer(from.PortType);
            edge.Owner = this;
            try { edge.Enable(); }
            catch
            {
                edge.Owner = null;
                from.ResetInference();
                to.ResetInference();
                throw;
            }
            GraphEditSession.Find(Model)?.TrackElement(edge.Model, true);
        }

        internal int ConnectionIndex(BaseConnectionProcessor edge) => m_Connections.IndexOf(edge);

        public void Disconnect(BaseConnectionProcessor connection) => DisconnectAt(connection, -1, -1);

        internal void DisconnectAt(BaseConnectionProcessor connection, int index, int raw)
        {
            GraphEditSession.RequireWrite(this);
            if (connection == null || connection.Owner != this)
                return;

            GraphEditSession.RequireOwner(this, connection.Model);
            if (index >= 0 && (m_Connections[index] != connection || raw < 0 || Model.connections[raw] != connection.Model))
                throw new InvalidOperationException("连线索引和工作模型不一致。");
            if (connection.FromNode.Ports.TryGetValue(connection.FromPortName, out PortProcessor fromPort))
            {
                fromPort.DisconnectTo(connection);
            }

            if (connection.ToNode.Ports.TryGetValue(connection.ToPortName, out PortProcessor toPort))
            {
                toPort.DisconnectTo(connection);
            }

            connectionIds.Remove(connection.ID);
            if (index >= 0) m_Connections.RemoveAt(index);
            else m_Connections.Remove(connection);
            fromPort?.ResetInference();
            toPort?.ResetInference();
            if (index >= 0) Model.connections.RemoveAt(raw);
            else Model.connections.Remove(connection.Model);
            ActiveChanges?.Edge(connection, false, fromPort?.IsExecution == true);
            connection.Owner = null;
            GraphEditSession.Find(Model)?.TrackElement(connection.Model, false);
            m_GraphEvents.Publish(new RemoveConnectionEventArgs(connection));
        }

        public void Disconnect(BaseNodeProcessor node)
        {
            GraphEditSession.RequireWrite(this);
            if (node == null || node.Owner != this)
                return;

            foreach (var port in node.PortValues)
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

        private void InternalConnect(PortProcessor fromPort, PortProcessor toPort, BaseConnectionProcessor connection)
        {
            if (connection == null)
                throw new ArgumentNullException(nameof(connection));

            RequireDetachedConnection(connection.Model);
            if (connection.Owner != null) throw new InvalidOperationException("连接已经属于另一张图或已挂载。");
            if (!CanConnect(fromPort, toPort, out var error))
                throw new InvalidOperationException(error);

            if (fromPort.Capacity == BasePort.Capacity.Single)
                Disconnect(fromPort);
            if (toPort.Capacity == BasePort.Capacity.Single)
                Disconnect(toPort);

            EnableConnection(connection, fromPort, toPort);
            m_Connections.Add(connection);
            connectionIds.Add(connection.ID);
            Model.connections.Add(connection.Model);

            fromPort.ConnectTo(connection);
            toPort.ConnectTo(connection);

            ActiveChanges?.Edge(connection, true, connection.FromPort.IsExecution);
            m_GraphEvents.Publish(new AddConnectionEventArgs(connection));
        }

        public virtual BaseConnectionProcessor NewConnection(PortProcessor from, PortProcessor to)
        {
            var connection = new GraphConnection()
            {
                id = AllocateConnectionId(),
                data = CreateConnectionData(), typeKey = ConnectionKey, schemaVersion = ConnectionVersion,
                fromNode = from.Owner.ID,
                fromPort = from.Name,
                toNode = to.Owner.ID,
                toPort = to.Name
            };
            return connection.CreateProcessor();
        }

        public bool CanConnect(PortProcessor fromPort, PortProcessor toPort, out string error)
        {
            if (!IsActivePort(fromPort) || !IsActivePort(toPort))
            {
                error = "Ports must belong to this graph";
                return false;
            }

            var blocked = !fromPort.IsActive ? fromPort : !toPort.IsActive ? toPort : null;
            if (blocked != null)
            {
                error = blocked.ConditionError ?? "条件端口已停用。";
                return false;
            }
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

            var match = PortCompatibility(fromPort, toPort);
            if (!match.CanConnect)
            {
                error = match.Reason ?? $"Incompatible port types {fromPort.PortType?.Name ?? "Any"}->{toPort.PortType?.Name ?? "Any"}";
                return false;
            }

            error = null;
            return true;
        }

        public static PortTypeCompatibility PortCompatibility(PortProcessor from, PortProcessor to)
        {
            if (from == null || to == null || from.IsPlaceholder || to.IsPlaceholder || !from.Direction.IsOutput() || !to.Direction.IsInput() || from.IsExecution != to.IsExecution)
                return PortTypeCompatibility.Invalid;
            if (from.IsWildcard || to.IsWildcard)
            {
                if (from.IsWildcard && to.IsWildcard) return PortTypeCompatibility.Invalid;
                var variable = from.IsWildcard ? from : to;
                var type = from.IsWildcard ? to.PortType : from.PortType;
                return type != typeof(object) && !typeof(BaseNodeProcessor).IsAssignableFrom(type) &&
                    (variable.PortType == typeof(object) || variable.PortType == type) ? PortTypeCompatibility.Direct : PortTypeCompatibility.Invalid;
            }
            // 行为树等结构端口指定的是对端处理器约束，数据端口则指定传递的值类型。
            if (typeof(BaseNodeProcessor).IsAssignableFrom(from.PortType) &&
                typeof(BaseNodeProcessor).IsAssignableFrom(to.PortType))
                return from.PortType.IsInstanceOfType(to.Owner) && to.PortType.IsInstanceOfType(from.Owner)
                    ? PortTypeCompatibility.Direct : PortTypeCompatibility.Invalid;
            if (typeof(BaseNodeProcessor).IsAssignableFrom(from.PortType) || typeof(BaseNodeProcessor).IsAssignableFrom(to.PortType))
                return to.PortType.IsAssignableFrom(from.PortType) ? PortTypeCompatibility.Direct : PortTypeCompatibility.Invalid;
            if (from.IsExecution) return to.PortType.IsAssignableFrom(from.PortType) ? PortTypeCompatibility.Direct : PortTypeCompatibility.Invalid;
            return PortConverterRegistry.For(from.Owner?.Owner ?? to.Owner?.Owner).Resolve(from.PortType, to.PortType);
        }

        #endregion
    }
}
