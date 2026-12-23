using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    public sealed partial class GraphEvaluationContext
    {
        // 供节点内部取值，失败会沿当前求值链传播，根调用通过 TryRead 检查结果。
        public T Read<T>(PortProcessor port) => TryRead(port, out T value) ? value : default;

        public IEnumerable<T> ReadAll<T>(PortProcessor port)
        {
            // 一次枚举共享同一调用，提前退出时迭代器也会释放作用域。
            using var scope = EnterRead();
            if (!IsPortActive(port)) yield break;
            foreach (var connection in port.Connections)
            {
                var source = port.Direction.IsInput() ? connection.FromPort : connection.ToPort;
                if (!IsPortActive(source) || !GraphEvaluationContext.CanRead<T>(source))
                    continue;
                if (TryReadSource(port, source, out T value))
                    yield return value;
                else yield break;
            }
        }
    }
}
