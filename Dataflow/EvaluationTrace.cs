using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    internal sealed class EvaluationTrace
    {
        internal List<GraphTraceEntry> Trace { get; private set; }
        internal bool TraceTruncated { get; private set; }
        internal void EnableTrace() { Trace = new List<GraphTraceEntry>(); TraceTruncated = false; }

        internal IGraphExecutionSink Sink;
        private string path;
        private long? root;
        internal bool Enabled => Trace != null || Sink != null;
        internal void AttachChild(EvaluationTrace parent, long caller)
        {
            Sink = parent.Sink;
            root = parent.root ?? caller;
            path = parent.path + "#" + GraphWorkflow.Id(caller) + " / ";
        }
        internal void Add(long? node, string action, string port, object value) => Sink?.Record(node, action, port, value, path, root);

        internal void Record(PortProcessor port, string action, object value)
        {
            if (Sink != null) Add(port.Owner?.ID, action, port.DisplayName ?? port.Name, value);
            if (Trace == null) return;
            if (Trace.Count >= 4096) { TraceTruncated = true; return; }
            Trace.Add(new GraphTraceEntry { node = GraphWorkflow.Id(port.Owner.ID), port = port.Name,
                action = action, value = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) });
        }
        internal void Reset() { Trace?.Clear(); TraceTruncated = false; }
    }
}
