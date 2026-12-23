using System;

namespace Atom.GraphProcessor
{
    public sealed partial class GraphEvaluationContext : IGraphExecutionSource
    {
        private sealed class Observation : IDisposable
        {
            private GraphEvaluationContext context;
            private readonly int initialHits;
            internal Observation(GraphEvaluationContext context, IGraphExecutionSink sink)
            {
                this.context = context;
                initialHits = context.CacheHits;
                context.trace.Sink = sink;
            }
            public void Dispose()
            {
                if (context == null) return;
                var sink = context.trace.Sink;
                int hits = context.CacheHits - initialHits;
                context.trace.Sink = null;
                context = null;
                sink.CacheHits(hits);
            }
        }

        public IDisposable Observe(IGraphExecutionSink sink)
        {
            if (preview || trace.Sink != null || m_Visiting.Count != 0) throw new InvalidOperationException("请在空闲的运行上下文中采集。");
            return new Observation(this, sink ?? throw new ArgumentNullException(nameof(sink)));
        }

        public void DebugOutput(long? node, string port, object value) => trace.Add(node, "output", port, value);
        public void DebugError(long? node, string port, string message) => trace.Add(node, "error", port, message);
    }
}
