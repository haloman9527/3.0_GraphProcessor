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
#if UNITY_5_3_OR_NEWER
using Atom.GraphProcessor.Editors;
using UnityEngine;
#endif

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

#if UNITY_5_3_OR_NEWER
    // Unity 画布从 Rect 提交混合选区。其他前端可以直接使用 GraphEdit.Move。
    public class MoveElementsCommand : IGraphCommand
    {
        public BaseGraphProcessor Target { get; }
        private readonly GraphEditCommand nodes;
        private Dictionary<IGraphElementProcessor_Scope, Rect> oldPos;
        private Dictionary<IGraphElementProcessor_Scope, Rect> newPos;

        public MoveElementsCommand(Dictionary<IGraphElementProcessor_Scope, Rect> newPos)
        {
            this.newPos = new Dictionary<IGraphElementProcessor_Scope, Rect>();
            var edits = new List<GraphEdit>();
            foreach (var pair in newPos)
            {
                Target ??= pair.Key switch
                {
                    BaseNodeProcessor n => n.Owner,
                    GroupProcessor g => g.Owner,
                    StickyNoteProcessor s => s.Owner,
                    _ => null
                };
                if (!GraphCommandResults.Active(Target, pair.Key)) throw new ArgumentException("移动项不属于同一张图。");
                if (!(pair.Key is BaseNodeProcessor node)) { this.newPos.Add(pair.Key, pair.Value); continue; }
                edits.Add(GraphEdit.Move(node, pair.Value.position.ToInternalVector2Int()));
            }
            if (edits.Count > 0) nodes = new GraphEditCommand(Target, edits);
        }

        public string Description { get; }

        public CommandResult Execute()
        {
            if (newPos.Keys.Any(item => !GraphCommandResults.Active(Target, item))) return GraphCommandResults.Failure("移动项已失效。");
            if (nodes != null)
            {
                var result = nodes.Execute();
                if (result.IsFailure) return result;
            }
            if (oldPos == null)
                oldPos = new Dictionary<IGraphElementProcessor_Scope, Rect>();
            else
                oldPos.Clear();

            foreach (var pair in newPos)
            {
                switch (pair.Key)
                {
                    case StickyNoteProcessor note:
                    {
                        var rect = new Rect(note.Position.ToVector2(), note.Size.ToVector2());
                        oldPos[pair.Key] = rect;
                        note.Position = pair.Value.position.ToInternalVector2Int();
                        note.Size = pair.Value.size.ToInternalVector2Int();
                        break;
                    }
                    default:
                    {
                        var rect = new Rect(pair.Key.Position.ToVector2(), Vector2.zero);
                        oldPos[pair.Key] = rect;
                        pair.Key.Position = pair.Value.position.ToInternalVector2Int();
                        break;
                    }
                }
            }

            return CommandResult.Success();
        }

        public CommandResult Undo()
        {
            foreach (var pair in oldPos)
            {
                switch (pair.Key)
                {
                    case StickyNoteProcessor note:
                    {
                        note.Position = pair.Value.position.ToInternalVector2Int();
                        note.Size = pair.Value.size.ToInternalVector2Int();
                        break;
                    }
                    default:
                    {
                        pair.Key.Position = pair.Value.position.ToInternalVector2Int();
                        break;
                    }
                }
            }

            return nodes?.Undo() ?? CommandResult.Success();
        }
    }

#endif
    public class RemoveElementsCommand : IGraphCommand
    {
        public BaseGraphProcessor Target { get; }
        private readonly ICommand command;
        private readonly IGraphElementProcessor[] items;
        public string Description => "删除所选元素";
        public RemoveElementsCommand(BaseGraphProcessor graph, IGraphElementProcessor[] graphElements)
        {
            Target = graph;
            items = graphElements.Distinct().ToArray();
            var group = new CommandService.CombinedCommands();
            var edits = new List<GraphEdit>();
            // 先移除选中的组，撤销时先恢复成员节点，再恢复整个组。
            foreach (var item in items)
            {
                switch (item)
                {
                    case GroupProcessor g:
                        group.Add(new CommandService.ActionCommand(() => graph.RemoveGroup(g), () => graph.AddGroup(g)));
                        break;
                    case StickyNoteProcessor note:
                        group.Add(new CommandService.ActionCommand(() => graph.RemoveNote(note.ID), () => graph.AddNote(note)));
                        break;
                    case BaseConnectionProcessor edge when edge.Owner == graph:
                        edits.Add(GraphEdit.Unlink(edge));
                        break;
                }
            }
            foreach (var node in items.OfType<BaseNodeProcessor>())
                if (graph.Nodes.TryGetValue(node.ID, out var active) && node == active)
                    edits.Add(new GraphEdit { op = "remove", id = GraphWorkflow.Id(node.ID) });
            if (edits.Count > 0) group.Add(new GraphEditCommand(graph, edits));
            command = group;
        }
        public CommandResult Execute() => items.Any(item => !GraphCommandResults.Active(Target, item))
            ? GraphCommandResults.Failure("删除项不属于当前图。") : command.Execute();
        public CommandResult Undo() => command.Undo();
    }

    public class AddNodeCommand : IGraphCommand
    {
        public BaseGraphProcessor Target => command.Target;
        private readonly GraphEditCommand command;
        public AddNodeCommand(BaseGraphProcessor graph, Type type, InternalVector2Int position) : this(graph, graph.NewNode(type, position)) { }
        public AddNodeCommand(BaseGraphProcessor graph, BaseNode node) : this(graph, (BaseNodeProcessor)ViewModelFactory.ProduceViewModel(node)) { }
        public AddNodeCommand(BaseGraphProcessor graph, BaseNodeProcessor node) => command = new GraphEditCommand(graph, new[] { GraphEdit.Add(node) });
        public string Description => "新增节点";
        public CommandResult Execute() => command.Execute();
        public CommandResult Undo() => command.Undo();
    }

    public class AddGroupCommand : IGraphCommand
    {
        public BaseGraphProcessor Target => graph;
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

        public string Description { get; }

        public CommandResult Execute()
        {
            if (group.Owner != null && group.Owner != graph || graph.Groups.GroupMap.ContainsKey(group.ID))
                return GraphCommandResults.Failure("分组已存在或属于其他图。");
            graph.AddGroup(group);

            return CommandResult.Success();
        }

        public CommandResult Undo()
        {
            graph.RemoveGroup(group);

            return CommandResult.Success();
        }
    }

    // 先校验全部成员，再执行变更。撤销按移除时索引倒序插回，恢复原分组和原顺序。
    public abstract class ChangeGroupCommand : IGraphCommand
    {
        private readonly GroupProcessor source, destination;
        private readonly BaseNodeProcessor[] nodes;
        private readonly List<(GroupProcessor group, BaseNodeProcessor node, int index)> changes = new();
        public BaseGraphProcessor Target { get; }
        public string Description => destination == null ? "移出分组" : "加入分组";
        internal bool HasChanges => changes.Count != 0;

        protected ChangeGroupCommand(BaseGraphProcessor graph, GroupProcessor source, GroupProcessor destination, BaseNodeProcessor[] nodes)
        {
            Target = graph;
            this.source = source;
            this.destination = destination;
            this.nodes = nodes.Distinct().ToArray();
        }

        public CommandResult Execute()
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

        public CommandResult Undo()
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

    public class RenameGroupCommand : IGraphCommand
    {
        public BaseGraphProcessor Target => group.Owner;
        public readonly GroupProcessor group;
        public string oldName;
        public string newName;

        public RenameGroupCommand(GroupProcessor group, string newName)
        {
            this.group = group;
            this.oldName = group.GroupName;
            this.newName = newName;
        }

        public string Description { get; }

        public CommandResult Execute()
        {
            if (!GraphCommandResults.Active(Target, group)) return GraphCommandResults.Failure("分组已失效。");
            group.GroupName = newName;

            return CommandResult.Success();
        }


        public CommandResult Undo()
        {
            group.GroupName = oldName;

            return CommandResult.Success();
        }
    }

    public class ChangeGroupColorCommand : IGraphCommand
    {
        public BaseGraphProcessor Target => group.Owner;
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

        public string Description { get; }

        public CommandResult Execute()
        {
            if (!GraphCommandResults.Active(Target, group)) return GraphCommandResults.Failure("分组已失效。");
            group.BackgroundColor = newColor;
            return CommandResult.Success();
        }


        public CommandResult Undo()
        {
            group.BackgroundColor = oldColor;
            return CommandResult.Success();
        }
    }

    public class AddPortCommand : IGraphCommand
    {
        public BaseGraphProcessor Target => node.Owner;
        BaseNodeProcessor node;
        PortProcessor port;
        bool successed = false;

        public AddPortCommand(BaseNodeProcessor node, string name, BasePort.Direction direction, BasePort.Capacity capacity, Type type = null)
        {
            this.node = node;
            port = new PortProcessor(name, direction, capacity, type);
        }

        public string Description { get; }

        public CommandResult Execute()
        {
            if (!GraphCommandResults.Active(Target, node)) return GraphCommandResults.Failure("节点已失效。");
            successed = false;
            if (!node.Ports.ContainsKey(port.Name))
            {
                node.AddPort(port);
                successed = true;
            }

            return CommandResult.Success();
        }


        public CommandResult Undo()
        {
            if (!successed)
            {
                return CommandResult.Success();
            }

            node.RemovePort(port);

            return CommandResult.Success();
        }
    }

    public class RemovePortCommand : IGraphCommand
    {
        public BaseGraphProcessor Target => node.Owner;
        private GraphEditCommand disconnect;
        BaseNodeProcessor node;
        PortProcessor port;
        bool successed = false;

        public RemovePortCommand(BaseNodeProcessor node, PortProcessor port)
        {
            this.node = node;
            this.port = port;
        }

        public RemovePortCommand(BaseNodeProcessor node, string name)
        {
            this.node = node;
            node.Ports.TryGetValue(name, out port);
        }

        public string Description { get; }

        public CommandResult Execute()
        {
            if (!GraphCommandResults.Active(Target, node)) return GraphCommandResults.Failure("节点已失效。");
            successed = false;
            if (port != null && node.GetPort(port.Name) != port) return GraphCommandResults.Failure("端口已失效或属于其他节点。");
            if (port != null)
            {
                if (port.Connections.Count > 0)
                {
                    disconnect = new GraphEditCommand(Target, port.Connections.Select(GraphEdit.Unlink).ToArray());
                    var result = disconnect.Execute();
                    if (result.IsFailure) return result;
                }
                node.RemovePort(port);
                successed = true;
            }

            return CommandResult.Success();
        }


        public CommandResult Undo()
        {
            if (!successed)
            {
                return CommandResult.Success();
            }

            node.AddPort(port);
            return disconnect?.Undo() ?? CommandResult.Success();
        }
    }

    // 拖线替换展开为显式断开和连接，脚本的普通 connect 仍拒绝隐式替换。
    public class ConnectCommand : IGraphCommand
    {
        public BaseGraphProcessor Target => graph;
        private readonly BaseGraphProcessor graph;
        private readonly PortProcessor from, to;
        private readonly BaseConnectionProcessor prepared, previous;
        private GraphEditCommand command;
        public BaseConnectionProcessor Connection => command?.LastConnection?.Owner == graph ? command?.LastConnection : null;
        public string Description => "连接端口";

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

        public CommandResult Execute()
        {
            if (graph == null || from == null || to == null || previous != null && previous.Owner != graph)
                return GraphCommandResults.Failure("原连接或端口已失效。");
            if (!graph.CanConnect(from, to, out var error)) return GraphCommandResults.Failure(error);
            if (command != null) return command.Execute();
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
            return command.Execute();
        }

        public CommandResult Undo() => command?.Undo() ?? GraphCommandResults.Failure("连线尚未创建。");
    }

    public class ReconnectCommand : IGraphCommand
    {
        public BaseGraphProcessor Target => command?.Target;
        private readonly ConnectCommand command;
        public ReconnectCommand(BaseGraphProcessor graph, BaseConnectionProcessor oldConnection, PortProcessor newFrom, PortProcessor newTo)
        {
            if (oldConnection != null) command = new ConnectCommand(graph, newFrom, newTo, oldConnection);
        }
        public string Description => "重新连接";
        public CommandResult Execute() => command?.Execute() ?? GraphCommandResults.Failure("没有原连线。");
        public CommandResult Undo() => command?.Undo() ?? GraphCommandResults.Failure("没有原连线。");
    }
}
