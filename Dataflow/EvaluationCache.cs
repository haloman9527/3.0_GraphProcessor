using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    internal sealed class EvaluationCache
    {
        private readonly Dictionary<PortProcessor, object> m_Values = new Dictionary<PortProcessor, object>();
        private readonly Dictionary<PortProcessor, object> callValues = new Dictionary<PortProcessor, object>();
        private int callDepth;
        private long callId;
        internal bool InCall => callDepth != 0;
        internal long CallId => callId;
        internal int Hits { get; private set; }
        // 一个根调用可读取多个输出。嵌套的工作流沿用外层边界，未显式分组的根读取独立计次。
        internal IDisposable BeginCall()
        {
            if (callDepth++ == 0) NextCall();
            return new CallScope(this);
        }

        private sealed class CallScope : IDisposable
        {
            private EvaluationCache context;
            internal CallScope(EvaluationCache context) => this.context = context;
            public void Dispose()
            {
                if (context == null) return;
                context.callDepth--;
                context = null;
            }
        }

        private void NextCall()
        {
            callId++;
            callValues.Clear();
        }

        // 热路径使用值类型作用域，避免每次独立读取都分配一个对象。
        internal readonly struct ReadScope : IDisposable
        {
            private readonly EvaluationCache context;
            internal ReadScope(EvaluationCache context)
            {
                this.context = context;
                context.callDepth++;
                context.NextCall();
            }
            public void Dispose()
            {
                if (context != null) context.callDepth--;
            }
        }

        internal ReadScope EnterRead() => InCall ? default : new ReadScope(this);
        internal void Invalidate(BaseGraphProcessor graph, GraphChangeSet change)
        {
            foreach (var id in change.AffectedNodes)
                if (graph.Nodes.TryGetValue(id, out var node))
                    foreach (var port in node.OutPorts) m_Values.Remove(port);
        }

        internal bool TryGet(PortProcessor source, EvaluationPolicy policy, out object value)
        {
            value = null;
            if (policy == EvaluationPolicy.Auto) return false;
            var values = policy == EvaluationPolicy.PerCall ? callValues : m_Values;
            if (!values.TryGetValue(source, out value)) return false;
            Hits++;
            return true;
        }

        internal void Store<T>(PortProcessor source, EvaluationPolicy policy, T value, bool pureInputs)
        {
            if (policy == EvaluationPolicy.PerCall) callValues[source] = value;
            else if (policy == EvaluationPolicy.PerRound || policy == EvaluationPolicy.Pure && pureInputs) m_Values[source] = value;
        }

        internal void Reset()
        {
            callValues.Clear();
            m_Values.Clear();
            Hits = 0;
        }
    }
}
