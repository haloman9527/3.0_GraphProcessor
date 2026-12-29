using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    public enum GraphEditAction { Execute, Undo, Redo, Preview, Cancel }

    // 图命令声明其文档，宿主提供的普通 ICommand 仍可用于与图无关的操作。
    public interface IGraphCommand : ICommand
    {
        BaseGraphProcessor Target { get; }
    }

    // 公开入口仅供独占草稿使用。会话校验归属后只在私有历史中使用绑定命令，回调不能借用执行权限。
    public abstract class GraphCommand : IGraphCommand
    {
        internal GraphCommand() { }
        // 扩展命令仅在所有写入都能被变更集捕获时覆盖此属性。
        internal virtual bool RecordsChanges => false;
        public abstract BaseGraphProcessor Target { get; }
        public abstract string Description { get; }
        internal abstract CommandResult ExecuteCore();
        internal abstract CommandResult UndoCore();

        private bool Standalone => Target != null && !Target.InLifecycle && GraphEditSession.Find(Target.Model) == null;
        public CommandResult Execute() => Standalone ? ExecuteCore() : GraphEditSession.Fail("活动图请通过编辑会话执行命令。");
        public CommandResult Undo() => Standalone ? UndoCore() : GraphEditSession.Fail("活动图请通过编辑会话撤销。");

        internal ICommand Bind() => new BoundCommand(this, Target);
        internal sealed class BoundCommand : ICommand
        {
            internal readonly GraphCommand Source;
            private readonly BaseGraphProcessor target;
            internal BoundCommand(GraphCommand source, BaseGraphProcessor target)
            {
                Source = source;
                this.target = target;
            }
            public string Description => Source.Description;
            public CommandResult Execute() => Source.Target == target ? Source.ExecuteCore() : GraphEditSession.Fail("命令目标已变化。");
            public CommandResult Undo() => Source.Target == target ? Source.UndoCore() : GraphEditSession.Fail("命令目标已变化。");
        }
    }

    public interface IGraphEditScope : IDisposable
    {
        CommandResult Commit();
        CommandResult Cancel();
    }

    // 每个工作模型独占一个会话，由宿主在文档所属线程串行调用。
    public sealed partial class GraphEditSession : IDisposable
    {
        private readonly CommandService history;
        private readonly bool recordHistory;
        private long serial;
        private bool externalDirty;
        private Group group;
        private object gesture;
        private bool previewDirty;
        private ChangeBuffer changes;
        public BaseGraphProcessor Graph { get; }
        public long CurrentStateId { get; private set; }
        public long SavedStateId { get; private set; }
        public bool IsApplying { get; private set; }
        public bool IsEditing => group != null || gesture != null;
        public string FaultReason { get; private set; }
        public bool IsFaulted => FaultReason != null;
        public bool IsDirty => IsFaulted || previewDirty || externalDirty || CurrentStateId != SavedStateId || group?.Commands.Items.Count > 0;
        public bool CanUndo => !IsReadOnly && !IsFaulted && !IsDisposed && !IsEditing && !IsApplying && history.CanUndo();
        public bool CanRedo => !IsReadOnly && !IsFaulted && !IsDisposed && !IsEditing && !IsApplying && history.CanRedo();
        public int UndoCount => history.UndoCount;
        public int RedoCount => history.RedoCount;
        public string UndoDescription => history.GetUndoDescriptions().LastOrDefault();
        public string RedoDescription => history.GetRedoDescriptions().FirstOrDefault();
        public event Action HistoryChanged;
        public event Action<GraphChangeSet> Changed;

        public GraphEditSession(BaseGraphProcessor graph, int historyLimit = 100, bool recordHistory = true)
        {
            Graph = graph ?? throw new ArgumentNullException(nameof(graph));
            if (graph.InLifecycle) throw new InvalidOperationException("生命周期回调中禁止创建编辑会话。");
            if (historyLimit < 0) throw new ArgumentOutOfRangeException(nameof(historyLimit));
            history = new CommandService(historyLimit);
            this.recordHistory = recordHistory;
            if (Find(graph.Model) != null) throw new InvalidOperationException("工作图已有可写会话，请先关闭原会话。");
            foreach (var node in graph.Nodes.Values) RequireRecordAvailable(node.Record);
            var elements = graph.Connections.Concat(graph.QuarantinedConnections).Select(x => (object)x.Model)
                .Concat(graph.Groups.GroupMap.Values.Select(x => (object)x.Model))
                .Concat(graph.Notes.Values.Select(x => (object)x.Model)).ToArray();
            foreach (var model in elements) RequireAvailable(model);
            Writers.Add(graph.Model, this);
            foreach (var model in elements) TrackElement(model, true);
            foreach (var node in graph.Nodes.Values) TrackRecord(node.Record, true);
        }

        private void RequireIdle()
        {
            if (IsReadOnly) throw new InvalidOperationException("只读图不支持编辑。");
            if (IsFaulted) throw new InvalidOperationException(FaultReason);
            if (Blocked || IsEditing) throw new InvalidOperationException("请先结束当前编辑。");
        }

        public void MarkSaved()
        {
            RequireIdle();
            SavedStateId = CurrentStateId;
            externalDirty = false;
            NotifyHistory();
        }

        // 宿主直接改动文档后，旧命令的目标可能已失效。
        public void InvalidateHistory()
        {
            RequireIdle();
            history.Clear();
            Graph.ReindexVariables();
            externalDirty = true;
            CurrentStateId = ++serial;
            Notify(GraphEditAction.Execute, "外部修改", new ChangeBuffer { Full = true });
        }

        public void ClearHistory()
        {
            RequireIdle();
            history.Clear();
            NotifyHistory();
        }

        private void Notify(GraphEditAction action, string description, ChangeBuffer buffer = null)
        {
            var pending = buffer ?? changes ?? new ChangeBuffer();
            changes = null;
            Revision++;
            if (notifications != null)
            {
                foreach (var notification in notifications) Deliver(notification);
                notifications.Clear();
            }
            NotifyHistory(Changed == null && !Graph.HasInputConditions ? (GraphChangeSet?)null : new GraphChangeSet(action, description, CurrentStateId, Graph, pending));
        }

        // 不透明的宿主命令可能直接改模型。组合内只要有一个未知操作就保守刷新。
        private static bool NeedsFullRefresh(ICommand command)
        {
            if (command is GraphCommand.BoundCommand bound) command = bound.Source;
            if (command is Batch batch) return batch.Items.Any(NeedsFullRefresh);
            if (command is GraphCommand tracked && tracked.RecordsChanges) return false;
            return !(command is GraphVariables.VariableCommand || command is GraphEditCommand || command is IValueChange || command is AddNodeCommand ||
                     command is RemoveElementsCommand || command is ConnectCommand || command is ReconnectCommand ||
                     command is ChangeGroupCommand || command is AddGroupCommand || command is RenameGroupCommand || command is ChangeGroupColorCommand);
        }
        private interface IValueChange { }

        internal static CommandResult Fail(string message) => CommandResult.Failure(new CommandIssue(CommandIssueSeverity.Error, message));
        internal CommandResult Fault(string reason)
        {
            FaultReason ??= "图状态无法确认，请重新加载已保存的版本。" + reason;
            return Fail(FaultReason);
        }

        private static bool HasEffect(ICommand command)
        {
            if (command is GraphCommand.BoundCommand bound) command = bound.Source;
            return command switch
            {
                GraphEditCommand edit => edit.HasChanges,
                RemoveElementsCommand deletion => deletion.HasChanges,
                ChangeGroupCommand membership => membership.HasChanges,
                Batch batch => batch.Items.Count != 0,
                _ => true
            };
        }

        // 每层组合独立补偿已完成的子命令。只要有一项补偿失败，禁止继续修改和保存。
        private sealed class Batch : ICommand
        {
            internal readonly List<ICommand> Items = new List<ICommand>();
            private readonly GraphEditSession owner;
            private bool frozen;
            internal Batch(GraphEditSession owner, bool frozen = false) { this.owner = owner; this.frozen = frozen; }
            public string Description => "组合编辑";
            public CommandResult Execute() => Apply(false);
            public CommandResult Undo() => Apply(true);

            private static CommandResult Invoke(ICommand item, bool undo)
            {
                try { return undo ? item.Undo() : item.Execute(); }
                catch (Exception error) { return Fail(error.GetBaseException().Message); }
            }

            private CommandResult Apply(bool undo)
            {
                int step = undo ? -1 : 1;
                int first = undo ? Items.Count - 1 : 0;
                for (int i = first; i >= 0 && i < Items.Count; i += step)
                {
                    var result = Invoke(Items[i], undo);
                    if (result.IsSuccess)
                    {
                        if (!frozen && !HasEffect(Items[i])) Items.RemoveAt(i--);
                        continue;
                    }
                    var errors = new List<string>();
                    for (int j = i - step; j != first - step; j -= step)
                    {
                        var restore = Invoke(Items[j], !undo);
                        if (restore.IsFailure) errors.Add(DescribeFailure(restore));
                    }
                    return errors.Count == 0 ? result : owner.Fault(DescribeFailure(result) + " 回滚失败：" + string.Join("，", errors));
                }
                frozen = true;
                return CommandResult.Success();
            }
        }

        private static string DescribeFailure(CommandResult result) => result.Issues?.Count > 0
            ? string.Join("，", result.Issues.Select(issue => issue.Message)) : "命令执行失败。";

        private CommandResult Run(Func<CommandResult> operation, Reservation objects = null)
        {
            if (Blocked) return Fail("会话已关闭或正在处理编辑和通知。");
            if (Graph.InLifecycle || Graph.ActiveChanges != null) return Fail("图正在被其他会话编辑。");
            Graph.ActiveChanges = changes = new ChangeBuffer();
            IsApplying = true;
            editing = objects;
            try
            {
                var result = operation();
                if (result.IsFailure) notifications?.Clear();
                return result;
            }
            catch (Exception ex) { notifications?.Clear(); return Fail(ex.GetBaseException().Message); }
            finally
            {
                editing = null;
                Graph.ActiveChanges = null;
                IsApplying = false;
                if (IsFaulted) Notify(GraphEditAction.Cancel, FaultReason, new ChangeBuffer { Full = true });
            }
        }

        // 原命令已执行成功，只在第一次入栈时跳过执行。重做必须再次执行原命令。
        private sealed class Entry : CommandService.IHistoryEntry
        {
            private readonly GraphEditSession session;
            private readonly ICommand command;
            private readonly long before, after;
            private bool registered;
            public string Description { get; }
            private readonly Reservation objects;
            public void OnDiscarded() { if (objects != null) objects.Released = true; }
            public Entry(GraphEditSession session, ICommand command, string name, Reservation objects)
            {
                this.session = session;
                this.objects = objects;
                this.command = command;
                Description = name;
                before = session.CurrentStateId;
                after = ++session.serial;
            }
            public CommandResult Execute()
            {
                if (registered) session.editing = objects;
                if (registered) session.changes.Full |= NeedsFullRefresh(command);
                var result = registered ? command.Execute() : CommandResult.Success();
                registered = true;
                if (result.IsSuccess) session.CurrentStateId = after;
                return result;
            }
            public CommandResult Undo()
            {
                session.editing = objects;
                session.changes.Full |= NeedsFullRefresh(command);
                var result = command.Undo();
                if (result.IsSuccess) session.CurrentStateId = before;
                return result;
            }
        }

        private CommandResult Register(ICommand command, string description, Reservation objects = null)
        {
            var entry = new Entry(this, command, description ?? command.GetType().Name, objects);
            var result = recordHistory ? history.Execute(entry) : entry.Execute();
            if (!recordHistory || result.IsFailure) entry.OnDiscarded();
            if (result.IsSuccess) Notify(GraphEditAction.Execute, entry.Description);
            return result;
        }

        // 先遍历整棵命令树，再执行第一项。冻结组合结构，防止调用方后续追加命令污染撤销和重做。
        private ICommand Prepare(ICommand command, HashSet<CommandService.CombinedCommands> path = null)
        {
            if (command is IGraphCommand scoped && scoped.Target != Graph)
                throw new InvalidOperationException("命令属于其他图。");
            if (command is GraphCommand framework) return framework.Bind();
            if (!(command is CommandService.CombinedCommands combined)) return command;
            path ??= new HashSet<CommandService.CombinedCommands>();
            if (path.Count >= 256 || !path.Add(combined)) throw new InvalidOperationException("组合命令存在循环或嵌套过深。");
            var snapshot = new Batch(this);
            foreach (var child in combined.Commands)
                if (child != null) snapshot.Items.Add(Prepare(child, path));
            path.Remove(combined);
            return snapshot;
        }

        public CommandResult Execute(ICommand command)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            if (IsReadOnly) return Fail("只读图不支持编辑。");
            if (IsFaulted) return Fail(FaultReason);
            if (Blocked || gesture != null) return Fail("请先结束当前编辑。");
            var objects = group?.Objects ?? new Reservation();
            ICommand prepared = null;
            var result = Run(() =>
            {
                prepared = Prepare(command);
                changes.Full |= NeedsFullRefresh(prepared);
                return prepared.Execute();
            }, objects);
            if (group == null && (result.IsFailure || !HasEffect(prepared))) objects.Released = true;
            if (result.IsFailure)
            {
                if (IsFaulted) return Fail(FaultReason);
                if (group != null)
                {
                    var rollback = group.Cancel();
                    if (rollback.IsFailure) return rollback;
                }
                return result;
            }
            if (!HasEffect(prepared)) { notifications?.Clear(); return result; }
            if (group == null) return Register(prepared, command.Description, objects);
            group.Commands.Items.Add(prepared);
            group.Changes.Merge(changes);
            Notify(GraphEditAction.Preview, group.Name);
            return result;
        }

        public GraphEditResult Execute(GraphEdit edit) => Execute(new[] { edit });
        public GraphEditResult Execute(IReadOnlyList<GraphEdit> edits, Func<BaseGraphProcessor,GraphReport> validate = null)
        {
            if (edits == null || edits.Count == 0)
            {
                if (!Blocked && group != null && group.Cancel().IsFailure) return GraphTransaction.Rejected("撤销编辑分组失败。");
                return GraphTransaction.Rejected("事务不能为空。");
            }
            var command = new GraphEditCommand(Graph, edits, validate);
            var result = Execute(command);
            if (command.Result != null) return command.Result;
            var report = new GraphReport();
            report.Error("EditBlocked", result.Issues[0].Message);
            return new GraphEditResult { Report = report };
        }

        public GraphEditResult Preview(IReadOnlyList<GraphEdit> edits, Func<BaseGraphProcessor,GraphReport> validate = null)
        {
            RequireIdle();
            if (edits == null || edits.Count == 0) return GraphTransaction.Rejected("事务不能为空。");
            var before = GraphWorkflow.Inspect(Graph);
            before.issues.RemoveAll(issue => issue.code == "NodeRejected" || issue.code == "InvalidParameter");
            if (!before.IsValid) return new GraphEditResult { Report = before };
            if (edits != null && edits.Any(e => e != null && !e.Matches(Graph)))
            {
                before.Error("InvalidEdit", "编辑目标已失效或属于其他图。");
                return new GraphEditResult { Report = before };
            }
            BaseGraphProcessor copy;
            try
            {
                copy = Graph.ValidationCopy();
            }
            catch (Exception ex)
            {
                before.Error("InvalidPreview", ex.GetBaseException().Message);
                return new GraphEditResult { Report = before };
            }
            if (edits != null && edits.Any(e => e?.preparedNode != null || e?.preparedEdge != null))
                throw new ArgumentException("预览不能引用活动处理器。");
            var translated = GraphTransaction.Translate(copy, edits, out var failure);
            if (failure != null) return failure;
            var command = new GraphEditCommand(copy, translated, validate, false);
            command.Execute();
            if (command.Result.Graph != null) command.Result.Diff = GraphDiff.Between(before, GraphWorkflow.Inspect(copy), useDisplayRules: false);
            return command.Result;
        }

        public CommandResult Undo() => Navigate(false);
        public CommandResult Redo() => Navigate(true);
        private CommandResult Navigate(bool redo)
        {
            if (IsFaulted) return Fail(FaultReason);
            if (IsEditing || Blocked) return Fail("请先结束当前编辑。");
            if (redo ? !CanRedo : !CanUndo) return CommandResult.Success();
            var name = redo ? RedoDescription : UndoDescription;
            var result = Run(() =>
            {
                var navigation = redo ? history.Redo() : history.Undo();
                return navigation.IsSuccess ? navigation : Fault(DescribeFailure(navigation));
            });
            if (result.IsSuccess) Notify(redo ? GraphEditAction.Redo : GraphEditAction.Undo, name);
            return result;
        }

        public IGraphEditScope BeginGroup(string name)
        {
            RequireIdle();
            var scope = group = new Group(this, name);
            NotifyHistory();
            return scope;
        }

        private sealed class Group : IGraphEditScope
        {
            internal readonly Reservation Objects = new Reservation();
            internal readonly Batch Commands;
            internal readonly string Name;
            internal readonly ChangeBuffer Changes = new ChangeBuffer();
            private readonly GraphEditSession owner;
            internal Group(GraphEditSession owner, string name) { this.owner = owner; Name = name; Commands = new Batch(owner, true); }
            public CommandResult Commit()
            {
                if (owner.group != this || owner.Blocked) return Fail("分组已结束或正在执行。");
                owner.group = null;
                if (Commands.Items.Count > 0)
                {
                    owner.changes = Changes;
                    return owner.Register(Commands, Name, Objects);
                }
                Objects.Released = true;
                owner.NotifyHistory();
                return CommandResult.Success();
            }
            public CommandResult Cancel()
            {
                if (owner.group != this || owner.Blocked) return Fail("分组已结束或正在执行。");
                var result = owner.Run(() =>
                {
                    var rollback = Commands.Undo();
                    return rollback.IsSuccess ? rollback : owner.Fault(DescribeFailure(rollback));
                }, Objects);
                if (owner.IsFaulted) return result;
                Objects.Released = true;
                owner.changes.Full |= Changes.Full || result.IsFailure;
                if (result.IsSuccess) owner.group = null;
                owner.Notify(GraphEditAction.Cancel, Name);
                return result;
            }
            public void Dispose()
            {
                if (!owner.IsFaulted && owner.group == this && Cancel().IsFailure) throw new InvalidOperationException("撤销编辑分组失败。");
            }
        }

    }
}
