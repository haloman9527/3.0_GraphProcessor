using System;

namespace Atom.GraphProcessor
{
    public static class GraphDebugCapture
    {
        public static GraphDebugProbe.Request Next(IGraphDebugSource source)
        {
            if (source.ObserveFrame != null) throw new InvalidOperationException("此实例已有采集请求。");
            var probe = new GraphDebugProbe();
            var request = probe.Next();
            source.ObserveFrame = probe.Begin;
            source.Disabled += probe.Cancel;
            request.Closed += () =>
            {
                source.ObserveFrame = null;
                source.Disabled -= probe.Cancel;
            };
            return request;
        }
    }
}
