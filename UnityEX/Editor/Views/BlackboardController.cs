#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    // 按可见范围挂载控件，滚动时保留正在编辑的行，避免丢失焦点和指针捕获。
    internal sealed class BlackboardController : IDisposable
    {
        private const int Height = 34;
        private readonly BaseGraphProcessor graph;
        private readonly Dictionary<string, int> references = new();
        private readonly List<GraphVariable> definitions = new();
        private readonly List<(int top, int height, GraphVariable variable, Func<VisualElement> create)> rows = new();
        private readonly Dictionary<int, VisualElement> mounted = new();
        private readonly List<int> expired = new();
        private readonly VisualElement body = new() { style = { flexShrink = 0 } };
        private int height;
        private bool dirty = true;

        internal ScrollView View { get; } = new() { name = "VariableList", horizontalScrollerVisibility = ScrollerVisibility.Hidden };
        internal VisualElement Footer { get; } = new() { style = { flexShrink = 0 } };

        internal BlackboardController(BaseGraphProcessor graph)
        {
            this.graph = graph;
            View.Add(body);
            View.Add(Footer);
            graph.GraphEvents.Subscribe<AddNodeEventArgs>(Added);
            graph.GraphEvents.Subscribe<RemoveNodeEventArgs>(Removed);
            View.verticalScroller.valueChanged += Render;
            View.contentViewport.RegisterCallback<GeometryChangedEvent>(Resize);
        }

        public void Dispose()
        {
            graph.GraphEvents.Unsubscribe<AddNodeEventArgs>(Added);
            graph.GraphEvents.Unsubscribe<RemoveNodeEventArgs>(Removed);
            View.verticalScroller.valueChanged -= Render;
            View.contentViewport.UnregisterCallback<GeometryChangedEvent>(Resize);
        }

        private void Added(AddNodeEventArgs change) { if (change.Node.Model is GraphVariableNode) dirty = true; }
        private void Removed(RemoveNodeEventArgs change) { if (change.Node.Model is GraphVariableNode) dirty = true; }
        private static int RowHeight(VariableKind kind, float width)
        {
            if (!NeedsValueRow(kind)) return Height;
            int axes = kind == VariableKind.Vector4 ? 4 : kind == VariableKind.Vector3 ? 3 : 2;
            // 行左右内边距共 22，通用向量控件按每个分量 56 的宽度决定是否换行。
            return width > 0 && width - 22 < axes * 56 ? 88 : 62;
        }

        private void Resize(GeometryChangedEvent evt)
        {
            if (evt.newRect.width != evt.oldRect.width)
            {
                height = 0;
                for (int i = 0; i < rows.Count; i++)
                {
                    var item = rows[i];
                    if (item.variable != null) item.height = RowHeight(item.variable.kind, evt.newRect.width);
                    item.top = height;
                    rows[i] = item;
                    height += item.height;
                    if (!mounted.TryGetValue(i, out var element)) continue;
                    element.style.top = item.top;
                    element.style.height = item.height;
                }
                body.style.height = height;
            }
            Render(View.scrollOffset.y);
        }

        // 定义的增删和替换需要重新排列，拖动修改在原实例上进行，只刷新值框。
        internal bool NeedsRefresh()
        {
            var model = graph.Model.variables;
            if (dirty || definitions.Count != model.Count) return true;
            for (int i = 0; i < definitions.Count; i++)
                if (definitions[i] != model[i] || model[i]?.id is string id &&
                    graph.VariableReferenceCount(id) != (references.TryGetValue(id, out int count) ? count : 0)) return true;
            return false;
        }

        internal IReadOnlyDictionary<string, int> BeginRefresh()
        {
            references.Clear();
            foreach (var variable in graph.Model.variables)
                if (variable?.id is string id) references[id] = graph.VariableReferenceCount(id);
            dirty = false;
            definitions.Clear();
            definitions.AddRange(graph.Model.variables);
            rows.Clear();
            height = 0;
            return references;
        }

        internal static bool NeedsValueRow(VariableKind kind) => kind is VariableKind.Vector2 or VariableKind.Vector3 or VariableKind.Vector4;

        internal void AddVariable(GraphVariable item, Func<GraphVariable, int, VisualElement> create)
            => Add(() => create(item, references.TryGetValue(item.id, out int n) ? n : 0),
                RowHeight(item.kind, View.contentViewport.layout.width), item);

        internal void SyncMounted(Action<VisualElement, GraphVariable> update)
        {
            foreach (var pair in mounted)
            {
                var item = rows[pair.Key].variable;
                if (item != null) update(pair.Value.Q(className: "var-value"), item);
            }
        }

        internal void Add(Func<VisualElement> create, int rowHeight = Height, GraphVariable variable = null)
        {
            rows.Add((height, rowHeight, variable, create));
            height += rowHeight;
        }

        internal void EndRefresh()
        {
            body.style.height = height;
            body.Clear();
            mounted.Clear();
            Render(View.scrollOffset.y);
        }

        internal void Reveal(string id)
        {
            var index = rows.FindIndex(row => row.variable?.id == id);
            if (index < 0) return;
            int top = rows[index].top;
            var offset = View.scrollOffset;
            float page = View.contentViewport.layout.height;
            if (top < offset.y) offset.y = top;
            else if (top + rows[index].height > offset.y + page) offset.y = top + rows[index].height - page;
            View.scrollOffset = offset;
        }

        private void Render(float offset)
        {
            float page = View.contentViewport.layout.height;
            // 首次打开的布局尚未完成，预先挂载首屏以支持立即编辑。
            if (!(page > 0)) page = 800;
            if (!(offset > 0)) offset = 0;
            int first = 0, end = rows.Count;
            while (first < end)
            {
                int mid = (first + end) / 2;
                if (rows[mid].top < offset - Height * 3) first = mid + 1;
                else end = mid;
            }
            end = first;
            while (end < rows.Count && rows[end].top <= offset + page + Height * 2) end++;
            var focus = View.focusController?.focusedElement as VisualElement;
            expired.Clear();
            foreach (var pair in mounted)
            {
                if (pair.Key >= first && pair.Key < end) continue;
                if (focus != null && (pair.Value == focus || pair.Value.Contains(focus))) continue;
                expired.Add(pair.Key);
            }
            foreach (int i in expired)
            {
                mounted[i].RemoveFromHierarchy();
                mounted.Remove(i);
            }
            for (int i = first; i < end; i++)
            {
                if (mounted.ContainsKey(i)) continue;
                var item = rows[i];
                var element = item.create();
                element.style.position = Position.Absolute;
                element.style.left = element.style.right = 0;
                element.style.top = item.top;
                element.style.height = item.height;
                mounted.Add(i, element);
                body.Add(element);
            }
        }
    }
}
#endif
