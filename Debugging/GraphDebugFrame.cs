using System;
using System.Collections.Generic;
using System.Globalization;

namespace Atom.GraphProcessor
{
    // 快照只保存文本和节点标识，不持有图、运行实例或端口对象。
    public sealed class GraphDebugFrame : IGraphExecutionSink
    {
        public readonly struct Row
        {
            public readonly long? Target;
            public readonly string Path, Action, Port, Value, Type;
            internal Row(long? target, string path, string action, string port, string value, string type)
            {
                Target = target;
                Path = path;
                Action = action;
                Port = port;
                Value = value;
                Type = type;
            }
        }

        private readonly List<Row> rows = new List<Row>();
        public IReadOnlyList<Row> Rows { get; }
        public int Frame { get; }
        public int CacheHits { get; internal set; }
        public int Errors { get; private set; }
        public bool Truncated { get; private set; }
        internal GraphDebugFrame(int frame)
        {
            Frame = frame;
            Rows = rows.AsReadOnly();
        }

        // 避免为调试调用任意业务对象的 ToString，或让超长日志占满编辑器内存。
        private static string Describe(object value)
        {
            if (value == null) return "null";
            if (value is string text) return text.Length > 512 ? text.Substring(0, 512) + "…" : text;
            var type = value.GetType();
            if (value is float single) return single.ToString("R", CultureInfo.InvariantCulture);
            if (value is double number) return number.ToString("R", CultureInfo.InvariantCulture);
            if (type.IsPrimitive || type.IsEnum || value is decimal) return Convert.ToString(value, CultureInfo.InvariantCulture);
#if UNITY_5_3_OR_NEWER
            if (value is UnityEngine.Vector2 or UnityEngine.Vector3 or UnityEngine.Vector4 or UnityEngine.Color) return value.ToString();
#endif
            return "<" + type.Name + ">";
        }

        void IGraphExecutionSink.CacheHits(int count) => CacheHits = count;
        void IGraphExecutionSink.Record(long? id, string action, string port, object value, string path, long? root)
        {
            if (action == "error") Errors++;
            if (rows.Count >= 4096) { Truncated = true; return; }
            var location = id.HasValue ? (path ?? "") + "#" + GraphWorkflow.Id(id.Value) : path;
            rows.Add(new Row(root ?? id, location, action, port, Describe(value), value?.GetType().Name));
        }
    }

    // 单个实例只接受一次待采集请求。调用方在正常执行入口包住一轮，未请求时不分配快照。
    public sealed class GraphDebugProbe
    {
        public sealed class Request : IDisposable
        {
            private GraphDebugProbe owner;
            public bool Pending => owner != null;
            public event Action Closed;
            public GraphDebugFrame Result { get; private set; }
            internal Request(GraphDebugProbe owner) => this.owner = owner;
            internal void Complete(GraphDebugFrame frame)
            {
                if (owner == null) return;
                Result = frame;
                Dispose();
            }
            public void Dispose()
            {
                if (owner == null) return;
                owner.request = null;
                owner = null;
                Closed?.Invoke();
                Closed = null;
            }
        }

        private Request request;
        public Request Next()
        {
            if (request != null) throw new InvalidOperationException("此实例已有采集请求。");
            return request = new Request(this);
        }
        public void Cancel() => request?.Dispose();
        private bool active;
        public IDisposable Begin(IGraphExecutionSource source, int frame)
        {
            if (request == null) return null;
            if (active) throw new InvalidOperationException("不能嵌套采集。");
            return new Recording(this, request, source ?? throw new ArgumentNullException(nameof(source)), frame);
        }

        private sealed class Recording : IDisposable
        {
            private GraphDebugProbe owner;
            private readonly Request request;
            private readonly GraphDebugFrame frame;
            private readonly IDisposable scope;
            internal Recording(GraphDebugProbe owner, Request request, IGraphExecutionSource source, int number)
            {
                this.owner = owner;
                this.request = request;
                frame = new GraphDebugFrame(number);
                scope = source.Observe(frame);
                owner.active = true;
            }
            public void Dispose()
            {
                if (owner == null) return;
                owner.active = false;
                owner = null;
                try { scope?.Dispose(); request.Complete(frame); }
                finally { request.Dispose(); }
            }
        }

        public static GraphDebugFrame Capture(int number, Action<IGraphExecutionSink> run)
        {
            var frame = new GraphDebugFrame(number);
            run(frame);
            return frame;
        }
    }

}
