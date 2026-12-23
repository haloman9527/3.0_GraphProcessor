using System;

namespace Atom.GraphProcessor
{
    [ViewModel(typeof(GraphVariableNode))]
    public sealed class GraphVariableProcessor : BaseNodeProcessor, IBlueprintHeader
    {
        public string IconName => "number";
        public string Category => "变量";
        public GraphVariableNode Reference { get; }

        public GraphVariableProcessor(GraphNode record) : base(record)
        {
            var model = (GraphVariableNode)Model;
            TitleColor = new InternalColor(.88f, .56f, .21f);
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

    }
}
