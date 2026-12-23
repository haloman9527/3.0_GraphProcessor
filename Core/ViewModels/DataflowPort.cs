using System;

namespace Atom.GraphProcessor
{
    public enum EvaluationPolicy { Auto, Pure, PerRound, PerCall }

    // 只有数据流节点需要选择缓存策略，普通端口不持有执行状态。
    public sealed class DataflowPort : PortProcessor
    {
        public EvaluationPolicy Policy { get; set; }

        public DataflowPort(string name, BasePort.Direction direction, BasePort.Capacity capacity, Type type)
            : base(name, direction, capacity, type) { }
    }
}
