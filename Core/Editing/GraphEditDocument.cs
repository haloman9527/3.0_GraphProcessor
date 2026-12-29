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

        public GraphEditDocument(BaseGraphProcessor graph, int historyLimit = 100) : this(graph, historyLimit, false) { }

        public GraphEditDocument(BaseGraphProcessor graph, int historyLimit, bool readOnly)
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
            Session.AttachDocument(readOnly);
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
        private static readonly ConditionalWeakTable<Graph, GraphEditSession> Writers = new ConditionalWeakTable<Graph, GraphEditSession>();
        internal static GraphEditSession Find(Graph model) => Writers.TryGetValue(model, out var session) ? session : null;
        // 弱键不延长对象寿命。标记不引用会话，丢弃历史后旧对象可以再次使用。
        private sealed class Reservation
        {
            internal bool Released;
        }
        // 每个对象单独持有一个槽位，撤销和重做只更换归属，不反复移除和重建弱表项。
        private sealed class ReservationSlot
        {
            internal Reservation Owner;
            internal ReservationSlot(Reservation owner) => Owner = owner;
        }
        private static readonly ConditionalWeakTable<object, ReservationSlot> Reservations = new ConditionalWeakTable<object, ReservationSlot>();
        private readonly Reservation live = new Reservation();
        private Reservation editing;

        private static void Reserve(object item, Reservation owner)
        {
            if (item == null) return;
            if (owner == null) { Reservations.Remove(item); return; }
            if (Reservations.TryGetValue(item, out var slot)) slot.Owner = owner;
            else Reservations.Add(item, new ReservationSlot(owner));
        }

        internal static void RequireAvailable(object item, BaseGraphProcessor restoring = null)
        {
            if (item == null || !Reservations.TryGetValue(item, out var slot) || slot.Owner.Released) return;
            if (restoring?.ActiveChanges != null && Find(restoring.Model)?.editing == slot.Owner) return;
            throw new InvalidOperationException("对象仍属于活动图或撤销历史，不能重复挂载或修改。请使用独立副本。");
        }

        internal static void RequireRecordAvailable(GraphNode record, BaseGraphProcessor restoring = null)
        {
            RequireAvailable(record, restoring);
            RequireAvailable(record.data, restoring);
        }

        internal void TrackRecord(GraphNode record, bool attachedToGraph)
        {
            var owner = attachedToGraph ? live : editing;
            Reserve(record, owner);
            Reserve(record.data, owner);
        }

        internal static void TrackPort(PortProcessor port, BaseGraphProcessor graph, bool attachedToNode)
        {
            if (graph != null) Reserve(port, attachedToNode ? null : Find(graph.Model)?.editing);
        }

        internal static void RequireOwner(BaseGraphProcessor graph, object record)
        {
            if (graph != null && Reservations.TryGetValue(record, out var slot) && !slot.Owner.Released && Find(graph.Model)?.live != slot.Owner)
                throw new InvalidOperationException("对象由另一张图或撤销记录持有。");
        }

        internal static void CheckElement(BaseGraphProcessor graph, object model)
        {
            if (graph == null) RequireAvailable(model);
            else { RequireOwner(graph, model); RequireWrite(graph); }
        }

        internal void TrackElement(object model, bool active) => Reserve(model, active ? live : editing);

        // 命令失败时丢弃尚未发出的通知，只有成功提交后才允许观察最终结构。
        private System.Collections.Generic.List<Action> notifications;
        internal static void Publish(BaseGraphProcessor graph, Action action)
        {
            var session = graph == null ? null : Find(graph.Model);
            if (session == null) { action(); return; }
            if (session.IsApplying && !session.IsNotifying)
                (session.notifications ??= new System.Collections.Generic.List<Action>()).Add(action);
            else session.Deliver(action);
        }

        private void Deliver(Action action)
        {
            bool previous = IsNotifying;
            IsNotifying = true;
            try { action(); }
            catch (Exception error) { ReportNotificationFailure(error); }
            finally { IsNotifying = previous; }
        }

        internal static void Publish<T>(BaseGraphProcessor graph, Action<T> handlers, T item)
        {
            if (handlers == null) return;
            foreach (Action<T> handler in handlers.GetInvocationList()) Publish(graph, () => handler(item));
        }

        private bool attached;
        internal static void RequireWrite(BaseGraphProcessor graph)
        {
            if (graph == null) return;
            if (graph.InLifecycle) throw new InvalidOperationException("节点和连线生命周期回调中禁止修改图。");
            var writer = Find(graph.Model);
            if (writer == null) return;
            if (writer.Graph != graph || writer.IsReadOnly || writer.IsFaulted || writer.IsNotifying || (writer.attached || writer.Revision != 0 || writer.IsEditing || writer.IsApplying) && graph.ActiveChanges == null)
                throw new InvalidOperationException("活动文档只能通过所属编辑会话修改。");
        }
        private bool closing;

        internal void AttachDocument(bool readOnly)
        {
            if (attached || closing || IsDisposed)
                throw new InvalidOperationException("工作图已有活动文档或正在关闭，请先关闭原文档。");
            if (readOnly && (IsEditing || IsApplying || IsNotifying))
                throw new InvalidOperationException("请先结束当前编辑再打开只读图。");
            IsReadOnly = readOnly;
            attached = true;
        }

        internal void DetachDocument(bool ownsSession)
        {
            if (ownsSession) CloseSession();
            attached = false;
            IsReadOnly = false;
        }
        public bool IsDisposed { get; private set; }
        public bool IsNotifying { get; private set; }
        public long Revision { get; private set; }
        public event Action<Exception> NotificationFailed;
        public Exception LastNotificationError { get; private set; }
        public bool IsReadOnly { get; private set; }
        private bool Blocked => IsReadOnly || IsFaulted || IsDisposed || IsApplying || IsNotifying;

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
                if (change.HasValue && Graph.HasInputConditions)
                {
                    try { Graph.RefreshInputConditions(change.Value); }
                    catch (Exception error) { ReportNotificationFailure(error); }
                }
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
                if (group != null) group.Objects.Released = true;
                group = null;
                history.Clear();
                live.Released = true;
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
