using System;

namespace Atom.GraphProcessor
{
    [ViewModel(typeof(GraphVariableNode))]
    public sealed class GraphVariableProcessor : BaseNodeProcessor, IGetPortValue, IBlueprintHeader
    {
        public string IconName => "number";
        public string Category => "变量";
        public GraphVariableNode Reference { get; }

        public GraphVariableProcessor(GraphVariableNode model) : base(model)
        {
            Reference = model;
            var type = GraphVariable.TypeOf(model.kind);
            // 变量在同一轮内可能被写入，读取节点及其下游不能使用纯函数缓存。
            if (model.write)
                AddPort(new PortProcessor("Value", BasePort.Direction.Left, BasePort.Capacity.Single, type));
            else
                AddPort(new PortProcessor("Value", BasePort.Direction.Right, BasePort.Capacity.Multi, type)
                    .BindValue(PortValueMode.OutputComputed, label: "Value"));
        }

        protected override void OnEnabled() => GraphVariables.UpdateTitle(this, Reference, GraphVariables.Find(Owner, Reference.variableId));

        public object GetValue(string portName)
        {
            if (Reference.write || portName != "Value") throw new ArgumentException("请从 Get 节点的 Value 端口读取。");
            var context = GraphEvaluationContext.Current ?? new GraphEvaluationContext();
            return context.ReadVariable(Owner, Reference.variableId);
        }
    }
}
