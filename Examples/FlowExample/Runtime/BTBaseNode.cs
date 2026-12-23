using Atom.GraphProcessor;
using Atom;
using System;

[Serializable]
public abstract class BTBaseNode : GraphNodeData
{
    public string comment = string.Empty;
}

[ViewModel(typeof(BTBaseNode))]
public abstract class BTBaseNodeProcessor : BaseNodeProcessor
{
    protected BTBaseNodeProcessor(GraphNode record) : base(record, FlowGraphProcessor.Definitions.Find(record.data.GetType())) { }

    protected abstract void Execute();

    public void FlowNext()
    {
        FlowTo(ConstValues.FLOW_OUT_PORT_NAME);
    }

    public void FlowTo(string port)
    {
        if (Owner is FlowGraphProcessor graph && !string.IsNullOrEmpty(port) &&
            Ports.TryGetValue(port, out var output) && output.Direction.IsOutput())
            graph.Dispatch(output);
    }

    internal void ExecuteStep() => Execute();
}
