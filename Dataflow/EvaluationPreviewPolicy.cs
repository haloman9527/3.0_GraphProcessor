namespace Atom.GraphProcessor
{
    internal static class EvaluationPreviewPolicy
    {
        internal static string BlockReason(PortProcessor source, EvaluationPolicy policy)
        {
            if (source.Owner is ISubGraphCall) return "编辑预览不执行子图";
            if (source.IsExecution || source.ValueMode != PortValueMode.OutputComputed && source.ValueMode != PortValueMode.OutputConstant)
                return "此输出未声明为可预览";
            if (policy == EvaluationPolicy.PerCall || policy == EvaluationPolicy.PerRound)
                return "编辑预览不执行按轮或按调用采样的节点";
            if (policy != EvaluationPolicy.Pure && !(source.Owner is GraphVariableProcessor) &&
                !(source.ValueMode == PortValueMode.OutputConstant && source.BoundParameter != null))
                return "未声明为纯函数的输出仅在运行时执行";
            return null;
        }
    }
}
