using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    public sealed partial class GraphEvaluationContext : IGraphValuePreview
    {
        private HashSet<PortProcessor> checkingConditions;

        // 条件关闭是正常分支。只有真正缺失或无法计算的值才进入错误诊断。
        public ConditionState ReadCondition(PortProcessor input, out object value)
        {
            var failures = m_Failures;
            var blocked = runtimeDependencies;
            if (TryReadCore(input, out value, true)) return ConditionState.Active;
            if (runtimeDependencies != blocked) return ConditionState.Runtime;
            return failures == m_Failures ? ConditionState.Inactive : ConditionState.Error;
        }

        public bool IsPortActive(PortProcessor port)
        {
            if (port == null) throw new ArgumentNullException(nameof(port));
            using var scope = EnterRead();
            var node = port.Owner;
            if (node == null || node.IsDetached || node.GetPort(port.Name) != port ||
                node.Owner != null && (!node.Owner.Nodes.TryGetValue(node.ID, out var active) || active != node))
                return Fail(port, "节点或端口已移除");
            if (port.IsPlaceholder) return Fail(port, "端口声明不可用");
            var condition = port.ConditionInput;
            if (condition == null)
            {
                if (!port.IsConditional) return true;
                var state = port.Condition;
                return state == ConditionState.Error ? Fail(port, port.ConditionError) : state == ConditionState.Active;
            }
            checkingConditions ??= new HashSet<PortProcessor>();
            if (checkingConditions.Count >= 128 || !checkingConditions.Add(port)) return Fail(port, "检测到条件端口循环依赖或嵌套过深");
            try
            {
                var input = port.Owner.GetPort(condition.Input);
                if (input == null) return Fail(port, "条件输入已移除");
                return ReadCondition(input, out var value) == ConditionState.Active && condition.Test(value);
            }
            catch (Exception e) { return Fail(port, "条件求值失败，" + e.GetBaseException().Message); }
            finally { checkingConditions.Remove(port); }
        }
    }
}
