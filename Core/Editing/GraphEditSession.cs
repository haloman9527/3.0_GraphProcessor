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

    public readonly struct GraphChangeSet
    {
        public readonly GraphEditAction Action;
        public readonly string Description;
        public readonly long StateId;
        internal GraphChangeSet(GraphEditAction action, string description, long state)
        {
            Action = action;
            Description = description;
            StateId = state;
        }
    }

    public interface IGraphEditScope : IDisposable
    {
        CommandResult Commit();
        CommandResult Cancel();
    }

    // 同一文档的所有视图共享一个会话。由宿主在文档所属线程串行调用。
    public sealed partial class GraphEditSession : ICommandService
    {
        private readonly CommandService history;
        private readonly bool recordHistory;
        private long serial;
        private bool externalDirty;
        private Group group;
        private object gesture;
        private bool previewDirty;
        public BaseGraphProcessor Graph { get; }
        public long CurrentStateId { get; private set; }
        public long SavedStateId { get; private set; }
        public bool IsApplying { get; private set; }
        public bool IsEditing => group != null || gesture != null;
        public bool IsDirty => previewDirty || externalDirty || CurrentStateId != SavedStateId || group?.Commands.CommandCount > 0;
        public bool CanUndo => !IsEditing && !IsApplying && history.CanUndo();
        public bool CanRedo => !IsEditing && !IsApplying && history.CanRedo();
        public int UndoCount => history.UndoCount;
        public int RedoCount => history.RedoCount;
        public string UndoDescription => history.GetUndoDescriptions().LastOrDefault();
        public string RedoDescription => history.GetRedoDescriptions().FirstOrDefault();
        public event Action HistoryChanged;
        public event Action<GraphChangeSet> Changed;

        public GraphEditSession(BaseGraphProcessor graph, int historyLimit = 100, bool recordHistory = true)
        {
            Graph = graph ?? throw new ArgumentNullException(nameof(graph));
            if (historyLimit < 0) throw new ArgumentOutOfRangeException(nameof(historyLimit));
            history = new CommandService(historyLimit);
            this.recordHistory = recordHistory;
        }

        private void RequireIdle()
        {
            if (IsApplying || IsEditing) throw new InvalidOperationException("请先结束当前编辑。");
        }

        public void MarkSaved()
        {
            RequireIdle();
            SavedStateId = CurrentStateId;
            externalDirty = false;
            HistoryChanged?.Invoke();
        }

        // 宿主直接改动文档后，旧命令的目标可能已失效。
        public void InvalidateHistory()
        {
            RequireIdle();
            history.Clear();
            externalDirty = true;
            CurrentStateId = ++serial;
            Notify(GraphEditAction.Execute, "外部修改");
        }

        public void ClearHistory()
        {
            RequireIdle();
            history.Clear();
            HistoryChanged?.Invoke();
        }

        private void Notify(GraphEditAction action, string description)
        {
            HistoryChanged?.Invoke();
            Changed?.Invoke(new GraphChangeSet(action, description, CurrentStateId));
        }

        internal static CommandResult Fail(string message) => CommandResult.Failure(new CommandIssue(CommandIssueSeverity.Error, message));
        private CommandResult Run(Func<CommandResult> operation)
        {
            if (IsApplying) return Fail("命令执行期间不能重入。");
            IsApplying = true;
            try { return operation(); }
            catch (Exception ex) { return Fail(ex.GetBaseException().Message); }
            finally { IsApplying = false; }
        }

        // 原命令已执行成功，只在第一次入栈时跳过执行。重做必须再次执行原命令。
        private sealed class Entry : ICommand
        {
            private readonly GraphEditSession session;
            private readonly ICommand command;
            private readonly long before, after;
            private bool registered;
            public string Description { get; }
            public Entry(GraphEditSession session, ICommand command, string name)
            {
                this.session = session;
                this.command = command;
                Description = name;
                before = session.CurrentStateId;
                after = ++session.serial;
            }
            public CommandResult Execute()
            {
                var result = registered ? command.Execute() : CommandResult.Success();
                registered = true;
                if (result.IsSuccess) session.CurrentStateId = after;
                return result;
            }
            public CommandResult Undo()
            {
                var result = command.Undo();
                if (result.IsSuccess) session.CurrentStateId = before;
                return result;
            }
        }

        private CommandResult Register(ICommand command, string description)
        {
            var entry = new Entry(this, command, description ?? command.GetType().Name);
            var result = recordHistory ? history.Execute(entry) : entry.Execute();
            if (result.IsSuccess) Notify(GraphEditAction.Execute, entry.Description);
            return result;
        }

        // 先遍历整棵命令树，再执行第一项。冻结组合结构，防止调用方后续追加命令污染撤销和重做。
        private ICommand Prepare(ICommand command, HashSet<CommandService.CombinedCommands> path = null)
        {
            if (command is IGraphCommand scoped && scoped.Target != Graph)
                throw new InvalidOperationException("命令属于其他图。");
            if (!(command is CommandService.CombinedCommands combined)) return command;
            path ??= new HashSet<CommandService.CombinedCommands>();
            if (path.Count >= 256 || !path.Add(combined)) throw new InvalidOperationException("组合命令存在循环或嵌套过深。");
            var snapshot = new CommandService.CombinedCommands();
            foreach (var child in combined.Commands)
                if (child != null) snapshot.Add(Prepare(child, path));
            path.Remove(combined);
            return snapshot;
        }

        public CommandResult Execute(ICommand command)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            if (IsApplying || gesture != null) return Fail("请先结束当前编辑。");
            ICommand prepared = null;
            var result = Run(() =>
            {
                prepared = Prepare(command);
                return prepared.Execute();
            });
            if (result.IsFailure)
            {
                if (group != null)
                {
                    var rollback = group.Cancel();
                    if (rollback.IsFailure) return rollback;
                }
                return result;
            }
            if (command is GraphEditCommand change && !change.HasChanges) return result;
            if (command is ChangeGroupCommand membership && !membership.HasChanges) return result;
            if (group == null) return Register(prepared, command.Description);
            group.Commands.Add(prepared);
            Notify(GraphEditAction.Preview, group.Name);
            return result;
        }

        public GraphEditResult Execute(GraphEdit edit) => Execute(new[] { edit });
        public GraphEditResult Execute(IReadOnlyList<GraphEdit> edits, Func<BaseGraphProcessor,GraphReport> validate = null)
        {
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
            var before = GraphWorkflow.Inspect(Graph);
            if (!before.IsValid) return new GraphEditResult { Report = before };
            if (edits != null && edits.Any(e => e != null && !e.Matches(Graph)))
            {
                before.Error("InvalidEdit", "编辑目标已失效或属于其他图。");
                return new GraphEditResult { Report = before };
            }
            var copy = (BaseGraphProcessor)ViewModelFactory.ProduceViewModel(GraphRuntimeUtil.Clone(Graph.Model));
            if (edits != null && edits.Any(e => e?.preparedNode != null || e?.preparedEdge != null))
                throw new ArgumentException("预览不能引用活动处理器。");
            var command = new GraphEditCommand(copy, edits, (copy as IGraphProfile)?.Registry, validate, false);
            command.Execute();
            if (command.Result.Graph != null) command.Result.Diff = GraphDiff.Between(before, GraphWorkflow.Inspect(copy));
            return command.Result;
        }

        public CommandResult Undo() => Navigate(false);
        public CommandResult Redo() => Navigate(true);
        private CommandResult Navigate(bool redo)
        {
            if (IsEditing || IsApplying) return Fail("请先结束当前编辑。");
            if (redo ? !CanRedo : !CanUndo) return CommandResult.Success();
            var name = redo ? RedoDescription : UndoDescription;
            var result = Run(() => redo ? history.Redo() : history.Undo());
            if (result.IsSuccess) Notify(redo ? GraphEditAction.Redo : GraphEditAction.Undo, name);
            return result;
        }

        public IGraphEditScope BeginGroup(string name)
        {
            RequireIdle();
            var scope = group = new Group(this, name);
            HistoryChanged?.Invoke();
            return scope;
        }

        private sealed class Group : IGraphEditScope
        {
            internal readonly CommandService.CombinedCommands Commands = new CommandService.CombinedCommands();
            internal readonly string Name;
            private readonly GraphEditSession owner;
            internal Group(GraphEditSession owner, string name) { this.owner = owner; Name = name; }
            public CommandResult Commit()
            {
                if (owner.group != this || owner.IsApplying) return Fail("分组已结束或正在执行。");
                owner.group = null;
                if (Commands.CommandCount > 0) return owner.Register(Commands, Name);
                owner.HistoryChanged?.Invoke();
                return CommandResult.Success();
            }
            public CommandResult Cancel()
            {
                if (owner.group != this || owner.IsApplying) return Fail("分组已结束或正在执行。");
                var result = owner.Run(((ICommand)Commands).Undo);
                if (result.IsSuccess) owner.group = null;
                owner.Notify(GraphEditAction.Cancel, Name);
                return result;
            }
            public void Dispose()
            {
                if (owner.group == this && Cancel().IsFailure) throw new InvalidOperationException("撤销编辑分组失败。");
            }
        }

        bool ICommandService.CanUndo() => CanUndo;
        bool ICommandService.CanRedo() => CanRedo;
        void ICommandService.BeginGroup() => BeginGroup("组合编辑");
        void ICommandService.EndGroup() => (group ?? throw new InvalidOperationException("没有编辑分组。")).Commit();
        void ICommandService.Clear() => ClearHistory();
        IEnumerable<string> ICommandService.GetUndoDescriptions() => history.GetUndoDescriptions();
        IEnumerable<string> ICommandService.GetRedoDescriptions() => history.GetRedoDescriptions();
        CommandResult ICommandService.Execute(Action execute, Action undo, string description) => Execute(new CommandService.ActionCommand(execute, undo, description));
    }
}
