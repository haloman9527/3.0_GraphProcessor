using System;
using System.Collections.Generic;
#if UNITY_5_3_OR_NEWER
using UnityEngine;
#endif

namespace Atom.GraphProcessor
{
    // 只有数据流节点需要选择缓存策略，普通端口不持有执行状态。
    public sealed class DataflowPort : PortProcessor
    {
        public bool CachePerEvaluation { get; set; }

        public DataflowPort(string name, BasePort.Direction direction, BasePort.Capacity capacity, Type type)
            : base(name, direction, capacity, type) { }
    }

    public static class DataflowPorts
    {
        public static object GetConnectionValue(this PortProcessor port) => port.GetConnectionValue<object>();

        public static T GetConnectionValue<T>(this PortProcessor port)
        {
            var current = GraphEvaluationContext.Current;
            var context = current ?? new GraphEvaluationContext();
            if (context.TryRead(port, out T value))
                return value;

            // 兼容旧接口的默认返回值，只有根调用负责记录失败，嵌套调用将失败传回上下文。
            if (current == null)
            {
                port.Owner?.Owner?.ReportDiagnostic(context.LastError);
#if UNITY_5_3_OR_NEWER
                Debug.LogError(context.LastError);
#endif
            }
            return default;
        }

        public static IEnumerable<object> GetConnectionValues(this PortProcessor port) => port.GetConnectionValues<object>();

        public static IEnumerable<T> GetConnectionValues<T>(this PortProcessor port)
        {
            var current = GraphEvaluationContext.Current;
            var context = current ?? new GraphEvaluationContext();
            foreach (var connection in port.Connections)
            {
                var source = port.Direction.IsInput() ? connection.FromPort : connection.ToPort;
                if (!GraphEvaluationContext.CanRead<T>(source))
                    continue;
                if (context.TryEvaluate(source, out T value))
                    yield return value;
                else if (current == null)
                {
                    port.Owner?.Owner?.ReportDiagnostic(context.LastError);
#if UNITY_5_3_OR_NEWER
                    Debug.LogError(context.LastError);
#endif
                }
            }
        }
    }
}
