using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Atom.GraphProcessor
{
    [Serializable]
    public sealed class GraphTraceEntry
    {
        public string node, port, action, value;
    }

    // 每轮输入保持不变，多个根节点共享同一上下文。修改图或输入后调用 BeginRound。
    public sealed partial class GraphEvaluationContext
    {
        private readonly HashSet<PortProcessor> m_Visiting = new HashSet<PortProcessor>();
        private readonly EvaluationCache cache = new EvaluationCache();
        private readonly EvaluationVariables variables = new EvaluationVariables();
        private readonly EvaluationTrace trace = new EvaluationTrace();
        private int m_Failures;
        private int m_ImpureReads;
        private EvaluationPolicy observed = EvaluationPolicy.Pure;

        // 持久状态与每轮缓存分开。子图每次创建新处理器，用调用路径和节点 ID 找回该实例的状态。
        private sealed class NodeStates
        {
            internal readonly Dictionary<(long, Type), object> values = new Dictionary<(long, Type), object>();
            internal readonly Dictionary<long, (object target, NodeStates states)> children = new Dictionary<long, (object, NodeStates)>();

            internal NodeStates Child(long id, object target)
            {
                if (!children.TryGetValue(id, out var entry) || !Equals(entry.target, target))
                    children[id] = entry = (target, new NodeStates());
                return entry.states;
            }
        }

        // 根图以处理器实例区分同 ID 的不同节点，子图每次重新装配，在调用路径内沿用稳定 ID。
        private ConditionalWeakTable<BaseNodeProcessor, NodeStates> roots;
        private NodeStates invocationStates;
        private NodeStates States(BaseNodeProcessor node) => invocationStates ??
            (roots ??= new ConditionalWeakTable<BaseNodeProcessor, NodeStates>()).GetValue(node, _ => new NodeStates());

        public T NodeState<T>(BaseNodeProcessor node) where T : class, new()
        {
            var states = States(node).values;
            var key = (node.ID, typeof(T));
            if (!states.TryGetValue(key, out var state)) states.Add(key, state = new T());
            return (T)state;
        }

        // 一个根调用可读取多个输出。嵌套的工作流沿用外层边界，未显式分组的根读取独立计次。
        public IDisposable BeginCall()
        {
            if (preview || m_Visiting.Count != 0) throw new InvalidOperationException("只能在根求值前开始调用。");
            return cache.BeginCall();
        }

        private void Observe(EvaluationPolicy policy)
        {
            if (policy == EvaluationPolicy.PerCall || policy == EvaluationPolicy.PerRound && observed == EvaluationPolicy.Pure)
                observed = policy;
        }

        public List<GraphTraceEntry> Trace => trace.Trace;
        public bool TraceTruncated => trace.TraceTruncated;
        public void EnableTrace() => trace.EnableTrace();
        public string LastError { get; private set; }
        public int CacheHits => cache.Hits;

        public VariableTransaction BeginVariableTransaction()
        {
            if (variables.InTransaction || m_Visiting.Count != 0 || preview) throw new InvalidOperationException("当前无法开始变量事务。");
            variables.Begin();
            return new VariableTransaction(variables);
        }

        // 保留公开事务类型，变量表负责备份和恢复。
        public sealed class VariableTransaction : IDisposable
        {
            private EvaluationVariables store;
            internal VariableTransaction(EvaluationVariables store) => this.store = store;
            public void Commit()
            {
                if (store == null) throw new InvalidOperationException("事务已结束。");
                store.End(true);
                store = null;
            }
            public void Dispose()
            {
                store?.End(false);
                store = null;
            }
        }

        // 只用于单张图的编辑预览。节点移除或替换时释放旧处理器的缓存引用。
        public void InvalidatePreview(BaseGraphProcessor graph, GraphChangeSet change)
        {
            if (!preview || m_Visiting.Count != 0) throw new InvalidOperationException("需要空闲的预览上下文。");
            if (change.FullRefresh || change.NodesChanged) { BeginRound(); return; }
            cache.Invalidate(graph, change);
        }

        public void BeginRound()
        {
            if (variables.InTransaction || m_Visiting.Count != 0 || cache.InCall)
                throw new InvalidOperationException("求值期间不能重置上下文。");

            trace.Reset();
            cache.Reset();
            PreviewRequiresRuntime = false;
            runtimeDependencies = 0;
            observed = EvaluationPolicy.Pure;
            calls?.Clear();
            variables.Reset();
            m_Failures = 0;
            m_ImpureReads = 0;
            LastError = null;
        }

        // 只向本轮求值上下文写入，编辑器预览与其他图实例不会观察到这些修改。
        public object ReadVariable(BaseGraphProcessor graph, string id) => variables.ReadVariable(graph, id);

        public void SetInput(BaseGraphProcessor graph, string id, object value)
        {
            if (preview || m_Visiting.Count != 0) throw new InvalidOperationException("不能在预览或求值期间修改输入。");
            variables.Write(graph, id, value, true);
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
            try { variables.Write(graph, writer.Reference.variableId, value, false); }
            catch (ArgumentException error) { return Fail(port, error.Message); }
            if (trace.Enabled) trace.Record(port, "write", value);
            return true;
        }

        private bool preview;

        // 普通预览与条件预览使用同一许可规则，运行时依赖沿调用链向上传递。
        private int runtimeDependencies;
        public bool PreviewRequiresRuntime { get; private set; }
        private bool RequireRuntime(PortProcessor port, string reason)
        {
            runtimeDependencies++;
            PreviewRequiresRuntime = true;
            return Fail(port, reason);
        }

        internal EvaluationCache.ReadScope EnterRead()
        {
            if (m_Visiting.Count != 0 || checkingConditions?.Count > 0) return default;
            LastError = null;
            return preview ? default : cache.EnterRead();
        }

        public static GraphEvaluationContext CreatePreview() => new GraphEvaluationContext { preview = true };

        public bool TryPreview(PortProcessor output, out object value)
        {
            if (!preview || m_Visiting.Count != 0) throw new InvalidOperationException("需要独立的预览上下文。");
            if (output == null) throw new ArgumentNullException(nameof(output));
            PreviewRequiresRuntime = false;
            LastError = null;
            value = null;
            if (output.Owner?.Owner?.HasUnresolvedIssues == true) return Fail(output, "图中有未解决的连接问题");
            if (output.Owner == null || output.Owner.GetPort(output.Name) != output) return Fail(output, "预览端口已移除");
            if (!CanRead<object>(output)) return Fail(output, "未提供预览取值接口");
            try { return TryEvaluate(output, out value); }
            catch (Exception error) { return Fail(output, error.Message); }
        }

        // 运行时默认保留业务异常，交互式宿主可选择将异常转换为求值诊断。
        public bool CaptureProviderErrors { get; set; }

        public bool TryRead<T>(PortProcessor port, out T value)
        {
            if (port == null) throw new ArgumentNullException(nameof(port));
            using var scope = EnterRead();
            try { return TryReadCore(port, out value, false); }
            catch (Exception error) when (CaptureProviderErrors) { value = default; return Fail(port, error.GetBaseException().Message); }
        }

        private static bool Finite(object value) =>
            !(value is float f && (float.IsNaN(f) || float.IsInfinity(f)) ||
              value is double d && (double.IsNaN(d) || double.IsInfinity(d)));

        private bool TryReadCore<T>(PortProcessor port, out T value, bool conditionInput)
        {
            value = default;
            int failures = m_Failures;
            if (!IsPortActive(port))
                return !conditionInput && failures == m_Failures && Fail(port, "条件端口已停用");
            if (port.Capacity == BasePort.Capacity.Single && port.Connections.Count > 1)
                return Fail(port, "单连接端口存在多个来源");

            if (port.Connections.Count == 0 && port.ValueMode == PortValueMode.InputDefault)
            {
                if (port.Owner?.Owner?.HasUnresolvedIssues == true) return Fail(port, "图中有未解决的连接问题");
                var parameter = port.BoundParameter;
                if (parameter == null || parameter.ValueType != port.PortType || !TryCast(parameter.Read(port.Owner.Model), out value))
                    return Fail(port, "默认参数绑定无效");
                if (!Finite(value))
                    return Fail(port, "默认值必须是有限数值");
                if (trace.Enabled) trace.Record(port, "default", value);
                return true;
            }

            for (int i = 0; i < port.Connections.Count; i++)
            {
                var source = port.Direction.IsInput() ? port.Connections[i].FromPort : port.Connections[i].ToPort;
                if (!IsPortActive(source))
                {
                    if (failures != m_Failures) return false;
                    continue;
                }
                if (CanRead<T>(source)) return TryReadSource(port, source, out value);
                if (preview) return RequireRuntime(source, "未提供预览取值接口");
                if (conditionInput) return Fail(source, "缺少条件取值接口");
            }

            if (conditionInput && port.Connections.Count > 0) return false;
            return Fail(port, port.Connections.Count == 0 ? "缺少输入连接" : $"缺少 {typeof(T).Name} 取值接口");
        }

        // 只在消费端转换。子图和变量通过 object 取值时也遵循输入端声明。
        internal bool TryReadSource<T>(PortProcessor input, PortProcessor source, out T value)
        {
            if (!input.Direction.IsInput() || input.PortType == source.PortType || input.IsWildcard || source.IsWildcard)
                return TryEvaluate(source, out value, true);
            var match = BaseGraphProcessor.PortCompatibility(source, input);
            if (match.Kind == PortConversionKind.Direct) return TryEvaluate(source, out value, true);
            value = default;
            if (match.Converter == null) return Fail(input, match.Reason ?? "端口类型不兼容");
            if (!TryEvaluate(source, out object raw, true) || !TryConvert(input, match.Converter, raw, out var converted)) return false;
            return TryCast(converted, out value) || Fail(input, $"转换结果无法读取为 {typeof(T).Name}");
        }

        internal bool TryConvert(PortProcessor port, IPortValueConverter rule, object input, out object value)
        {
            value = null;
            if (!rule.CanPreview)
            {
                if (preview) return RequireRuntime(port, $"转换 {rule.Label} 未启用编辑预览");
                m_ImpureReads++;
                Observe(EvaluationPolicy.PerCall);
            }
            try
            {
                value = rule.Convert(input);
                if (!Finite(value)) return Fail(port, "转换结果必须是有限数值");
                if (trace.Enabled) trace.Record(port, "convert", value);
                return true;
            }
            catch (Exception e) { return Fail(port, $"转换 {rule.Label} 失败，{e.GetBaseException().Message}"); }
        }

        internal static bool CanRead<T>(PortProcessor source)
        {
            return source.Owner is GraphVariableProcessor || source.Owner is PortConversionProcessor || source.Owner is ISubGraphCall || source.Owner is IGetPortValue<T> || source.Owner is IGetPortValue ||
                source.ValueMode == PortValueMode.OutputConstant && source.BoundParameter != null || source.TypedGetter() != null;
        }

        private bool TryEvaluate<T>(PortProcessor source, out T value, bool conditionChecked = false)
        {
            value = default;
            if (!conditionChecked && !IsPortActive(source)) return LastError == null && Fail(source, "条件端口已停用");
            if (source.Owner is GraphVariableProcessor variable && !GraphVariables.IsValidReference(variable.Owner, variable.Reference))
                return Fail(source, "变量引用无效");
            var policy = source is DataflowPort output && output.Direction.IsOutput() && !(source.Owner is ISubGraphCall)
                ? output.Policy : EvaluationPolicy.Auto;
            if (preview && EvaluationPreviewPolicy.BlockReason(source, policy) is string reason)
                return RequireRuntime(source, reason);
            if (policy != EvaluationPolicy.Pure) m_ImpureReads++;
            if (!(source.Owner is ISubGraphCall) && !(source.Owner is GraphVariableProcessor))
                Observe(policy == EvaluationPolicy.Auto ? EvaluationPolicy.PerCall : policy);
            if (cache.TryGet(source, policy, out var cached))
            {
                if (!TryCast(cached, out value))
                    return Fail(source, $"缓存值无法转换为 {typeof(T).Name}");
                if (trace.Enabled) trace.Record(source, "cache", cached);
                return true;
            }

            // 限制同步调用深度，外部图过深时返回诊断，避免耗尽进程栈。
            if (m_Visiting.Count >= 256)
                return Fail(source, "同步求值深度超过 256 层");
            if (!m_Visiting.Add(source))
                return Fail(source, "检测到循环求值");

            try
            {
                // 任一上游取值失败或具有副作用时，整条依赖链都不能缓存。
                var failures = m_Failures;
                var impureReads = m_ImpureReads;

                // 同一节点可同时有常量与计算输出，绑定的常量直接读取模型。
                if (source.ValueMode == PortValueMode.OutputConstant && source.BoundParameter is GraphNodeRegistry.Parameter binding)
                {
                    if (!TryCast(binding.Read(source.Owner.Model), out value))
                        return Fail(source, $"常量值无法转换为 {typeof(T).Name}");
                }
                else if (source.Owner is ISubGraphCall call)
                {
                    if (!TryCall(call, source, out var result)) return false;
                    if (!TryCast(result, out value)) return Fail(source, $"子图输出无法转换为 {typeof(T).Name}");
                }
                else if (source.Owner is IGetPortValue<T> typed)
                    value = typed.GetValue(this, source.Name);
                else
                {
                    object raw;
                    if (source.Owner is GraphVariableProcessor reference) raw = reference.GetValue(this, source.Name);
                    else if (source.Owner is PortConversionProcessor conversion) raw = conversion.GetValue(this, source.Name);
                    else if (source.Owner is IGetPortValue provider) raw = provider.GetValue(this, source.Name);
                    else if (source.TypedGetter() != null) raw = source.TypedGetter().Invoke(source.Owner, new object[] { this, source.Name });
                    else return Fail(source, $"缺少 {source.PortType.Name} 取值接口");
                    if (m_Failures == failures && !TryCast(raw, out value)) return Fail(source, $"输出值无法转换为 {typeof(T).Name}");
                }

                if (m_Failures != failures)
                {
                    value = default;
                    return false;
                }

                if (!Finite(value))
                    return Fail(source, "计算结果超出有限浮点数范围");
                cache.Store(source, policy, value, m_ImpureReads == impureReads);
                if (trace.Enabled) trace.Record(source, "evaluate", value);
                return true;
            }
            finally
            {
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

        public bool Fail(PortProcessor port, string reason)
        {
            m_Failures++;
            trace.Record(port, "error", reason);
            LastError = $"[GraphProcessor] 节点 {port.Owner?.ID} 端口 {port.Name}，{reason}。";
            return false;
        }
    }
}
