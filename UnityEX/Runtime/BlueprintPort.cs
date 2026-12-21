using System;

namespace Atom.GraphProcessor
{
    public interface IBlueprintHeader
    {
        string Category { get; }
        string IconName { get; }
    }

    // 显式声明默认值绑定，已有端口保留自己的输入规则。
    public sealed class BlueprintPort : PortProcessor
    {
        public string DefaultParameter { get; }
        public string[] Choices { get; }
        public bool IsExecution { get; }

        public BlueprintPort(string name, BasePort.Direction direction, BasePort.Capacity capacity, Type type,
            string defaultParameter = null, string[] choices = null, bool execution = false)
            : base(name, direction, capacity, type)
        {
            if (defaultParameter != null && (direction != BasePort.Direction.Left || execution))
                throw new ArgumentException("仅左侧数据输入可绑定默认值。");
            DefaultParameter = defaultParameter;
            Choices = choices;
            IsExecution = execution;
        }
    }
}
