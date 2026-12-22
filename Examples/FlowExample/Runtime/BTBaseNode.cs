using Atom.GraphProcessor;
using Atom;
using System;

[Serializable]
public abstract class BTBaseNode : BaseNode
{
    public string comment = string.Empty;
}

[ViewModel(typeof(BTBaseNode))]
public abstract class BTBaseNodeProcessor : BaseNodeProcessor
{
    protected BTBaseNodeProcessor(BaseNode model) : base(model, FlowGraphProcessor.Definitions.Find(model.GetType())) { }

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
