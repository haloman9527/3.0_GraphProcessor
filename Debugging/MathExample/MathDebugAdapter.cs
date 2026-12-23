using Atom.GraphProcessor;

internal static class MathDebugAdapter
{
    [UnityEditor.InitializeOnLoadMethod]
    private static void RegisterDebug() => Atom.GraphProcessor.Editors.GraphDebugPanel.Register<SampleGraphProcessor>(graph =>
    {
        var context = new GraphEvaluationContext();
        return sink =>
        {
            context.BeginRound();
            using var observation = context.Observe(sink);
            MathWorkflow.DebugRun(graph, context);
        };
    });
}
