#if UNITY_EDITOR
using Atom.GraphProcessor;
using Atom.GraphProcessor.Editors;

public class BTGraphView : BaseGraphView
{
    protected override BaseConnectionView NewConnectionView(BaseConnectionProcessor connection) => new SampleConnectionView();
}
#endif
