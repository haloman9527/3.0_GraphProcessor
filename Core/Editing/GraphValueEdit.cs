using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace Atom.GraphProcessor
{
    public interface IValueSnapshot<T>
    {
        T Capture(T value);
        T Restore(T snapshot);
    }

    public interface IGraphValueEdit<T> : IGraphEditScope
    {
        CommandResult Update(T value);
    }

    public sealed partial class GraphEditSession
    {
        private sealed class Snapshot<T> : IValueSnapshot<T>
        {
            internal static readonly Snapshot<T> Default = new Snapshot<T>();
            public T Capture(T value) => (T)GraphRuntimeUtil.CloneValue(value);
            public T Restore(T snapshot) => Capture(snapshot);
        }

        private BaseNodeProcessor Resolve(BaseNode model)
        {
            if (model == null || !Graph.Nodes.TryGetValue(model.id, out var node) || node.Model != model)
                throw new ArgumentException("目标节点不属于当前文档。");
            return node;
        }

        // 只接受从参数出发的成员链。逐层回写结构体，重做时重新解析父对象。
        private ValueCommand<T> Property<TNode,T>(TNode model, Expression<Func<TNode,T>> select, IValueSnapshot<T> snapshot)
            where TNode : BaseNode
        {
            var node = Resolve(model);
            var path = new Stack<MemberInfo>();
            Expression current = select.Body;
            while (current is MemberExpression member)
            {
                path.Push(member.Member);
                current = member.Expression;
            }
            if (current != select.Parameters[0] || path.Count == 0 || path.Peek().DeclaringType == typeof(BaseNode))
                throw new ArgumentException("请选择节点业务属性，不能编辑 ID、位置或外部对象。");
            var chain = path.ToArray();
            for (int i = 0; i < chain.Length; i++)
            {
                var field = chain[i] as FieldInfo;
                var property = chain[i] as PropertyInfo;
                var type = field?.FieldType ?? property.PropertyType;
                if ((i == chain.Length - 1 || type.IsValueType) && (field?.IsInitOnly == true || property?.CanWrite == false))
                    throw new ArgumentException($"成员 {chain[i].Name} 不可写。");
#if UNITY_5_3_OR_NEWER
                if (i < chain.Length - 1 && typeof(UnityEngine.Object).IsAssignableFrom(type))
                    throw new ArgumentException("只允许替换外部资源引用。");
#endif
            }
            object Get(object target, MemberInfo m) => m is FieldInfo f ? f.GetValue(target) : ((PropertyInfo)m).GetValue(target);
            void Write(object target, int index, object value)
            {
                var member = chain[index];
                if (index + 1 < chain.Length)
                {
                    var child = Get(target, member) ?? throw new InvalidOperationException($"成员 {member.Name} 为空。");
                    Write(child, index + 1, value);
                    if (!child.GetType().IsValueType) return;
                    value = child;
                }
                if (member is FieldInfo field) field.SetValue(target, value);
                else ((PropertyInfo)member).SetValue(target, value);
            }
            T Read()
            {
                object v = model;
                foreach (var member in chain) v = Get(v, member);
                return (T)v;
            }
            var name = string.Join(".", chain.Select(m => m.Name));
            var parameter = (Graph as IGraphProfile)?.Registry.Find(model.GetType())?.Find(name);
            if (parameter != null && parameter.ValueType == typeof(T))
                return new ValueCommand<T>(this, model, name, () => (T)parameter.Read(model), v => node.SetParameter(parameter, v), snapshot);
            return new ValueCommand<T>(this, model, name, Read, v => { Write(model, 0, v); node.OnParameterChanged(name); }, snapshot);
        }

        public CommandResult SetValue<TNode,T>(TNode model, Expression<Func<TNode,T>> select, T value, IValueSnapshot<T> snapshot = null)
            where TNode : BaseNode => Property(model, select, snapshot).Set(value);

        public IGraphValueEdit<T> BeginValueEdit<TNode,T>(TNode model, Expression<Func<TNode,T>> select, IValueSnapshot<T> snapshot = null)
            where TNode : BaseNode => Property(model, select, snapshot).Begin();

        public IGraphValueEdit<object> BeginVariableEdit(string id)
        {
            GraphVariable ResolveVariable() => GraphVariables.Find(Graph, id) ?? throw new ArgumentException("变量已移除。");
            // 撤销改名或修改属性后，变量实例可能已替换。始终按稳定 ID 解析。
            return new ValueCommand<object>(this, null, "修改变量 · " + ResolveVariable().name,
                () => ResolveVariable().Value, value => ResolveVariable().Value = value, null).Begin();
        }

        public IGraphValueEdit<object> BeginParameterEdit(BaseNodeProcessor node, string name)
        {
            if (Resolve(node.Model) != node) throw new ArgumentException("目标处理器已失效。");
            var p = (Graph as IGraphProfile)?.Registry.Find(node.ModelType)?.Find(name) ?? throw new ArgumentException("参数未注册。");
            return new ValueCommand<object>(this, node.Model, name, () => p.Read(node.Model), v => node.SetParameter(p, v), null).Begin();
        }

        // 修改的是独立副本。回调结束后只保留集合前后值，不保留调用方或控件。
        public CommandResult EditCollection<TNode,T>(TNode model, Expression<Func<TNode,T>> select, Action<T> edit, IValueSnapshot<T> snapshot = null)
            where TNode : BaseNode where T : class, System.Collections.IEnumerable
        {
            var command = Property(model, select, snapshot);
            var copy = command.CopyCurrent();
            edit(copy);
            return command.Set(copy);
        }

        private sealed class ValueCommand<T> : IGraphCommand, IGraphValueEdit<T>
        {
            private readonly GraphEditSession owner;
            public BaseGraphProcessor Target => owner.Graph;
            private readonly BaseNode model;
            private readonly Func<T> read;
            private readonly Action<T> write;
            private readonly IValueSnapshot<T> snapshot;
            private readonly T before;
            private T after;
            private bool touched;
            public string Description { get; }
            internal ValueCommand(GraphEditSession owner, BaseNode model, string name, Func<T> read, Action<T> write, IValueSnapshot<T> snapshot)
            {
                this.owner = owner;
                this.model = model;
                this.read = read;
                this.write = write;
                this.snapshot = snapshot ?? Snapshot<T>.Default;
                Description = model == null ? name : $"修改 #{model.id} · {name}";
                before = this.snapshot.Capture(read());
            }
            internal T CopyCurrent() => snapshot.Restore(before);
            internal CommandResult Set(T value)
            {
                if (EqualityComparer<T>.Default.Equals(read(), value)) return CommandResult.Success();
                after = snapshot.Capture(value);
                return owner.Execute(this);
            }
            private CommandResult Apply(T value)
            {
                if (model != null) owner.Resolve(model);
                var previous = snapshot.Capture(read());
                try { write(snapshot.Restore(value)); }
                catch
                {
                    write(snapshot.Restore(previous));
                    throw;
                }
                return CommandResult.Success();
            }
            CommandResult ICommand.Execute() => Apply(after);
            CommandResult ICommand.Undo() => Apply(before);
            internal IGraphValueEdit<T> Begin()
            {
                owner.RequireIdle();
                owner.gesture = this;
                owner.HistoryChanged?.Invoke();
                return this;
            }
            public CommandResult Update(T value)
            {
                if (owner.gesture != this || owner.IsApplying) return Fail("连续修改已结束或正在执行。");
                if (EqualityComparer<T>.Default.Equals(read(), value)) return CommandResult.Success();
                var result = owner.Run(() => Apply(value));
                if (result.IsSuccess)
                {
                    touched = true;
                    owner.previewDirty = !EqualityComparer<T>.Default.Equals(before, read());
                    owner.Notify(GraphEditAction.Preview, Description);
                }
                return result;
            }
            public CommandResult Commit()
            {
                if (owner.gesture != this || owner.IsApplying) return Fail("连续修改已结束或正在执行。");
                if (!touched || EqualityComparer<T>.Default.Equals(before, read())) return Cancel();
                after = snapshot.Capture(read());
                owner.gesture = null;
                owner.previewDirty = false;
                return owner.Register(this, Description);
            }
            public CommandResult Cancel()
            {
                if (owner.gesture != this || owner.IsApplying) return Fail("连续修改已结束或正在执行。");
                var result = touched ? owner.Run(() => Apply(before)) : CommandResult.Success();
                if (result.IsSuccess)
                {
                    owner.gesture = null;
                    owner.previewDirty = false;
                    owner.Notify(GraphEditAction.Cancel, Description);
                }
                return result;
            }
            public void Dispose()
            {
                if (owner.gesture == this && Cancel().IsFailure) throw new InvalidOperationException("取消连续修改失败。");
            }
        }
    }
}
