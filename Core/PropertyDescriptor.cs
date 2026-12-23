using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    // 注册后只读。可见性和启用条件是界面策略，范围和校验规则适用于所有写入入口。
    public sealed class PropertyDescriptor
    {
        public static PropertyDescriptor Default { get; } = new PropertyDescriptor();
        public string Group { get; internal set; }
        public int Order { get; internal set; }
        public string Tooltip { get; internal set; }
        public double? Minimum { get; internal set; }
        public double? Maximum { get; internal set; }
        public double? Step { get; internal set; }
        public int? Precision { get; internal set; }
        public bool Multiline { get; internal set; }
        internal Func<GraphNodeData, bool> Visible, Enabled;
        internal InputCondition VisibleInput, EnabledInput;
        public bool HasInputConditions => VisibleInput != null || EnabledInput != null;
        public ConditionState Visibility(BaseNodeProcessor node) => Visibility(node, out _);
        public ConditionState Availability(BaseNodeProcessor node) => Availability(node, out _);
        public ConditionState Visibility(BaseNodeProcessor node, out string error) => Check(node, Visible, VisibleInput, out error);
        public ConditionState Availability(BaseNodeProcessor node, out string error) => Check(node, Enabled, EnabledInput, out error);
        private static ConditionState Check(BaseNodeProcessor node, Func<GraphNodeData, bool> local, InputCondition input, out string error)
        {
            error = null;
            try
            {
                if (local?.Invoke(node.Model) == false) return ConditionState.Inactive;
                return input == null ? ConditionState.Active : input.Preview(node, out error);
            }
            catch (Exception ex)
            {
                error = "属性条件求值失败，" + ex.GetBaseException().Message;
                return ConditionState.Error;
            }
        }
        internal Action<object> Validate;
        internal PropertyDescriptor() { }
        public bool IsVisible(GraphNodeData model) => Visible?.Invoke(model) ?? true;
        public bool IsEnabled(GraphNodeData model) => Enabled?.Invoke(model) ?? true;
    }

    public sealed class PropertyBuilder<TNode, T> where TNode : GraphNodeData
    {
        private readonly PropertyDescriptor options = new PropertyDescriptor();
        private Action<object> checks;
        private bool hasMin, hasMax;
        private T min, max;
        internal PropertyBuilder() { }
        public PropertyBuilder<TNode, T> Group(string name) { options.Group = name; return this; }
        public PropertyBuilder<TNode, T> Order(int index) { options.Order = index; return this; }
        public PropertyBuilder<TNode, T> Tooltip(string text) { options.Tooltip = text; return this; }
        public PropertyBuilder<TNode, T> VisibleWhen(Func<TNode, bool> condition)
        {
            if (condition == null) throw new ArgumentNullException(nameof(condition));
            options.Visible = n => condition((TNode)n);
            return this;
        }
        public PropertyBuilder<TNode, T> EnabledWhen(Func<TNode, bool> condition)
        {
            if (condition == null) throw new ArgumentNullException(nameof(condition));
            options.Enabled = n => condition((TNode)n);
            return this;
        }
        public PropertyBuilder<TNode, T> VisibleWhenInput<TInput>(string input, Func<TInput, bool> condition)
        {
            if (options.VisibleInput != null) throw new ArgumentException("已声明属性显示条件。");
            options.VisibleInput = InputCondition.Create(input, condition);
            return this;
        }
        public PropertyBuilder<TNode, T> EnabledWhenInput<TInput>(string input, Func<TInput, bool> condition)
        {
            if (options.EnabledInput != null) throw new ArgumentException("已声明属性启用条件。");
            options.EnabledInput = InputCondition.Create(input, condition);
            return this;
        }
        public PropertyBuilder<TNode, T> Multiline()
        {
            if (typeof(T) != typeof(string)) throw new ArgumentException("多行编辑只支持字符串。");
            options.Multiline = true;
            return this;
        }
        private static double Number(T value)
        {
            if (typeof(T) != typeof(int) && typeof(T) != typeof(long) && typeof(T) != typeof(float) && typeof(T) != typeof(double))
                throw new ArgumentException("范围只支持数值属性。");
            double result = Convert.ToDouble(value);
            if (double.IsNaN(result) || double.IsInfinity(result)) throw new ArgumentException("范围必须是有限数值。");
            return result;
        }
        public PropertyBuilder<TNode, T> Min(T value) { options.Minimum = Number(value); min = value; hasMin = true; return this; }
        public PropertyBuilder<TNode, T> Max(T value) { options.Maximum = Number(value); max = value; hasMax = true; return this; }
        public PropertyBuilder<TNode, T> Range(T lower, T upper) => Min(lower).Max(upper);
        public PropertyBuilder<TNode, T> Step(double value)
        {
            if ((typeof(T) != typeof(int) && typeof(T) != typeof(float) && typeof(T) != typeof(double)) || !(value > 0) || double.IsInfinity(value))
                throw new ArgumentException("拖动步长只适用于 int、float、double，且必须是有限正数。");
            options.Step = value;
            return this;
        }
        public PropertyBuilder<TNode, T> Precision(int digits)
        {
            if ((typeof(T) != typeof(float) && typeof(T) != typeof(double)) || digits < 0 || digits > 15)
                throw new ArgumentException("小数精度只适用于浮点数，范围为 0 到 15。");
            options.Precision = digits;
            return this;
        }
        public PropertyBuilder<TNode, T> Validate(Func<T, bool> predicate, string message)
        {
            if (predicate == null) throw new ArgumentNullException(nameof(predicate));
            if (string.IsNullOrWhiteSpace(message)) throw new ArgumentException("请提供校验失败原因。");
            checks += value => { if (!predicate((T)value)) throw new ArgumentException(message); };
            return this;
        }
        internal PropertyDescriptor Build(string label)
        {
            // 保存精确的类型边界。long 转成 double 后比较会丢失低位。
            var comparer = Comparer<T>.Default;
            var lower = min;
            var upper = max;
            if (hasMin && hasMax && comparer.Compare(lower, upper) > 0) throw new ArgumentException($"{label} 的最小值超过最大值。");
            var result = new PropertyDescriptor { Group = options.Group, Order = options.Order, Tooltip = options.Tooltip,
                Minimum = options.Minimum, Maximum = options.Maximum, Step = options.Step, Precision = options.Precision,
                Multiline = options.Multiline, Visible = options.Visible, Enabled = options.Enabled,
                VisibleInput = options.VisibleInput, EnabledInput = options.EnabledInput };
            if (hasMin) result.Validate += v => { if (comparer.Compare((T)v, lower) < 0) throw new ArgumentException($"{label} 不能小于 {lower}。"); };
            if (hasMax) result.Validate += v => { if (comparer.Compare((T)v, upper) > 0) throw new ArgumentException($"{label} 不能大于 {upper}。"); };
            result.Validate += checks;
            return result;
        }
    }
}
