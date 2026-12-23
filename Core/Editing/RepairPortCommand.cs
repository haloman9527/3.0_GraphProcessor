using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    public partial class BaseGraphProcessor
    {
        // 异常连线只用于展示，不挂入端口的运行时连接集合，也不触发生命周期回调。
        private readonly List<BaseConnectionProcessor> quarantined = new List<BaseConnectionProcessor>();
        private readonly List<PortProcessor> detachedPorts = new List<PortProcessor>();
        public IReadOnlyList<BaseConnectionProcessor> QuarantinedConnections => quarantined;

        private void QuarantineConnection(GraphConnection model, PortProcessor from, PortProcessor to, string reason)
        {
            var edge = new BaseConnectionProcessor(model);
            edge.Quarantine(from, to, reason);
            quarantined.Add(edge);
        }

        internal void MarkPort(PortProcessor port, bool restore)
        {
            if (restore) detachedPorts.Add(port);
            else detachedPorts.Remove(port);
        }

        internal void SetQuarantine(BaseConnectionProcessor edge, int index, bool restore)
        {
            if (restore)
            {
                GraphEditSession.RequireAvailable(edge.Model, this);
                GraphEditSession.Find(Model)?.TrackElement(edge.Model, true);
                Model.connections.Insert(index, edge.Model);
                connectionIds.Add(edge.ID);
                int slot = 0;
                for (int i = 0; i < index; i++)
                    if (slot < quarantined.Count && quarantined[slot].Model == Model.connections[i]) slot++;
                quarantined.Insert(slot, edge);
                m_GraphEvents.Publish(new AddConnectionEventArgs(edge));
            }
            else
            {
                GraphEditSession.Find(Model)?.TrackElement(edge.Model, false);
                quarantined.Remove(edge);
                Model.connections.RemoveAt(index);
                connectionIds.Remove(edge.ID);
                m_GraphEvents.Publish(new RemoveConnectionEventArgs(edge));
            }
        }

        internal void ActivateRepair(BaseConnectionProcessor link, int raw, PortProcessor from, PortProcessor to)
        {
            // 分支顺序来自原始记录。多条异常连线可以按任意次序修复。
            int slot = 0, output = 0, input = 0;
            for (int i = 0; i < raw; i++)
            {
                var item = Model.connections[i];
                if (slot >= Connections.Count || Connections[slot].Model != item) continue;
                if (Connections[slot].FromPort == from) output++;
                if (Connections[slot].ToPort == to) input++;
                slot++;
            }
            RestoreConnection(link, slot, raw, output, input);
        }
    }

    // 支持单条连线或整个端口，先检查全部受影响连线，禁止隐式挤掉其他连接。
    public sealed class RepairPortCommand : GraphCommand
    {
        private readonly PortProcessor port, replacement;
        private readonly BaseConnectionProcessor selected;
        private bool Matches(BaseConnectionProcessor edge) => (selected == null || edge == selected) && (edge.FromPort == port || edge.ToPort == port);
        private readonly BaseNodeProcessor node;
        private readonly List<(BaseConnectionProcessor pending, BaseConnectionProcessor active, int index)> changes = new List<(BaseConnectionProcessor, BaseConnectionProcessor, int)>();
        private int position;
        private bool removed;
        public override BaseGraphProcessor Target { get; }
        public override string Description => replacement == null ? "断开异常连线" : "重新映射端口";

        public RepairPortCommand(PortProcessor port, PortProcessor replacement = null, BaseConnectionProcessor connection = null)
        {
            this.port = port ?? throw new ArgumentNullException(nameof(port));
            this.replacement = replacement;
            selected = connection;
            node = port.Owner;
            Target = node?.Owner;
        }

        public bool CanApply(out string reason)
        {
            reason = "端口已失效或节点声明缺失。";
            if (Target == null || node.Owner != Target || node.GetPort(port.Name) != port || port.Status == PortStatus.Unresolved) return false;
            if (replacement != null && (replacement == port && selected == null || node.GetPort(replacement.Name) != replacement ||
                !replacement.IsActive || replacement.Direction.IsInput() != port.Direction.IsInput())) return false;
            var peers = new HashSet<PortProcessor>();
            foreach (var link in Target.QuarantinedConnections)
            {
                if (!Matches(link)) continue;
                var peer = link.FromPort == port ? link.ToPort : link.FromPort;
                if (peer.Status == PortStatus.Unresolved) { reason = "请先恢复对端节点声明。"; return false; }
                reason = "目标端口已有连接或多条连线发生冲突。";
                if (!peers.Add(peer) && replacement != null) return false;
                if (replacement == null) continue;
                if (replacement.Capacity == BasePort.Capacity.Single && (peers.Count > 1 || replacement.Connections.Count > 0) ||
                    peer.Capacity == BasePort.Capacity.Single && peer.Connections.Count > 0 ||
                    peer.Connections.Any(e => e.FromPort == replacement || e.ToPort == replacement)) return false;
                if (!Target.CanConnect(link.FromPort == port ? replacement : peer, link.ToPort == port ? replacement : peer, out reason)) return false;
            }
            if (peers.Count == 0 && (selected != null || !port.IsPlaceholder || replacement != null)) return false;
            if (replacement?.IsWildcard == true && peers.Select(p => p.PortType).Distinct().Count() > 1)
            {
                reason = "通配端口不能同时绑定不同类型。";
                return false;
            }
            reason = null;
            return true;
        }

        internal override CommandResult ExecuteCore()
        {
            if (!CanApply(out var reason)) return GraphCommandResults.Failure(reason ?? "没有可修复的异常连线。");
            changes.Clear();
            removed = false;
            try
            {
                foreach (var link in Target.QuarantinedConnections.Where(Matches).ToArray())
                {
                    int index = Target.Model.connections.IndexOf(link.Model);
                    if (index < 0) throw new InvalidOperationException("连线记录已失效。");
                    var active = replacement == null ? null : link.Model.CreateProcessor();
                    Target.SetQuarantine(link, index, false);
                    changes.Add((link, active, index));
                    if (active == null) continue;
                    if (link.FromPort == port) link.Model.fromPort = replacement.Name;
                    else link.Model.toPort = replacement.Name;
                    Target.ActivateRepair(active, index, link.FromPort == port ? replacement : link.FromPort,
                        link.ToPort == port ? replacement : link.ToPort);
                }
                if (port.IsPlaceholder && !Target.QuarantinedConnections.Any(e => e.FromPort == port || e.ToPort == port))
                {
                    position = node.Record.ports.FindIndex(p => p.id == port.Name);
                    Target.MarkPort(port, false);
                    node.DetachPort(port);
                    removed = true;
                }
                return CommandResult.Success();
            }
            catch (Exception ex)
            {
                UndoCore();
                return GraphCommandResults.Failure(ex.GetBaseException().Message);
            }
        }

        internal override CommandResult UndoCore()
        {
            if (removed)
            {
                node.AttachPort(port, position);
                Target.MarkPort(port, true);
                removed = false;
            }
            for (int i = changes.Count - 1; i >= 0; i--)
            {
                var (link, active, index) = changes[i];
                if (active?.Owner == Target) Target.Disconnect(active);
                link.Model.fromPort = link.FromPort.Name;
                link.Model.toPort = link.ToPort.Name;
                Target.SetQuarantine(link, index, true);
            }
            changes.Clear();
            return CommandResult.Success();
        }
    }
}
