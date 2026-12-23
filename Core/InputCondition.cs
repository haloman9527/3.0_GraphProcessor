using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    public enum ConditionState { Inactive, Active, Runtime, Error }

    // 声明只持有端口名和谓词。预览值属于节点实例，不写入定义或模型。
    public sealed class InputCondition
    {
        public readonly string Input;
        private readonly Type type;
        private readonly Func<object, bool> predicate;

        private InputCondition(string input, Type type, Func<object, bool> predicate)
        {
            Input = input;
            this.type = type;
            this.predicate = predicate;
        }

        internal static InputCondition Create<T>(string input, Func<T, bool> predicate)
        {
            if (string.IsNullOrWhiteSpace(input)) throw new ArgumentException("请指定条件输入端口。");
            if (predicate == null) throw new ArgumentNullException(nameof(predicate));
            return new InputCondition(input, typeof(T), value => predicate((T)value));
        }

        internal void Validate(IReadOnlyList<NodePortDefinition> ports, string target)
        {
            var source = ports.FirstOrDefault(p => p.Id == Input);
            if (source == null || !source.Direction.IsInput() || source.IsExecution || source.Repeatable ||
                source.Capacity != BasePort.Capacity.Single || source.ValueType != type || source.TypeGroup != null)
                throw new ArgumentException($"条件来源 {Input} 必须是单连接的 {type.Name} 数据输入。");
            var visited = new HashSet<string>();
            if (target != null) visited.Add(target);
            while (source != null)
            {
                if (!visited.Add(source.Id)) throw new ArgumentException($"条件输入 {Input} 存在循环依赖。");
                if (source.InputCondition == null) break;
                var next = source.InputCondition.Input;
                source = ports.FirstOrDefault(p => p.Id == next);
            }
        }

        public bool Test(object value) => predicate(value);
        internal ConditionState Preview(BaseNodeProcessor node, out string error)
        {
            error = null;
            try
            {
                var input = node.GetPort(Input);
                if (input == null) throw new InvalidOperationException($"条件输入 {Input} 已移除");
                var state = input.Condition;
                if (state != ConditionState.Active)
                {
                    error = input.ConditionError;
                    return state;
                }
                state = input.ConditionValue(out var value, out error);
                if (state != ConditionState.Active) return state;
                return Test(value) ? ConditionState.Active : ConditionState.Inactive;
            }
            catch (Exception ex)
            {
                error = $"条件输入 {Input} 求值失败，{ex.GetBaseException().Message}";
                return ConditionState.Error;
            }
        }
    }

    public sealed partial class NodeBuilder<TNode>
    {
        public NodeBuilder<TNode> WhenInput<T>(string input, Func<T, bool> predicate)
        {
            if (ports.Count == 0 || ports.Last().Condition != null || ports.Last().InputCondition != null)
                throw new ArgumentException("请在端口声明后指定一个条件。");
            ports.Last().InputCondition = InputCondition.Create(input, predicate);
            return this;
        }
    }

    public partial class PortProcessor
    {
        // 空值也可能是合法输入。仅缓存连接值，未连接时直接读取本地默认值。
        private bool readingCondition, conditionCached;
        private ConditionState conditionState;
        private object conditionValue;
        private string conditionFailure;
        internal void InvalidateConditionValue()
        {
            conditionCached = false;
            conditionValue = null;
            conditionFailure = null;
        }
        internal ConditionState ConditionValue(out object value, out string error)
        {
            value = null;
            error = null;
            if (readingCondition) throw new InvalidOperationException("条件输入循环依赖");
            if (Connections.Count == 0)
            {
                if (ValueMode != PortValueMode.InputDefault) return ConditionState.Runtime;
                if (BoundParameter == null) throw new InvalidOperationException("默认参数绑定无效");
                value = BoundParameter.Read(Owner.Model);
                return ConditionState.Active;
            }
            var session = Owner.Owner == null ? null : GraphEditSession.Find(Owner.Owner.Model);
            if (!conditionCached || session == null || session.IsApplying)
            {
                readingCondition = true;
                InvalidateConditionValue();
                conditionState = ConditionState.Runtime;
                try
                {
                    var context = Owner.Owner?.ConditionPreview();
                    if (context != null)
                    {
                        conditionState = context.ReadCondition(this, out conditionValue);
                        if (conditionState == ConditionState.Error) conditionFailure = context.LastError;
                    }
                    conditionCached = session != null && !session.IsApplying;
                }
                finally { readingCondition = false; }
            }
            value = conditionValue;
            error = conditionFailure;
            return conditionState;
        }
        public InputCondition ConditionInput => Template?.InputCondition;
    }

    public partial class BaseNodeProcessor
    {
        internal void InvalidateConditions()
        {
            if (Definition?.HasInputConditions != true) return;
            foreach (var input in InPorts) input.InvalidateConditionValue();
        }
    }

    public partial class BaseGraphProcessor
    {
        // 先使所有受影响的输入缓存失效，再按需读取，避免分支合流时读到旧值。
        private bool refreshingConditions;
        private IGraphValuePreview refreshPreview;
        internal IGraphValuePreview ConditionPreview() => HasUnresolvedIssues ? null : refreshingConditions
            ? refreshPreview ??= GraphValuePreview.Create(this) : GraphValuePreview.Create(this);
        internal void RefreshInputConditions(GraphChangeSet change)
        {
            refreshingConditions = true;
            try { RefreshAffectedConditions(change); }
            finally { refreshingConditions = false; refreshPreview = null; }
        }

        private void RefreshAffectedConditions(GraphChangeSet change)
        {
            if (change.FullRefresh)
            {
                foreach (var node in Nodes.Values) node.InvalidateConditions();
                foreach (var node in Nodes.Values) node.RefreshConditions();
                return;
            }
            foreach (var id in change.AffectedNodes) if (Nodes.TryGetValue(id, out var node)) node.InvalidateConditions();
            foreach (var id in change.AffectedNodes) if (Nodes.TryGetValue(id, out var node)) node.RefreshConditions();
        }
    }
}
