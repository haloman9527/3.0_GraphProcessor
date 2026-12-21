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
        private readonly List<(int top, GraphVariable variable, Func<VisualElement> create)> rows = new();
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
        private void Resize(GeometryChangedEvent evt) => Render(View.scrollOffset.y);

        // 定义的增删和替换需要重新排列，拖动修改在原实例上进行，只刷新值框。
        internal bool NeedsRefresh()
        {
            var model = graph.Model.variables;
            if (dirty || definitions.Count != model.Count) return true;
            for (int i = 0; i < definitions.Count; i++)
                if (definitions[i] != model[i]) return true;
            return false;
        }

        internal IReadOnlyDictionary<string, int> BeginRefresh()
        {
            if (dirty)
            {
                references.Clear();
                foreach (var model in graph.Model.nodes)
                    if (model is GraphVariableNode link && link.variableId != null)
                        references[link.variableId] = references.TryGetValue(link.variableId, out int n) ? n + 1 : 1;
                dirty = false;
            }
            definitions.Clear();
            definitions.AddRange(graph.Model.variables);
            rows.Clear();
            height = 0;
            return references;
        }

        internal void AddVariable(GraphVariable item, Func<GraphVariable, int, VisualElement> create)
            => Add(() => create(item, references.TryGetValue(item.id, out int n) ? n : 0), Height, item);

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
            rows.Add((height, variable, create));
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
            else if (top + Height > offset.y + page) offset.y = top + Height - page;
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
                mounted.Add(i, element);
                body.Add(element);
            }
        }
    }
}
#endif
