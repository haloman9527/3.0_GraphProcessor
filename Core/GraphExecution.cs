using System;

namespace Atom.GraphProcessor
{
    // 业务执行器可以直接发布事件，不要求实现数据流取值接口。
    public interface IGraphExecutionSink
    {
        void Record(long? node, string action, string port, object value, string path = null, long? root = null);
        void CacheHits(int count);
    }

    public interface IGraphExecutionSource
    {
        IDisposable Observe(IGraphExecutionSink sink);
    }

    public interface IGraphValuePreview
    {
        bool TryPreview(PortProcessor output, out object value);
        string LastError { get; }
        bool PreviewRequiresRuntime { get; }
        void InvalidatePreview(BaseGraphProcessor graph, GraphChangeSet change);
        ConditionState ReadCondition(PortProcessor input, out object value);
    }

    public static class GraphValuePreview
    {
        public static IGraphValuePreview Create(BaseGraphProcessor graph) =>
            GraphCapabilities.Get<Func<IGraphValuePreview>>(graph)?.Invoke();
    }

    public interface ISubGraphCall
    {
        object TargetIdentity { get; }
        BaseGraphProcessor CreateInvocation();
        EvaluationPolicy Policy { get; }
    }
}
