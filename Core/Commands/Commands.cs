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
using System.Linq;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    internal static class GraphCommandResults
    {
        public static bool Active(BaseGraphProcessor graph, object item) => graph != null && (item switch
        {
            BaseNodeProcessor node => graph.Nodes.TryGetValue(node.ID, out var n) && n == node,
            GroupProcessor group => graph.Groups.GroupMap.TryGetValue(group.ID, out var g) && g == group,
            StickyNoteProcessor note => graph.Notes.TryGetValue(note.ID, out var s) && s == note,
            BaseConnectionProcessor edge => edge.Owner == graph,
            _ => false
        });

        public static CommandResult Failure(string message)
        {
            return CommandResult.Failure(new CommandIssue(CommandIssueSeverity.Error, message));
        }
    }

    public class RemoveElementsCommand : GraphCommand
    {
        public override BaseGraphProcessor Target { get; }
        private readonly ICommand batch;
        private readonly IGraphElementProcessor[] items;
        internal bool HasChanges => items.Length != 0;
        public override string Description => "删除所选元素";
        public RemoveElementsCommand(BaseGraphProcessor graph, IGraphElementProcessor[] graphElements)
        {
            Target = graph;
            items = graphElements.Distinct().ToArray();
            var group = new CommandService.CombinedCommands();
            int nodes = 0, edges = 0;
            // 先移除选中的组，撤销时先恢复成员节点，再恢复整个组。
            foreach (var item in items)
            {
                switch (item)
                {
                    case GroupProcessor g:
                        group.Add(RemoveGroup(graph, g));
                        break;
                    case StickyNoteProcessor note:
                        group.Add(RemoveNote(graph, note));
                        break;
                    case BaseConnectionProcessor _:
                        edges++;
                        break;
                    case BaseNodeProcessor _:
                        nodes++;
                        break;
                }
            }
            if (nodes + edges > 0)
                group.Add(new GraphEditCommand(graph, new GraphRemoval(graph, items, nodes, edges)).Bind());
            batch = group;
        }

        private static ICommand RemoveGroup(BaseGraphProcessor graph, GroupProcessor group)
        {
            int index = -1;
            return new CommandService.ActionCommand(() =>
            {
                index = graph.Model.groups.IndexOf(group.Model);
                graph.RemoveGroup(group);
            }, () => graph.InsertGroup(group, index));
        }

        private static ICommand RemoveNote(BaseGraphProcessor graph, StickyNoteProcessor note)
        {
            int index = -1;
            return new CommandService.ActionCommand(() =>
            {
                index = graph.Model.notes.IndexOf(note.Model);
                graph.RemoveNote(note.ID);
            }, () => graph.InsertNote(note, index));
        }

        internal override CommandResult ExecuteCore()
        {
            foreach (var item in items)
                if (!GraphCommandResults.Active(Target, item)) return GraphCommandResults.Failure("删除项不属于当前图。");
            return batch.Execute();
        }
        internal override CommandResult UndoCore() => batch.Undo();
    }

    public class AddNodeCommand : GraphCommand
    {
        public override BaseGraphProcessor Target => command.Target;
        private readonly GraphEditCommand command;
        public AddNodeCommand(BaseGraphProcessor graph, Type type, InternalVector2Int position) : this(graph, graph.NewNode(type, position)) { }
        public AddNodeCommand(BaseGraphProcessor graph, GraphNode node) : this(graph, graph.CreateProcessor(node)) { }
        public AddNodeCommand(BaseGraphProcessor graph, BaseNodeProcessor node) => command = new GraphEditCommand(graph, new[] { GraphEdit.Add(node) });
        public override string Description => "新增节点";
        internal override CommandResult ExecuteCore() => command.ExecuteCore();
        internal override CommandResult UndoCore() => command.UndoCore();
    }

    public class AddGroupCommand : GraphCommand
    {
        public override BaseGraphProcessor Target => graph;
        public readonly BaseGraphProcessor graph;
        public readonly GroupProcessor group;

        public AddGroupCommand(BaseGraphProcessor graph, GroupProcessor group)
        {
            this.graph = graph;
            this.group = group;
        }

        public AddGroupCommand(BaseGraphProcessor graph, Group group)
        {
            this.graph = graph;
            this.group = ViewModelFactory.ProduceViewModel(group) as GroupProcessor;
        }

        public override string Description { get; }

        internal override CommandResult ExecuteCore()
        {
            if (group.Owner != null && group.Owner != graph || graph.Groups.GroupMap.ContainsKey(group.ID))
                return GraphCommandResults.Failure("分组已存在或属于其他图。");
            graph.AddGroup(group);

            return CommandResult.Success();
        }

        internal override CommandResult UndoCore()
        {
            graph.RemoveGroup(group);

            return CommandResult.Success();
        }
    }

    // 先校验全部成员，再执行变更。撤销按移除时索引倒序插回，恢复原分组和原顺序。
    public abstract class ChangeGroupCommand : GraphCommand
    {
        private readonly GroupProcessor source, destination;
        private readonly BaseNodeProcessor[] nodes;
        private readonly List<(GroupProcessor group, BaseNodeProcessor node, int index)> changes = new();
        public override BaseGraphProcessor Target { get; }
        public override string Description => destination == null ? "移出分组" : "加入分组";
        internal bool HasChanges => changes.Count != 0;

        protected ChangeGroupCommand(BaseGraphProcessor graph, GroupProcessor source, GroupProcessor destination, BaseNodeProcessor[] nodes)
        {
            Target = graph;
            this.source = source;
            this.destination = destination;
            this.nodes = nodes.Distinct().ToArray();
        }

        internal override CommandResult ExecuteCore()
        {
            if (source != null && !GraphCommandResults.Active(Target, source) ||
                destination != null && !GraphCommandResults.Active(Target, destination) ||
                nodes.Any(node => !GraphCommandResults.Active(Target, node)))
                return GraphCommandResults.Failure("分组或节点不属于当前图。");
            changes.Clear();
            foreach (var node in nodes)
            {
                Target.Groups.NodeGroupMap.TryGetValue(node.ID, out var prior);
                if (prior == destination || source != null && prior != source) continue;
                changes.Add((prior, node, prior?.Model.nodes.IndexOf(node.ID) ?? -1));
                if (destination == null) Target.Groups.RemoveNodeFromGroup(node);
                else Target.Groups.AddNodeToGroup(destination, node);
            }
            return CommandResult.Success();
        }

        internal override CommandResult UndoCore()
        {
            for (int i = changes.Count - 1; i >= 0; i--)
            {
                var entry = changes[i];
                if (entry.group == null) Target.Groups.RemoveNodeFromGroup(entry.node);
                else Target.Groups.InsertNode(entry.group, entry.node, entry.index);
            }
            return CommandResult.Success();
        }
    }

    public class AddToGroupCommand : ChangeGroupCommand
    {
        public AddToGroupCommand(BaseGraphProcessor graph, GroupProcessor group, BaseNodeProcessor[] nodes)
            : base(graph, null, group ?? throw new ArgumentNullException(nameof(group)), nodes) { }
    }

    public class RemoveFromGroupCommand : ChangeGroupCommand
    {
        public RemoveFromGroupCommand(BaseGraphProcessor graph, BaseNodeProcessor[] nodes) : this(graph, null, nodes) { }
        public RemoveFromGroupCommand(BaseGraphProcessor graph, GroupProcessor group, BaseNodeProcessor[] nodes)
            : base(graph, group, null, nodes) { }
    }

    public class RenameGroupCommand : GraphCommand
    {
        public override BaseGraphProcessor Target => group.Owner;
        public readonly GroupProcessor group;
        public string oldName;
        public string newName;

        public RenameGroupCommand(GroupProcessor group, string newName)
        {
            this.group = group;
            this.oldName = group.GroupName;
            this.newName = newName;
        }

        public override string Description { get; }

        internal override CommandResult ExecuteCore()
        {
            if (!GraphCommandResults.Active(Target, group)) return GraphCommandResults.Failure("分组已失效。");
            group.GroupName = newName;

            return CommandResult.Success();
        }


        internal override CommandResult UndoCore()
        {
            group.GroupName = oldName;

            return CommandResult.Success();
        }
    }

    public class ChangeGroupColorCommand : GraphCommand
    {
        public override BaseGraphProcessor Target => group.Owner;
        public readonly GroupProcessor group;
        public InternalColor oldColor;
        public InternalColor newColor;

        public ChangeGroupColorCommand(GroupProcessor group, InternalColor newColor)
        {
            this.group = group;
            this.oldColor = group.BackgroundColor;
            this.newColor = newColor;
        }

        public ChangeGroupColorCommand(GroupProcessor group, InternalColor oldColor, InternalColor newColor)
        {
            this.group = group;
            this.oldColor = oldColor;
            this.newColor = newColor;
        }

        public override string Description { get; }

        internal override CommandResult ExecuteCore()
        {
            if (!GraphCommandResults.Active(Target, group)) return GraphCommandResults.Failure("分组已失效。");
            group.BackgroundColor = newColor;
            return CommandResult.Success();
        }


        internal override CommandResult UndoCore()
        {
            group.BackgroundColor = oldColor;
            return CommandResult.Success();
        }
    }

    // 拖线替换展开为显式断开和连接，脚本的普通 connect 仍拒绝隐式替换。
    public class ConnectCommand : GraphCommand
    {
        public override BaseGraphProcessor Target => graph;
        private readonly BaseGraphProcessor graph;
        private readonly PortProcessor from, to;
        private readonly BaseConnectionProcessor prepared, previous;
        private GraphEditCommand command;
        public BaseConnectionProcessor Connection => command?.LastConnection?.Owner == graph ? command?.LastConnection : null;
        public override string Description => "连接端口";

        public ConnectCommand(BaseGraphProcessor graph, PortProcessor from, PortProcessor to)
        {
            this.graph = graph;
            this.from = from;
            this.to = to;
        }

        public ConnectCommand(BaseGraphProcessor graph, BaseConnectionProcessor edge)
            : this(graph, graph.Nodes[edge.FromNodeID].Ports[edge.FromPortName], graph.Nodes[edge.ToNodeID].Ports[edge.ToPortName]) => prepared = edge;

        internal ConnectCommand(BaseGraphProcessor graph, PortProcessor from, PortProcessor to, BaseConnectionProcessor previous)
            : this(graph, from, to) => this.previous = previous;

        internal override CommandResult ExecuteCore()
        {
            if (graph == null || from == null || to == null || previous != null && previous.Owner != graph)
                return GraphCommandResults.Failure("原连接或端口已失效。");
            if (!graph.CanConnect(from, to, out var error)) return GraphCommandResults.Failure(error);
            if (command != null) return command.ExecuteCore();
            var edits = new List<GraphEdit>();
            var removed = new HashSet<BaseConnectionProcessor>();
            void Detach(BaseConnectionProcessor edge)
            {
                if (removed.Add(edge)) edits.Add(GraphEdit.Unlink(edge));
            }
            if (previous != null) Detach(previous);
            foreach (var edge in to.Connections)
            {
                if (edge.FromPort == from && edge.ToPort == to) return GraphCommandResults.Failure("连线已存在。");
                if (to.Capacity == BasePort.Capacity.Single) Detach(edge);
            }
            if (from.Capacity == BasePort.Capacity.Single)
                foreach (var edge in from.Connections) Detach(edge);
            var link = GraphEdit.Link(from, to);
            link.preparedEdge = prepared;
            edits.Add(link);
            command = new GraphEditCommand(graph, edits);
            return command.ExecuteCore();
        }

        internal override CommandResult UndoCore() => command?.UndoCore() ?? GraphCommandResults.Failure("连线尚未创建。");
    }

    public class ReconnectCommand : GraphCommand
    {
        public override BaseGraphProcessor Target => command?.Target;
        private readonly ConnectCommand command;
        public ReconnectCommand(BaseGraphProcessor graph, BaseConnectionProcessor oldConnection, PortProcessor newFrom, PortProcessor newTo)
        {
            if (oldConnection != null) command = new ConnectCommand(graph, newFrom, newTo, oldConnection);
        }
        public override string Description => "重新连接";
        internal override CommandResult ExecuteCore() => command?.ExecuteCore() ?? GraphCommandResults.Failure("没有原连线。");
        internal override CommandResult UndoCore() => command?.UndoCore() ?? GraphCommandResults.Failure("没有原连线。");
    }
}
