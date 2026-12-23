using System;

namespace Atom.GraphProcessor
{
    // 可选的资产展示配置，留空时沿用图类型的默认图标。
    public interface IGraphAssetPresentation
    {
        string Subtitle { get; }
        string IconOverride { get; }
    }

    public interface IBlueprintDocument
    {
        string TabIcon { get; }
        long InitialSelection { get; }
        Graph CreateExample();
        string[] Options(string name);
    }

    // 由图声明哪些节点需要衰减曲线预览，图标仅负责外观。
    public interface IBlueprintCurveProvider
    {
        string CurveParameter(GraphNodeData model);
    }

    // 显式声明默认值绑定，已有端口保留自己的输入规则。
    public sealed class BlueprintPort : PortProcessor
    {
        public string DefaultParameter => ParameterName;
        public string[] Choices { get; }

        public BlueprintPort(string name, BasePort.Direction direction, BasePort.Capacity capacity, Type type,
            string defaultParameter = null, string[] choices = null, bool execution = false)
            : base(name, direction, capacity, execution ? typeof(ExecutionSignal) : type)
        {
            if (defaultParameter != null && (direction != BasePort.Direction.Left || IsExecution))
                throw new ArgumentException("仅左侧数据输入可绑定默认值。");
            if (defaultParameter != null) BindValue(PortValueMode.InputDefault, defaultParameter);
            Choices = choices;
        }
    }
}
