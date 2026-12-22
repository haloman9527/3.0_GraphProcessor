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
        private readonly Dictionary<(BaseGraphProcessor, string), object> variables = new Dictionary<(BaseGraphProcessor, string), object>();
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

        // 只记录本次修改的变量，保留失败时的诊断和追踪供调用方检查。
        private VariableTransaction transaction;
        public VariableTransaction BeginVariableTransaction()
        {
            if (transaction != null || m_Visiting.Count != 0 || preview)
                throw new InvalidOperationException("当前无法开始变量事务。");
            return transaction = new VariableTransaction(this);
        }

        public sealed class VariableTransaction : IDisposable
        {
            private GraphEvaluationContext context;
            private readonly Dictionary<(BaseGraphProcessor, string), object> original = new Dictionary<(BaseGraphProcessor, string), object>();
            internal VariableTransaction(GraphEvaluationContext owner) => context = owner;
            internal void Capture((BaseGraphProcessor, string) key)
            {
                if (!original.ContainsKey(key)) original.Add(key, context.variables.TryGetValue(key, out var value) ? value : null);
            }
            public void Commit()
            {
                if (context == null) throw new InvalidOperationException("事务已结束。");
                context.transaction = null;
                context = null;
            }
            public void Dispose()
            {
                if (context == null) return;
                foreach (var entry in original)
                {
                    // 变量只接受非空的强类型值，空值代表此前未被本轮覆盖。
                    if (entry.Value == null) context.variables.Remove(entry.Key);
                    else context.variables[entry.Key] = entry.Value;
                }
                Commit();
            }
        }

        // 只用于单张图的编辑预览。节点移除或替换时释放旧处理器的缓存引用。
        public void InvalidatePreview(BaseGraphProcessor graph, GraphChangeSet change)
        {
            if (!preview || m_Visiting.Count != 0) throw new InvalidOperationException("需要空闲的预览上下文。");
            if (change.FullRefresh || change.NodesChanged) { BeginRound(); return; }
            foreach (var id in change.AffectedNodes)
                if (graph.Nodes.TryGetValue(id, out var node))
                    foreach (var port in node.OutPorts) m_Values.Remove(port);
        }

        public void BeginRound()
        {
            if (transaction != null || m_Visiting.Count != 0)
                throw new InvalidOperationException("求值期间不能重置上下文。");

            Trace?.Clear();
            TraceTruncated = false;
            m_Values.Clear();
            variables.Clear();
            m_Failures = 0;
            m_ImpureReads = 0;
            CacheHits = 0;
            LastError = null;
        }

        // 只向本轮求值上下文写入，编辑器预览与其他图实例不会观察到这些修改。
        public object ReadVariable(BaseGraphProcessor graph, string id)
        {
            var variable = GraphVariables.Find(graph, id) ?? throw new ArgumentException("变量不存在。");
            return variables.TryGetValue((graph, id), out var value) ? value : variable.Value;
        }

        public void SetInput(BaseGraphProcessor graph, string id, object value)
        {
            if (preview || m_Visiting.Count != 0) throw new InvalidOperationException("不能在预览或求值期间修改输入。");
            var variable = GraphVariables.Find(graph, id)?.Copy() ?? throw new ArgumentException("变量不存在。");
            if (variable.scope != VariableScope.Input && !variable.exposed) throw new ArgumentException("变量未对外开放。");
            variable.Value = value;
            transaction?.Capture((graph, id));
            variables[(graph, id)] = variable.Value;
        }

        // 各业务图自行决定 Set 节点的执行时机。未接入的流程图不会被强制改变执行顺序。
        public bool TryWriteVariable(GraphVariableProcessor writer)
        {
            if (writer == null) throw new ArgumentNullException(nameof(writer));
            var port = writer.Ports["Value"];
            var graph = writer.Owner;
            if (preview || m_Visiting.Count != 0 || graph == null || !writer.Reference.write ||
                !graph.Nodes.TryGetValue(writer.ID, out var active) || writer != active ||
                !GraphVariables.IsValidReference(graph, writer.Reference))
                return Fail(port, "无效的变量写入目标");
            if (!TryRead(port, out object value)) return false;
            var definition = GraphVariables.Find(graph, writer.Reference.variableId).Copy();
            try { definition.Value = value; }
            catch (ArgumentException error) { return Fail(port, error.Message); }
            transaction?.Capture((graph, definition.id));
            variables[(graph, definition.id)] = definition.Value;
            if (Trace != null) Record(port, "write", value);
            return true;
        }

        private bool preview;

        // 预览轮次只允许显式声明的纯输出，依赖链上同样禁止调用其他节点。
        public static GraphEvaluationContext CreatePreview() => new GraphEvaluationContext { preview = true };

        public bool TryPreview(PortProcessor output, out object value)
        {
            if (!preview || m_Visiting.Count != 0) throw new InvalidOperationException("需要独立的预览上下文。");
            if (output == null) throw new ArgumentNullException(nameof(output));
            LastError = null;
            value = null;
            if (output.Owner?.Owner?.HasUnresolvedIssues == true) return Fail(output, "图中有未解决的连接问题");
            if (!CanRead<object>(output)) return Fail(output, "未提供预览取值接口");
            try { return TryEvaluate(output, out value); }
            catch (Exception error) { return Fail(output, error.Message); }
        }

        public bool TryRead<T>(PortProcessor port, out T value)
        {
            if (port == null)
                throw new ArgumentNullException(nameof(port));

            value = default;
            if (m_Visiting.Count == 0)
                LastError = null;
            if (!port.IsActive) return Fail(port, "条件端口已停用");
            if (port.Capacity == BasePort.Capacity.Single && port.Connections.Count > 1)
                return Fail(port, "单连接端口存在多个来源");

            if (port.Connections.Count == 0 && port.ValueMode == PortValueMode.InputDefault)
            {
                if (port.Owner?.Owner?.HasUnresolvedIssues == true) return Fail(port, "图中有未解决的连接问题");
                var parameter = port.BoundParameter;
                if (parameter == null || parameter.ValueType != port.PortType || !TryCast(parameter.Read(port.Owner.Model), out value))
                    return Fail(port, "默认参数绑定无效");
                if (value is float number && (float.IsNaN(number) || float.IsInfinity(number)))
                    return Fail(port, "默认值必须是有限数值");
                if (Trace != null) Record(port, "default", value);
                return true;
            }

            for (int i = 0; i < port.Connections.Count; i++)
            {
                if (!port.Connections[i].IsActive) continue;
                var source = port.Direction.IsInput() ? port.Connections[i].FromPort : port.Connections[i].ToPort;
                if (CanRead<T>(source))
                    return TryEvaluate(source, out value);
            }

            return Fail(port, port.Connections.Count == 0 ? "缺少输入连接" : $"缺少 {typeof(T).Name} 取值接口");
        }

        internal static bool CanRead<T>(PortProcessor source)
        {
            return source.Owner is IGetPortValue<T> || source.Owner is IGetPortValue ||
                source.ValueMode == PortValueMode.OutputConstant && source.BoundParameter != null;
        }

        internal bool TryEvaluate<T>(PortProcessor source, out T value)
        {
            if (source != null && !source.IsActive) { value = default; return Fail(source, "条件端口已停用"); }
            value = default;
            if (preview && (source.IsExecution || (source.ValueMode != PortValueMode.OutputComputed && source.ValueMode != PortValueMode.OutputConstant)))
                return Fail(source, "此输出未声明为可预览");
            if (source.Owner is GraphVariableProcessor variable && !GraphVariables.IsValidReference(variable.Owner, variable.Reference))
                return Fail(source, "变量引用无效");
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

                // 同一节点可同时有常量与计算输出，绑定的常量直接读取模型。
                if (source.ValueMode == PortValueMode.OutputConstant && source.BoundParameter is GraphNodeRegistry.Parameter binding)
                {
                    if (!TryCast(binding.Read(source.Owner.Model), out value))
                        return Fail(source, $"常量值无法转换为 {typeof(T).Name}");
                }
                else if (source.Owner is IGetPortValue<T> typed)
                    value = typed.GetValue(source.Name);
                else if (!(source.Owner is IGetPortValue provider) || !TryCast(provider.GetValue(source.Name), out value))
                    return Fail(source, $"输出值无法转换为 {typeof(T).Name}");

                if (m_Failures != failures)
                {
                    value = default;
                    return false;
                }

                if (preview && value is float number && (float.IsNaN(number) || float.IsInfinity(number)))
                    return Fail(source, "计算结果超出有限浮点数范围");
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
