using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    public static class GraphVariables
    {
        internal static void Register(GraphFeatures features) => features.Node<GraphVariableNode>(
            (graph, model) => GraphCapabilities.AllowsVariables(graph, model.write),
            editRestriction: "变量节点结构受保护，请通过 GraphVariables.Rebind 更换引用。",
            validate: (graph, node, result) =>
            {
                var link = (GraphVariableNode)node.Model;
                if (link.write && !GraphCapabilities.AllowsVariables(graph, true)) result.Add("[UnsupportedWrite] 当前图不支持变量写入。");
                if (!graph.TracksVariable(node, link.variableId) || node.GetPort("Value")?.PortType != GraphVariable.TypeOf(link.kind) ||
                    node.GetPort("Value")?.Direction.IsInput() != link.write)
                    result.Add($"[VariableMismatch] 节点 #{node.ID} 的变量索引或端口不一致。");
            },
            describe: (model, info) =>
            {
                var link = (GraphVariableNode)model;
                info.parameters = new Dictionary<string, object> { ["variableId"] = link.variableId, ["write"] = link.write };
            });

        public static VariableKind? KindOf(Type type)
        {
            foreach (VariableKind kind in Enum.GetValues(typeof(VariableKind)))
                if (GraphVariable.TypeOf(kind) == type) return kind;
            return null;
        }

        public static GraphVariable Find(BaseGraphProcessor graph, string id)
        {
            int index = graph?.VariableSlot(id) ?? -1;
            return index < 0 ? null : graph.Model.variables[index];
        }

        public static CommandResult Rebind(GraphEditSession session, BaseNodeProcessor node, string id)
        {
            var graph = session.Graph;
            if (!(node?.Model is GraphVariableNode reference) || !GraphCommandResults.Active(graph, node))
                return GraphEditSession.Fail("引用节点不属于当前图。");
            if (!Compatible(Find(graph, id), reference)) return GraphEditSession.Fail("变量不存在、类型不符或禁止写入。");
            string previous = reference.variableId;
            if (previous == id) return CommandResult.Success();
            void Apply(string expected, string next)
            {
                var value = Find(graph, next);
                if (!GraphCommandResults.Active(graph, node) || reference.variableId != expected || !Compatible(value, reference))
                    throw new InvalidOperationException("变量引用已失效。");
                graph.TrackVariable(node, false);
                reference.variableId = next;
                graph.TrackVariable(node, true);
                UpdateTitle(node, reference, value);
                var changes = graph.ActiveChanges;
                changes.Variables.Add(expected);
                changes.Variables.Add(next);
                changes.Fields.Add((node.ID, nameof(GraphVariableNode.variableId)));
                changes.Titles = true;
            }
            return session.Execute(new VariableCommand(graph, () => Apply(previous, id), () => Apply(id, previous), "重新绑定变量"));
        }

        private static bool Compatible(GraphVariable value, GraphVariableNode node) =>
            value != null && value.kind == node.kind && (!node.write || !value.readOnly);

        public static bool IsValidReference(BaseGraphProcessor graph, GraphVariableNode node) =>
            Compatible(Find(graph, node.variableId), node);

        internal static void Validate(Graph graph, GraphValidationResult result)
        {
            if (graph.variables == null) return;
            var byId = new Dictionary<string, GraphVariable>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var value in graph.variables)
            {
                if (value == null || string.IsNullOrWhiteSpace(value.id) || byId.ContainsKey(value.id))
                {
                    result.Add("[InvalidVariable] 变量缺少 ID 或 ID 重复。");
                    continue;
                }
                byId.Add(value.id, value);
                if (string.IsNullOrWhiteSpace(value.name) || !names.Add(value.name.Trim()))
                    result.Add($"[InvalidVariable] 名称为空或重复，变量 ID 为 {value.id}。");
                try { CheckType(value); }
                catch (ArgumentException error) { result.Add($"[InvalidVariable] {error.Message}"); }
            }
            if (graph.nodes == null) return;
            foreach (var model in graph.nodes)
                if (model?.data is GraphVariableNode node && (string.IsNullOrEmpty(node.variableId) ||
                    !byId.TryGetValue(node.variableId, out var value) || !Compatible(value, node)))
                    result.Add($"[InvalidVariableReference] 节点 #{model.id} 引用的变量不存在、类型不符或禁止写入。", model.id, "Value");
        }

        private static void CheckType(GraphVariable value)
        {
            if (value.ValueType == typeof(object) || !Enum.IsDefined(typeof(VariableScope), value.scope))
                throw new ArgumentException($"变量「{value.name}」的类型或作用域无效。");
            // 反序列化绕过属性赋值，重新校验浮点分量。
            value.Copy().Value = value.Value;
        }

        private static void RequireSuccess(CommandResult result)
        {
            if (result.IsFailure) throw new InvalidOperationException(result.Issues.Count == 0 ? "变量操作失败。" : result.Issues[0].Message);
        }

        public static void Put(GraphEditSession session, GraphVariable variable)
        {
            var command = Change(session.Graph, variable?.id, variable ?? throw new ArgumentNullException(nameof(variable)));
            if (command != null) RequireSuccess(session.Execute(command));
        }

        public static void Remove(GraphEditSession session, string id) =>
            RequireSuccess(session.Execute(Change(session.Graph, id, null)));

        internal sealed class VariableCommand : GraphCommand
        {
            private readonly ICommand command;
            public override BaseGraphProcessor Target { get; }
            public override string Description => command.Description;
            public VariableCommand(BaseGraphProcessor graph, Action apply, Action undo, string description)
            {
                Target = graph;
                command = new CommandService.ActionCommand(apply, undo, description);
            }
            internal override CommandResult ExecuteCore() => command.Execute();
            internal override CommandResult UndoCore() => command.Undo();
        }

        private static ICommand Change(BaseGraphProcessor graph, string id, GraphVariable replacement)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("缺少变量 ID。");
            if (replacement != null && !GraphCapabilities.AllowsVariables(graph)) throw new InvalidOperationException("当前图不支持黑板变量。");
            var list = graph.Model.variables;
            int index = graph.VariableSlot(id);
            var before = index < 0 ? null : list[index].Copy();
            var after = replacement?.Copy();
            if (after == null && before == null) throw new ArgumentException("变量已移除。");
            if (after != null)
            {
                after.name = after.name?.Trim();
                if (string.IsNullOrEmpty(after.name)) throw new ArgumentException("请输入变量名。");
                if (list.Exists(v => v != null && v.id != id && string.Equals(v.name?.Trim(), after.name, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException($"变量「{after.name}」已存在。");
                CheckType(after);
                if (after.SameAs(before)) return null;
            }
            foreach (var processor in graph.VariableUsers(id))
                if (processor.Model is GraphVariableNode node && !Compatible(after, node))
                    throw new InvalidOperationException($"节点 #{processor.ID} 正在引用该变量，请先移除不兼容的引用。");

            if (index < 0) index = list.Count;
            void Apply(GraphVariable value, bool insert)
            {
                if (value == null) list.RemoveAt(index);
                else if (insert) list.Insert(index, value.Copy());
                else list[index] = value.Copy();
                if (value == null || insert && index < list.Count - 1) graph.IndexVariables();
                graph.ActiveChanges?.Variable(graph, id);
                foreach (var processor in graph.VariableUsers(id))
                {
                    var title = processor.Title;
                    UpdateTitle(processor, (GraphVariableNode)processor.Model, value);
                    if (graph.ActiveChanges != null) graph.ActiveChanges.Titles |= title != processor.Title;
                }
            }
            string label = after == null ? "删除变量" : before == null ? "新增变量" : "修改变量";
            return new VariableCommand(graph, () => Apply(after, before == null),
                () => Apply(before, after == null), label + " · " + (after ?? before).name);
        }

        internal static void UpdateTitle(BaseNodeProcessor processor, GraphVariableNode node, GraphVariable value)
        {
            processor.Title = (node.write ? "Set " : "Get ") + (value?.name ?? "丢失的变量");
            processor.Tooltip = value?.description ?? string.Empty;
        }

        private sealed class CreateCommand : CommandService.CombinedCommands
        {
            public override string Description => "创建变量节点";
        }

        // 变量、节点及连线作为同一条命令执行，连线被拒绝时不留下半成品。
        public static BaseNodeProcessor Create(GraphEditSession session, GraphVariable variable, bool write,
            InternalVector2Int position, PortProcessor source = null)
        {
            if (variable == null) throw new ArgumentNullException(nameof(variable));
            var graph = session.Graph;
            if (!GraphCapabilities.AllowsVariables(graph, write)) throw new InvalidOperationException("当前图不支持该变量操作。");
            var current = Find(graph, variable.id);
            var value = current ?? variable;
            if (write && value.readOnly) throw new InvalidOperationException("只读变量不能创建 Set 节点。");
            if (source != null && (source.IsExecution || source.Owner?.Owner != graph || source.Owner.GetPort(source.Name) != source ||
                !graph.Nodes.TryGetValue(source.Owner.ID, out var active) || active != source.Owner || source.Direction.IsInput() == write))
                throw new ArgumentException("请选择当前图中方向匹配的数据端口。");
            var command = new CreateCommand();
            if (current == null) command.Add(Change(graph, variable.id, variable));
            var model = new GraphVariableNode { variableId = value.id, kind = value.kind, write = write };
            var node = graph.CreateProcessor(graph.CreateRecord(GraphProcessorUtil.GenerateId(), model, position));
            var edits = new List<GraphEdit> { GraphEdit.Add(node) };
            if (source != null)
            {
                var port = node.Ports["Value"];
                edits.Add(write ? GraphEdit.Link(source, port) : GraphEdit.Link(port, source));
            }
            command.Add(new GraphEditCommand(graph, edits));
            RequireSuccess(session.Execute(command));
            return node;
        }
    }
}
