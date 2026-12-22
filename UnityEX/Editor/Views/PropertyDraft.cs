#if UNITY_EDITOR
using System;

namespace Atom.GraphProcessor.Editors
{
    // 控件只操作副本。首次发布变化时才占用会话，展开、折叠和获得焦点都不会创建历史。
    public sealed class PropertyDraft : IDisposable
    {
        private readonly Func<object> read;
        private readonly Func<bool> editable;
        private readonly Func<IGraphValueEdit<object>> begin;
        private readonly GraphEditSession session;
        private IGraphValueEdit<object> edit;
        private object source;
        private bool applying, disposed;
        public object Value { get; private set; }
        public bool IsEditing => edit != null;
        public string Error { get; private set; }
        public event Action Refreshed;
        public event Action Disposed;

        internal PropertyDraft(GraphEditSession session, Func<object> read, Func<bool> editable, Func<IGraphValueEdit<object>> begin)
        {
            this.session = session;
            this.read = read;
            this.editable = editable;
            this.begin = begin;
            Reset();
        }

        private void Reset()
        {
            source = read();
            Value = GraphRuntimeUtil.CloneValue(source);
            Refreshed?.Invoke();
        }

        internal void Refresh()
        {
            if (disposed || applying || IsEditing) return;
            // 会话恢复快照时以新实例替换旧值，避免在其他属性拖动时重建当前控件。
            var latest = read();
            if (ReferenceEquals(source, latest) || latest != null && latest.GetType().IsValueType && Equals(source, latest)) return;
            Error = null;
            Reset();
        }

        public bool Submit(object value, bool continuous = false)
        {
            if (disposed || applying) return false;
            if (!editable() || session.IsApplying || (edit == null && session.IsEditing))
            {
                Cancel();
                return false;
            }
            applying = true;
            try
            {
                edit ??= begin();
                var result = edit.Update(value);
                if (result.IsFailure)
                {
                    string message = result.Issues.Count == 0 ? "属性值无效" : result.Issues[0].Message;
                    Cancel();
                    Error = message;
                    return false;
                }
                source = read();
                Value = value;
                Error = null;
                return continuous || Commit();
            }
            finally { applying = false; }
        }

        public bool Commit()
        {
            if (edit == null) return !disposed;
            var current = edit;
            edit = null;
            using (current)
            {
                var result = current.Commit();
                if (result.IsSuccess) return true;
                Error = result.Issues.Count == 0 ? "提交失败" : result.Issues[0].Message;
                return false;
            }
        }

        public void Cancel()
        {
            if (disposed) return;
            var current = edit;
            edit = null;
            current?.Dispose();
            Error = null;
            Reset();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            edit?.Dispose();
            edit = null;
            Disposed?.Invoke();
            Refreshed = null;
            Disposed = null;
        }
    }
}
#endif
