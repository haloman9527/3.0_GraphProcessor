using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    // 每条命令只记录受影响的对象。重做复用原处理器，使既有命令和视图引用继续有效。
    public sealed partial class GraphEditCommand : GraphCommand
    {
        private readonly BaseGraphProcessor graph;
        private readonly GraphNodeRegistry registry;
        private readonly GraphEdit[] edits;
        private readonly List<GraphRemoval> removals;
        private readonly List<Action> inverse = new List<Action>();
        private readonly Func<BaseGraphProcessor,GraphReport> validate;
        private readonly bool keepHistory;
        private bool applied;
        public override BaseGraphProcessor Target => graph;
        internal bool HasChanges => inverse.Count > 0;
        public override string Description => edits.Length == 1 && removals != null ? "删除节点" :
            edits.Length == 1 && edits[0] != null ? edits[0].op switch
        {
            "set" => $"修改 #{edits[0].id} · {edits[0].parameter ?? "value"}",
            "setMany" => $"批量修改 {edits[0].parameter}",
            "layout" => "自动布局", "replace" => "替换节点", "insert" => "插入节点",
            "move" => "移动节点", "add" => "添加节点", "remove" => "删除节点",
            "addDynamicPort" or "addInstancePort" => "添加端口", "removeDynamicPort" or "removeInstancePort" => "移除端口",
            "connect" => "连接端口", "disconnect" => "断开连接", _ => "编辑图"
        } : $"编辑图 · {edits.Length} 项";
        public GraphEditResult Result { get; private set; }
        internal BaseConnectionProcessor LastConnection => edits[edits.Length - 1]?.preparedEdge;

        public GraphEditCommand(BaseGraphProcessor graph, IReadOnlyList<GraphEdit> edits,
            Func<BaseGraphProcessor,GraphReport> validate = null)
            : this(graph, edits, validate, true) { }

        internal GraphEditCommand(BaseGraphProcessor graph, IReadOnlyList<GraphEdit> edits,
            Func<BaseGraphProcessor,GraphReport> validate, bool keepHistory)
        {
            this.graph = graph ?? throw new ArgumentNullException(nameof(graph));
            if (edits == null || edits.Count == 0) throw new ArgumentException("事务不能为空。");
            registry = graph.NodeDefinitions;
            this.validate = validate;
            this.keepHistory = keepHistory;
            this.edits = new GraphEdit[edits.Count];
            for (int i = 0; i < edits.Count;)
            {
                if (!GraphRemoval.CanBatch(edits[i]))
                {
                    this.edits[i] = edits[i]?.Copy();
                    i++;
                    continue;
                }
                int start = i++;
                while (i < edits.Count && GraphRemoval.CanBatch(edits[i])) i++;
                removals ??= new List<GraphRemoval>();
                removals.Add(new GraphRemoval(graph, edits, start, i - start));
            }
        }

        internal GraphEditCommand(BaseGraphProcessor graph, GraphRemoval selection)
        {
            this.graph = graph;
            keepHistory = true;
            edits = new GraphEdit[1];
            removals = new List<GraphRemoval> { selection };
        }

        private static CommandResult Failure(string message) => CommandResult.Failure(new CommandIssue(CommandIssueSeverity.Error, message));

        internal override CommandResult ExecuteCore()
        {
            if (applied) return Failure("命令已执行。");
            Result = new GraphEditResult { Report = new GraphReport() };
            int index = -1, nextRemoval = 0;
            GraphRemoval current = null;
            try
            {
                // 单次手势允许未接完的业务图。文档提交和显式校验批次执行完整检查。
                if (!keepHistory || validate != null)
                {
                    Result.Report = GraphWorkflow.Inspect(graph, false);
                    if (registry != null)
                        foreach (var n in graph.Nodes.Values)
                            if (!GraphCapabilities.Accepts(graph, n.Model)) Result.Report.Error("UnknownNode", "节点未注册。", GraphWorkflow.Id(n.ID));
                }
                if (!Result.Report.IsValid) return Reject();
                for (index = 0; index < edits.Length; index++)
                {
                    if (removals != null && nextRemoval < removals.Count && removals[nextRemoval].Start == index)
                    {
                        current = removals[nextRemoval++];
                        if (!current.Prepare(Result.Report))
                        {
                            Result.FailedIndex = index + current.Request;
                            return Reject();
                        }
                        if (keepHistory) Record(current.Undo);
                        current.Apply(keepHistory);
                        index += current.Length - 1;
                        current = null;
                        continue;
                    }
                    Edit(edits[index], Result.Report);
                    if (Result.Report.IsValid) continue;
                    Result.FailedIndex = index;
                    return Reject();
                }
                index = -1;
                if (!keepHistory || validate != null) Result.Report = GraphWorkflow.Inspect(graph, false);
                if (Result.Report.IsValid && validate != null)
                {
                    // 校验器只能读取工作图，不能利用外层命令的写入权限。
                    var pending = graph.ActiveChanges;
                    graph.ActiveChanges = null;
                    try { Result.Report = validate(graph) ?? throw new InvalidOperationException("校验器未返回报告。"); }
                    finally { graph.ActiveChanges = pending; }
                }
                if (!Result.Report.IsValid) return Reject();
                applied = true;
                Result.Graph = graph;
                return CommandResult.Success();
            }
            catch (Exception ex)
            {
                if (current != null) index = current.Start + current.Request;
                if (index >= 0 && index < edits.Length) Result.FailedIndex = index;
                Result.Report.Error("InvalidEdit", ex.GetBaseException().Message, current?.CurrentId ?? (Result.FailedIndex.HasValue ? edits[index]?.id : null));
                return Reject();
            }
        }

        private CommandResult Reject()
        {
            Rollback();
            return Failure(Result.Report.issues[0].message);
        }

        internal override CommandResult UndoCore()
        {
            if (!applied || !keepHistory) return Failure("命令不可撤销。");
            return Rollback() ? CommandResult.Success() : Failure("撤销失败，请检查图状态。");
        }

        private bool Rollback()
        {
            bool ok = true;
            for (int i = inverse.Count - 1; i >= 0; i--)
            {
                try { inverse[i](); }
                catch (Exception ex) { Result.Report.Error("RollbackFailed", ex.GetBaseException().Message); ok = false; }
            }
            if (!ok)
                GraphEditSession.Find(graph.Model)?.Fault("回滚失败：" + Result.Report.issues[Result.Report.issues.Count - 1].message);
            inverse.Clear();
            applied = false;
            return ok;
        }

        private void Record(Action undo)
        {
            if (keepHistory) inverse.Add(undo);
        }

        private void Add(BaseNodeProcessor node)
        {
            if (node.Owner != null && node.Owner != graph) throw new InvalidOperationException("新增节点属于其他图。");
            Record(() => { if (graph.Nodes.TryGetValue(node.ID, out var active) && active == node) graph.RemoveNode(node); });
            graph.AddNode(node);
        }

        private void Remove(BaseNodeProcessor node)
        {
            if (keepHistory)
            {
                var index = node.Index;
                graph.Groups.NodeGroupMap.TryGetValue(node.ID, out var group);
                var member = group?.Model.nodes.IndexOf(node.ID) ?? -1;
                foreach (var port in node.PortValues)
                    while (port.Connections.Count != 0) Disconnect(port.Connections[port.Connections.Count - 1]);
                Record(() =>
                {
                    if (graph.Nodes.TryGetValue(node.ID, out var active))
                    {
                        if (active != node) throw new InvalidOperationException("节点 ID 已被其他对象占用。");
                    }
                    else graph.InsertNode(node, index);
                    if (member >= 0) graph.Groups.InsertNode(group, node, member);
                });
            }
            graph.RemoveNode(node);
        }

        private void Disconnect(BaseConnectionProcessor edge)
        {
            if (keepHistory) Detach(edge, requireOriginal: true);
            else graph.Disconnect(edge);
        }

        private Action Detach(BaseConnectionProcessor edge, bool requireOriginal = false)
        {
            int index = graph.ConnectionIndex(edge), raw = graph.Model.connections.IndexOf(edge.Model);
            int from = edge.FromPort.m_Connections.IndexOf(edge), to = edge.ToPort.m_Connections.IndexOf(edge);
            var output = edge.FromPort;
            var input = edge.ToPort;
            long edgeId = edge.ID;
            void Restore()
            {
                // 替换节点允许显式重映射，普通断线撤销只能重新连接原端口。
                if (requireOriginal && (edge.ID != edgeId || edge.FromPort != output || edge.ToPort != input ||
                    !graph.Nodes.TryGetValue(edge.FromNodeID, out var source) || source.GetPort(edge.FromPortName) != output ||
                    !graph.Nodes.TryGetValue(edge.ToNodeID, out var target) || target.GetPort(edge.ToPortName) != input))
                    throw new InvalidOperationException("原连线或端口身份已变化，拒绝恢复。");
                graph.RestoreConnection(edge, index, raw, from, to);
            }
            Record(Restore);
            graph.Disconnect(edge);
            return Restore;
        }

        private void Edit(GraphEdit edit, GraphReport report)
        {
            if (edit == null) throw new ArgumentException("操作不能为空。");
            if (!edit.Matches(graph)) throw new ArgumentException("编辑目标已失效或属于其他图。");
            if (edit.op is "addDynamicPort" or "removeDynamicPort" or "addInstancePort" or "removeInstancePort")
            {
                EditPort(edit);
                return;
            }
            if (Advanced(edit, report)) return;
            if ((edit.x.HasValue || edit.y.HasValue) && (edit.op != "add" && edit.op != "move" || !edit.x.HasValue || !edit.y.HasValue))
                throw new ArgumentException("只有 add、move 可以成对指定 x 和 y。");
            if (edit.op == "connect" || edit.op == "disconnect")
            {
                if (edit.id != null || edit.type != null || edit.parameter != null || edit.HasValue)
                    throw new ArgumentException("连线操作只接受两端的 ID 和端口。");
                PortProcessor Port(string key, string name)
                {
                    if (!graph.Nodes.TryGetValue(GraphTransaction.ParseId(key), out var owner)) report.Error("MissingNode", "节点不存在。", key);
                    else if (!string.IsNullOrEmpty(name) && owner.Ports.TryGetValue(name, out var port)) return port;
                    else report.Error("MissingPort", "端口不存在。", key, name);
                    return null;
                }
                var from = Port(edit.from, edit.fromPort);
                var to = Port(edit.to, edit.toPort);
                if (from == null || to == null) return;
                foreach (var edge in to.Connections)
                {
                    if (edge.FromPort != from || edge.ToPort != to) continue;
                    if (edit.op == "disconnect") Disconnect(edge);
                    else report.Error("DuplicateConnection", "连线已存在。", edit.to, edit.toPort);
                    return;
                }
                if (edit.op == "disconnect") report.Error("MissingConnection", "找不到指定连线。", edit.to, edit.toPort);
                else if (!graph.CanConnect(from, to, out var error)) report.Error("InvalidConnection", error, edit.to, edit.toPort);
                else if (from.Capacity == BasePort.Capacity.Single && from.Connections.Count > 0)
                    report.Error("CapacityConflict", "请先断开已有输出。", edit.from, edit.fromPort);
                else if (to.Capacity == BasePort.Capacity.Single && to.Connections.Count > 0)
                    report.Error("CapacityConflict", "请先断开已有输入。", edit.to, edit.toPort);
                else
                {
                    var edge = edit.preparedEdge ?? graph.NewConnection(from, to);
                    if (edge == null || edge.Owner != null || edge.FromNodeID != from.Owner.ID || edge.ToNodeID != to.Owner.ID ||
                        edge.FromPortName != from.Name || edge.ToPortName != to.Name)
                        throw new ArgumentException("连线与目标端口不一致。");
                    edit.preparedEdge = edge;
                    Record(() => { if (edge.Owner == graph) graph.Disconnect(edge); });
                    // 拆线时沿用原分支在两端的次序，避免按新节点的位置重新排序。
                    if (edit.insertion is { } slot) graph.RestoreConnection(edge, slot.index, slot.raw, slot.from, slot.to);
                    else graph.Connect(edge);
                    if (edge.Owner != graph) report.Error("InvalidConnection", "连接失败。", edit.to, edit.toPort);
                }
                return;
            }
            if (edit.from != null || edit.fromPort != null || edit.to != null || edit.toPort != null)
                throw new ArgumentException("节点操作不接受连线字段。");
            var id = GraphTransaction.ParseId(edit.id);
            graph.Nodes.TryGetValue(id, out var node);
            if (edit.op == "add")
            {
                if (node != null) { report.Error("DuplicateNode", "节点已存在。", edit.id); return; }
                if (edit.preparedNode != null)
                {
                    if (edit.preparedNode.Model is GraphVariableNode reference && !GraphVariables.IsValidReference(graph, reference))
                    {
                        report.Error("InvalidVariable", "目标图中缺少兼容的变量，请先在黑板上创建。", edit.id);
                        return;
                    }
                    if (edit.preparedNode.ID != id || !GraphCapabilities.Accepts(graph, edit.preparedNode.Model))
                    {
                        report.Error("UnknownNode", "节点类型未注册。", edit.id);
                        return;
                    }
                    Add(edit.preparedNode);
                    return;
                }
                var entry = registry?.Find(edit.type);
                if (entry == null) { report.Error("UnknownNode", "节点类型未注册。", edit.id); return; }
                var model = entry.Create();
                var record = graph.CreateRecord(id, model);
                if (edit.x.HasValue) record.position = new InternalVector2Int(edit.x.Value, edit.y.Value);
                if (edit.HasValue) Set(entry, model);
                else if (edit.parameter != null) throw new ArgumentException("缺少参数值。");
                if (report.IsValid)
                {
                    if (!GraphCapabilities.Accepts(graph, model)) { report.Error("UnknownNode", "当前图不允许添加该节点。", edit.id); return; }
                    edit.preparedNode = graph.CreateProcessor(record);
                    Add(edit.preparedNode);
                }
                return;
            }
            if (edit.type != null) throw new ArgumentException("只有 add 支持 type。");
            if (node == null) { report.Error("MissingNode", "节点不存在。", edit.id); return; }
            node.RequireEditable();
            if (edit.op == "remove" && edit.parameter == null && !edit.HasValue) Remove(node);
            else if (edit.op == "move" && edit.x.HasValue && edit.parameter == null && !edit.HasValue)
            {
                var before = node.Position;
                var after = new InternalVector2Int(edit.x.Value, edit.y.Value);
                if (before == after) return;
                void Move(InternalVector2Int position)
                {
                    node.Position = position;
                    graph.ActiveChanges?.Moved.Add(node.ID);
                }
                Record(() => Move(before));
                Move(after);
            }
            else if (edit.op == "set" && edit.HasValue) Set(node.Definition ?? registry?.Find(node.ModelType), node.Model);
            else throw new ArgumentException("未知操作或参数错误，支持 add、remove、move、set、connect、disconnect、setMany、insert、replace、layout。");

            void Set(GraphNodeRegistry.Definition entry, GraphNodeData model)
            {
                var parameter = entry?.Find(edit.parameter ?? "value");
                if (parameter == null) report.Error("UnknownParameter", "参数不可写。", edit.id);
                else
                {
                    var after = parameter.Normalize(GraphRuntimeUtil.CloneValue(edit.value));
                    if (node == null) { parameter.Set(model, after); return; }
                    var before = parameter.Read(model);
                    if (GraphRuntimeUtil.SameValue(before, after)) return;
                    var previous = GraphRuntimeUtil.CloneValue(before);
                    void Write(object value)
                    {
                        var title = node.Title;
                        node.SetParameter(parameter, value);
                        if (graph.ActiveChanges == null) return;
                        graph.ActiveChanges.Fields.Add((node.ID, parameter.Name));
                        graph.ActiveChanges.Titles |= title != node.Title;
                    }
                    Record(() => Write(GraphRuntimeUtil.CloneValue(previous)));
                    Write(after);
                }
            }
        }
    }
}
