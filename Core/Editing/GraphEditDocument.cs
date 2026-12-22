using System;
using System.Runtime.CompilerServices;

namespace Atom.GraphProcessor
{
    // 每个工作模型只允许一份活动文档。宿主提供的会话仍由宿主释放。
    public sealed class GraphEditDocument : IDisposable
    {
        public GraphEditSession Session { get; }
        public BaseGraphProcessor Graph => Session.Graph;
        public bool IsDirty => Session.IsDirty;
        public bool IsClosed { get; private set; }
        public long Revision => Session.Revision;
        private readonly bool ownsSession;

        public GraphEditDocument(BaseGraphProcessor graph, int historyLimit = 100)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            Session = GraphEditSession.Find(graph.Model);
            if (Session == null)
            {
                Session = new GraphEditSession(graph, historyLimit);
                ownsSession = true;
            }
            else if (Session.Graph != graph)
                throw new InvalidOperationException("此工作副本已绑定其他处理器。");
            Session.AttachDocument();
        }

        public void MarkSaved(long revision)
        {
            if (IsClosed) throw new ObjectDisposedException(nameof(GraphEditDocument));
            if (revision != Revision) throw new InvalidOperationException("写入期间图已变化，当前修改尚未保存。");
            Session.MarkSaved();
        }

        public void Dispose()
        {
            if (IsClosed) return;
            Session.DetachDocument(ownsSession);
            IsClosed = true;
        }
    }

    public sealed partial class GraphEditSession : IDisposable
    {
        // 按工作模型的对象身份约束写入，不把编辑器状态放入数据类或序列化快照。
        private static readonly ConditionalWeakTable<BaseGraph, GraphEditSession> Writers = new ConditionalWeakTable<BaseGraph, GraphEditSession>();
        internal static GraphEditSession Find(BaseGraph model) => Writers.TryGetValue(model, out var session) ? session : null;
        private bool attached;
        internal static void RequireWrite(BaseGraphProcessor graph)
        {
            if (graph == null) return;
            var writer = Find(graph.Model);
            if (writer == null) return;
            if (writer.Graph != graph || writer.IsFaulted || writer.IsNotifying || (writer.attached || writer.Revision != 0 || writer.IsEditing || writer.IsApplying) && graph.ActiveChanges == null)
                throw new InvalidOperationException("活动文档只能通过所属编辑会话修改。");
        }
        private bool closing;

        internal void AttachDocument()
        {
            if (attached || closing || IsDisposed)
                throw new InvalidOperationException("工作图已有活动文档或正在关闭，请先关闭原文档。");
            attached = true;
        }

        internal void DetachDocument(bool ownsSession)
        {
            if (ownsSession) CloseSession();
            attached = false;
        }
        public bool IsDisposed { get; private set; }
        public bool IsNotifying { get; private set; }
        public long Revision { get; private set; }
        public event Action<Exception> NotificationFailed;
        public Exception LastNotificationError { get; private set; }
        private bool Blocked => IsFaulted || IsDisposed || IsApplying || IsNotifying;

        internal void MarkExternalChange()
        {
            if (Blocked) return;
            externalDirty = true;
            Revision++;
            NotifyHistory();
        }

        internal void ReportNotificationFailure(Exception error)
        {
            LastNotificationError = error;
            var handlers = NotificationFailed;
            if (handlers == null) return;
            foreach (Action<Exception> handler in handlers.GetInvocationList())
            {
                try { handler(error); }
                catch (Exception diagnostic) { LastNotificationError = new AggregateException(error, diagnostic); }
            }
        }

        internal void Dispatch(Action<GraphChangeSet> handlers, GraphChangeSet change)
        {
            if (handlers == null) return;
            foreach (Action<GraphChangeSet> handler in handlers.GetInvocationList())
            {
                try { handler(change); }
                catch (Exception error) { ReportNotificationFailure(error); }
            }
        }

        private void NotifyHistory(GraphChangeSet? change = null)
        {
            IsNotifying = true;
            try
            {
                var handlers = HistoryChanged;
                if (handlers != null)
                    foreach (Action handler in handlers.GetInvocationList())
                    {
                        try { handler(); }
                        catch (Exception error) { ReportNotificationFailure(error); }
                    }
                if (change.HasValue) Dispatch(Changed, change.Value);
            }
            finally { IsNotifying = false; }
        }

        public void Dispose()
        {
            if (IsDisposed) return;
            if (attached) throw new InvalidOperationException("请先关闭图文档。");
            CloseSession();
        }

        private void CloseSession()
        {
            if (closing || IsApplying || IsNotifying) throw new InvalidOperationException("编辑会话仍在使用中。");
            // 取消拖动会触发通知，直到清理完成都不能重新绑定该会话。
            closing = true;
            try
            {
                if (!IsFaulted)
                {
                    if (gesture is IGraphEditScope active) active.Dispose();
                    group?.Dispose();
                }
                gesture = null;
                group = null;
                history.Clear();
                HistoryChanged = null;
                Changed = null;
                NotificationFailed = null;
                IsDisposed = true;
                Writers.Remove(Graph.Model);
            }
            finally { closing = false; }
        }
    }
}
