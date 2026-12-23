using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Atom.GraphProcessor
{
    // 保留同 ID、同类型和同方向的端口对象，避免破坏连线与历史命令持有的引用。
    public sealed class BindSubGraphCommand : GraphCommand
    {
        private readonly SubGraphProcessor node;
        private readonly IGraphAsset parent;
        private readonly ScriptableObject before, after;
        private readonly List<GraphPort> previous, next;
        private readonly Dictionary<string, PortProcessor> oldPorts, newPorts;
        private readonly GraphEditCommand disconnect;
        private readonly PortProcessor[] removed;
        private readonly HashSet<BaseConnectionProcessor> affected;
        public override BaseGraphProcessor Target { get; }
        public override string Description => "更新子图接口";
        public int DisconnectedCount { get; }
        public bool HasChanges { get; }

        public BindSubGraphCommand(SubGraphProcessor node, ScriptableObject asset, IGraphAsset parent = null)
        {
            this.node = node;
            this.parent = parent;
            Target = node.Owner ?? throw new ArgumentException("节点未加入图。");
            before = node.Call.asset;
            after = asset;
            if (node.InvalidPorts) throw new ArgumentException("子图端口记录损坏，请先修复。");
            previous = node.Record.ports.ConvertAll(p => p.Copy());
            if (asset)
            {
                SubGraphProcessor.CheckReference(asset, parent);
                next = SubGraphProcessor.ReadInterface(((ISubGraphAsset)asset).LoadGraph());
            }
            else next = new List<GraphPort>();
            oldPorts = node.Ports.Values.ToDictionary(p => p.Name);
            newPorts = next.ToDictionary(s => s.id, s => SubGraphProcessor.Matches(s, node.GetPort(s.id)) ? node.GetPort(s.id) : SubGraphProcessor.CreatePort(s));
            removed = oldPorts.Values.Where(p => !newPorts.TryGetValue(p.Name, out var other) || other != p).ToArray();
            var links = removed.SelectMany(p => p.Connections).Distinct().ToArray();
            affected = new HashSet<BaseConnectionProcessor>(links);
            var edits = links.Select(GraphEdit.Unlink).ToArray();
            DisconnectedCount = edits.Length;
            if (edits.Length != 0) disconnect = new GraphEditCommand(Target, edits);
            HasChanges = !ReferenceEquals(before, after) || !SameInterface(previous, next) || asset && node.Title != asset.name;
        }

        private static bool SameInterface(List<GraphPort> a, List<GraphPort> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i].id != b[i].id || a[i].typeKey != b[i].typeKey || a[i].direction != b[i].direction ||
                    a[i].capacity != b[i].capacity || a[i].displayName != b[i].displayName ||
                    a[i].origin != b[i].origin || a[i].kind != b[i].kind) return false;
            return true;
        }

        internal override CommandResult ExecuteCore()
        {
            if (!GraphCommandResults.Active(Target, node) || !ReferenceEquals(node.Call.asset, before) ||
                !affected.SetEquals(removed.SelectMany(p => p.Connections)) ||
                !SameInterface(previous, node.Record.ports) || oldPorts.Any(p => node.GetPort(p.Key) != p.Value) ||
                node.Ports.Values.Any(p => p.IsPlaceholder) || Target.QuarantinedConnections.Any(e => e.FromNode == node || e.ToNode == node)) return GraphEditSession.Fail("子图节点已变化。");
            if (!ReferenceEquals(after, null))
            {
                if (!after) return GraphEditSession.Fail("子图资产已删除。");
                SubGraphProcessor.CheckReference(after, parent);
                if (!SameInterface(next, SubGraphProcessor.ReadInterface(((ISubGraphAsset)after).LoadGraph())))
                    return GraphEditSession.Fail("子图接口已变化，请重新同步。");
            }
            if (disconnect != null)
            {
                var result = disconnect.ExecuteCore();
                if (result.IsFailure) return result;
            }
            try { Apply(after, next, newPorts); }
            catch
            {
                Apply(before, previous, oldPorts);
                var rollback = disconnect?.UndoCore() ?? CommandResult.Success();
                if (rollback.IsFailure) throw new InvalidOperationException("子图接口回滚失败，原连线无法恢复。");
                throw;
            }
            return CommandResult.Success();
        }

        internal override CommandResult UndoCore()
        {
            try
            {
                Apply(before, previous, oldPorts);
                var result = disconnect?.UndoCore() ?? CommandResult.Success();
                if (result.IsSuccess) return result;
                Apply(after, next, newPorts);
                return result;
            }
            catch { Apply(after, next, newPorts); throw; }
        }

        private void Apply(ScriptableObject asset, List<GraphPort> snapshot, Dictionary<string, PortProcessor> ports)
        {
            node.Call.asset = asset;
            foreach (var port in node.Ports.Values.ToArray())
                if (!ports.TryGetValue(port.Name, out var replacement) || port != replacement) node.DetachPort(port);
            foreach (var item in snapshot)
            {
                var port = ports[item.id];
                port.DisplayName = item.displayName;
                if (node.GetPort(item.id) == null) node.AttachPort(port);
            }
            node.Record.ports = snapshot.ConvertAll(p => p.Copy());
            node.RestorePortOrder();
            node.RefreshTitle();
            node.CapturePorts();
        }
    }
}
