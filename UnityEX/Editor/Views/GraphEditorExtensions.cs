#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    // 注册的是声明，窗口控件和当前文档均不放进静态表。按处理器精确匹配。
    public static class GraphEditorExtensions
    {
        internal sealed class Entry : IDisposable
        {
            internal Type Type;
            internal string Id, Title, Icon;
            internal bool Toolbar, Right, Removed;
            internal Action<GraphEditorElement> Execute;
            internal Func<GraphEditorElement, bool> Enabled;
            internal Action<GraphEditorElement, VisualElement> Draw;
            public void Dispose()
            {
                Removed = true;
                entries.Remove(this);
            }
        }

        private static readonly List<Entry> entries = new List<Entry>();
        internal static IEnumerable<Entry> For(BaseGraphProcessor graph) =>
            entries.Where(e => e.Type == graph.GetType()).OrderBy(e => e.Id, StringComparer.Ordinal).ToArray();

        private static IDisposable Add(Entry entry)
        {
            if (string.IsNullOrWhiteSpace(entry.Id) || string.IsNullOrWhiteSpace(entry.Title) || entry.Title.Contains("/") ||
                entries.Any(e => e.Type == entry.Type && (e.Id == entry.Id || e.Title == entry.Title)))
                throw new ArgumentException("同一图类型的扩展标识和标题必须有效且唯一。");
            entries.Add(entry);
            return entry;
        }

        public static IDisposable RegisterAction<T>(string id, string title, Action<GraphEditorElement> execute,
            Func<GraphEditorElement, bool> enabled = null, bool toolbar = false, string icon = "config") where T : BaseGraphProcessor =>
            Add(new Entry { Type = typeof(T), Id = id, Title = title, Icon = icon, Toolbar = toolbar,
                Execute = execute ?? throw new ArgumentNullException(nameof(execute)), Enabled = enabled });

        public static IDisposable RegisterPanel<T>(string id, string title, Action<GraphEditorElement, VisualElement> draw,
            bool right = false, bool toolbar = false, string icon = "layers") where T : BaseGraphProcessor =>
            Add(new Entry { Type = typeof(T), Id = id, Title = title, Icon = icon, Toolbar = toolbar, Right = right,
                Draw = draw ?? throw new ArgumentNullException(nameof(draw)) });
    }
}
#endif
