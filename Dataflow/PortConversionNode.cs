using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Atom.GraphProcessor
{
    public static class DataflowValues
    {
        public static object GetValue(this GraphVariableProcessor node, GraphEvaluationContext context, string portName)
        {
            if (node.Reference.write || portName != "Value") throw new ArgumentException("请从 Get 节点的 Value 端口读取。");
            return context.ReadVariable(node.Owner, node.Reference.variableId);
        }
        public static object GetValue(this PortConversionProcessor node, GraphEvaluationContext context, string portName)
        {
            if (node.Rule == null || portName != "Out") throw new InvalidOperationException("转换输出无效。");
            return context.TryRead(node.Ports["In"], out object input) && context.TryConvert(node.Ports["Out"], node.Rule, input, out var value) ? value : null;
        }

        private sealed class Getter
        {
            internal Type Type;
            internal MethodInfo Method;
        }
        private static readonly ConditionalWeakTable<PortProcessor,Getter> getters = new();
        internal static MethodInfo TypedGetter(this PortProcessor port)
        {
            var entry = getters.GetValue(port, _ => new Getter());
            if (entry.Type == port.PortType) return entry.Method;
            entry.Type = port.PortType;
            var contract = port.Owner.GetType().GetInterfaces().FirstOrDefault(t => t.IsGenericType &&
                t.GetGenericTypeDefinition() == typeof(IGetPortValue<>) && t.GetGenericArguments()[0] == port.PortType);
            return entry.Method = contract?.GetMethod(nameof(IGetPortValue.GetValue));
        }
    }
}
