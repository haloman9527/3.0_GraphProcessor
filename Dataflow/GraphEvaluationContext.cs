using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    [Serializable]
    public sealed class GraphTraceEntry
    {
        public string node, port, action, value;
    }

    // 每轮输入保持不变，多个根节点共享同一上下文。修改图或输入后调用 BeginRound。
    public sealed class GraphEvaluationContext
    {
        // 仅同步调用旧版 GetValue 接口时桥接上下文，迭代器挂起期间不会持有它。
        [ThreadStatic] private static GraphEvaluationContext s_Current;
        internal static GraphEvaluationContext Current => s_Current;

        private readonly HashSet<PortProcessor> m_Visiting = new HashSet<PortProcessor>();
        private readonly Dictionary<PortProcessor, object> m_Values = new Dictionary<PortProcessor, object>();
        private int m_Failures;
        private int m_ImpureReads;

        public List<GraphTraceEntry> Trace { get; private set; }
        public bool TraceTruncated { get; private set; }
        public void EnableTrace() => Trace = new List<GraphTraceEntry>();

        private void Record(PortProcessor port, string action, object value)
        {
            if (Trace == null) return;
            if (Trace.Count >= 4096) { TraceTruncated = true; return; }
            Trace.Add(new GraphTraceEntry { node = GraphWorkflow.Id(port.Owner.ID), port = port.Name,
                action = action, value = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) });
        }

        public string LastError { get; private set; }
        public int CacheHits { get; private set; }

        public void BeginRound()
        {
            if (m_Visiting.Count != 0)
                throw new InvalidOperationException("求值期间不能重置上下文。");

            Trace?.Clear();
            TraceTruncated = false;
            m_Values.Clear();
            m_Failures = 0;
            m_ImpureReads = 0;
            CacheHits = 0;
            LastError = null;
        }

        public bool TryRead<T>(PortProcessor port, out T value)
        {
            if (port == null)
                throw new ArgumentNullException(nameof(port));

            value = default;
            if (m_Visiting.Count == 0)
                LastError = null;
            if (port.Capacity == BasePort.Capacity.Single && port.Connections.Count > 1)
                return Fail(port, "单连接端口存在多个来源");

            for (int i = 0; i < port.Connections.Count; i++)
            {
                var source = port.Direction.IsInput() ? port.Connections[i].FromPort : port.Connections[i].ToPort;
                if (CanRead<T>(source))
                    return TryEvaluate(source, out value);
            }

            return Fail(port, port.Connections.Count == 0 ? "缺少输入连接" : $"缺少 {typeof(T).Name} 取值接口");
        }

        internal static bool CanRead<T>(PortProcessor source)
        {
            return source.Owner is IGetPortValue<T> || source.Owner is IGetPortValue;
        }

        internal bool TryEvaluate<T>(PortProcessor source, out T value)
        {
            value = default;
            var cacheable = source is DataflowPort output && output.CachePerEvaluation && output.Direction.IsOutput();
            if (cacheable && m_Values.TryGetValue(source, out var cached))
            {
                if (!TryCast(cached, out value))
                    return Fail(source, $"缓存值无法转换为 {typeof(T).Name}");
                CacheHits++;
                Record(source, "cache", cached);
                return true;
            }

            // 限制同步调用深度，外部图过深时返回诊断，避免耗尽进程栈。
            if (m_Visiting.Count >= 256)
                return Fail(source, "同步求值深度超过 256 层");
            if (!m_Visiting.Add(source))
                return Fail(source, "检测到循环求值");

            var previous = s_Current;
            s_Current = this;
            try
            {
                // 任一上游取值失败或具有副作用时，整条依赖链都不能缓存。
                var failures = m_Failures;
                var impureReads = m_ImpureReads;
                if (!cacheable)
                    m_ImpureReads++;

                if (source.Owner is IGetPortValue<T> typed)
                    value = typed.GetValue(source.Name);
                else if (!TryCast(((IGetPortValue)source.Owner).GetValue(source.Name), out value))
                    return Fail(source, $"输出值无法转换为 {typeof(T).Name}");

                if (m_Failures != failures)
                {
                    value = default;
                    return false;
                }

                if (m_ImpureReads == impureReads)
                    m_Values[source] = value;
                if (Trace != null) Record(source, "evaluate", value);
                return true;
            }
            finally
            {
                s_Current = previous;
                m_Visiting.Remove(source);
            }
        }

        private static bool TryCast<T>(object raw, out T value)
        {
            if (raw is T typed)
            {
                value = typed;
                return true;
            }

            value = default;
            return raw == null && default(T) is null;
        }

        private bool Fail(PortProcessor port, string reason)
        {
            m_Failures++;
            Record(port, "error", reason);
            LastError = $"[GraphProcessor] 节点 {port.Owner?.ID} 端口 {port.Name}，{reason}。";
            return false;
        }
    }
}
