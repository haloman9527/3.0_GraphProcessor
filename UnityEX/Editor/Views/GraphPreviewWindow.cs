#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Node = UnityEditor.Experimental.GraphView.Node;

namespace Atom.GraphProcessor.Editors
{
    // 独立预览不加入编辑窗口的实例查找和文档生命周期。
    public sealed class GraphPreviewWindow : EditorWindow
    {
        [SerializeField] private GraphPreviewData snapshot;
        [SerializeField] private UnityEngine.Object sourceAsset;
        [NonSerialized] private object source;
        private Canvas canvas;
        private ToolbarSearchField search;
        private ScrollView inspector;
        private Label count;
        private ToolbarButton refresh;

        [MenuItem("Assets/Atom Graph/只读预览", true)]
        private static bool CanPreviewAsset() => Selection.activeObject is IGraphAsset;

        [MenuItem("Assets/Atom Graph/只读预览")]
        private static void PreviewAsset()
        {
            if (Selection.activeObject is IGraphAsset asset) Open(asset);
        }

        public static GraphPreviewWindow Open(IGraphAsset asset, GraphWindowMode mode = GraphWindowMode.PerInstance) => ShowSource(asset, mode);
        public static GraphPreviewWindow Open(Graph graph, GraphWindowMode mode = GraphWindowMode.PerInstance) => ShowSource(graph, mode);
        public static GraphPreviewWindow Open(BaseGraphProcessor graph, GraphWindowMode mode = GraphWindowMode.PerInstance) => ShowSource(graph, mode);
        public static GraphPreviewWindow Open(GraphPreviewData data, GraphWindowMode mode = GraphWindowMode.PerInstance) => ShowSource(data, mode);

        private static object Identity(object value) => value is BaseGraphProcessor processor ? processor.Model : value;
        private static Type SourceType(object value) => Identity(value) is Graph graph ? graph.data?.GetType() ?? typeof(GraphData) : value?.GetType();

        private static GraphPreviewWindow ShowSource(object value, GraphWindowMode mode)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            var windows = Resources.FindObjectsOfTypeAll<GraphPreviewWindow>();
            var window = windows.FirstOrDefault(w => ReferenceEquals(Identity(w.source), Identity(value)));
            if (!window && mode == GraphWindowMode.PerType)
                window = windows.FirstOrDefault(w => SourceType(w.source) == SourceType(value));
            var data = Capture(value);
            bool created = !window;
            if (created) window = CreateInstance<GraphPreviewWindow>();
            try
            {
                window.Apply(value, data);
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    if (created) window.Show();
                    window.Focus();
                }
                return window;
            }
            catch
            {
                if (created) DestroyImmediate(window);
                throw;
            }
        }

        private static GraphPreviewData Capture(object value)
        {
            var data = value switch
            {
                IGraphAsset asset => GraphPreviewData.Capture(asset),
                Graph graph => GraphPreviewData.Capture(graph),
                BaseGraphProcessor processor => GraphPreviewData.Capture(processor),
                GraphPreviewData preview => preview.Copy(),
                _ => throw new ArgumentException("预览数据源无效。")
            };
            data.Prepare();
            return data;
        }

        // 刷新由调用方驱动，原数据源不会触发画布重建。
        public void Refresh()
        {
            if (source == null) throw new InvalidOperationException("请重新打开预览以绑定数据源。");
            Apply(source, Capture(source));
        }

        public void Refresh(GraphPreviewData data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            Apply(data, Capture(data), true);
        }

        private void OnEnable()
        {
            minSize = new Vector2(520, 300);
            if (snapshot != null) Apply(sourceAsset ? sourceAsset as IGraphAsset : null, snapshot);
        }

        private void Apply(object value, GraphPreviewData data, bool keepView = false)
        {
            // 先构建完整画布，再替换当前快照。相同来源保留视口和仍然存在的选中节点。
            var next = new Canvas(data);
            bool preserve = canvas != null && (keepView || ReferenceEquals(Identity(value), Identity(source)));
            if (preserve)
            {
                var transform = canvas.contentViewContainer.resolvedStyle;
                next.UpdateViewTransform(transform.translate, transform.scale.value);
                foreach (var id in canvas.SelectedIds()) next.SelectId(id);
            }
            if (canvas == null) BuildShell();
            else
            {
                canvas.Changed = null;
                canvas.RemoveFromHierarchy();
            }
            canvas = next;
            source = value;
            sourceAsset = value as UnityEngine.Object;
            refresh.SetEnabled(source != null);
            refresh.tooltip = source == null ? "脚本重载后，请由业务模块重新打开内存图" : "重新读取数据源，保留当前视口";
            snapshot = data;
            titleContent = new GUIContent($"只读 · {(string.IsNullOrEmpty(data.title) ? "图预览" : data.title)}");
            count.text = $"{data.nodes.Count} 节点  ·  {data.links.Count} 连线";
            inspector.parent.Insert(0, canvas);
            canvas.Changed = Inspect;
            Inspect();
            if (!preserve)
            {
                search.SetValueWithoutNotify("");
                canvas.schedule.Execute(() => { if (canvas == next && next.contentRect.width > 0) next.Fit(); });
            }
        }

        private void BuildShell()
        {
            var root = rootVisualElement;
            root.Clear();
            var bar = new Toolbar();
            root.Add(bar);
            var badge = new Label("只读预览") { style = { unityFontStyleAndWeight = FontStyle.Bold, marginLeft = 8, marginRight = 10, unityTextAlign = TextAnchor.MiddleCenter } };
            bar.Add(badge);
            search = new ToolbarSearchField { name = "PreviewSearch", tooltip = "搜索标题或节点 ID，回车定位下一个" };
            search.style.flexGrow = 1;
            search.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
                FindNext();
                e.StopPropagation();
            }, TrickleDown.TrickleDown);
            bar.Add(search);
            bar.Add(new ToolbarButton(FindNext) { text = "定位", name = "PreviewFind" });
            bar.Add(new ToolbarButton(() => canvas.Fit()) { text = "适应全图", name = "PreviewFit" });
            refresh = new ToolbarButton(() =>
            {
                try { Refresh(); }
                catch (Exception error) { ShowNotification(new GUIContent(error.GetBaseException().Message)); }
            }) { text = "刷新", name = "PreviewRefresh" };
            bar.Add(refresh);
            var body = new VisualElement { style = { flexGrow = 1, flexDirection = FlexDirection.Row, minHeight = 0 } };
            root.Add(body);
            inspector = new ScrollView { name = "PreviewInspector", horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            inspector.contentContainer.SetEnabled(false);
            inspector.style.width = 222;
            inspector.style.flexShrink = 0;
            inspector.style.paddingTop = inspector.style.paddingLeft = inspector.style.paddingRight = 12;
            body.Add(inspector);
            count = new Label { name = "PreviewCount", style = { marginLeft = 10, marginTop = 4, marginBottom = 4 } };
            root.Add(count);
        }

        private void FindNext()
        {
            var query = search.value?.Trim();
            if (string.IsNullOrEmpty(query)) return;
            var matches = snapshot.nodes.Where(n => n.id.ToString() == query ||
                n.title?.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (matches.Count == 0) { ShowNotification(new GUIContent("未找到节点")); return; }
            var selected = canvas.SelectedIds();
            int index = matches.FindIndex(n => selected.Contains(n.id));
            canvas.ClearSelection();
            canvas.SelectId(matches[(index + 1) % matches.Count].id);
            canvas.FrameSelection();
        }

        private void Inspect()
        {
            inspector.Clear();
            void Line(string text, bool heading = false)
            {
                if (string.IsNullOrEmpty(text)) return;
                var label = new Label(text) { enableRichText = false };
                label.style.whiteSpace = WhiteSpace.Normal;
                label.style.marginBottom = 7;
                if (heading) label.style.unityFontStyleAndWeight = FontStyle.Bold;
                inspector.Add(label);
            }
            var ids = canvas.SelectedIds();
            if (ids.Count == 0)
            {
                Line(snapshot.title ?? "图概览", true);
                Line(snapshot.nodes.Count == 0 ? "当前图没有节点" : "选择节点查看详情。滚轮缩放，中键拖动画布。");
                if (!string.IsNullOrEmpty(snapshot.details)) { Line("黑板变量", true); Line(snapshot.details); }
                return;
            }
            foreach (var node in snapshot.nodes.Where(n => ids.Contains(n.id)))
            {
                Line($"{node.title}   #{node.id}", true);
                Line(node.details);
                foreach (var port in node.ports) Line($"{(port.input ? "输入" : "输出")}  {port.label ?? port.key}   {port.type}");
            }
        }

        private sealed class Canvas : GraphView
        {
            // 不添加 EdgeConnector，端口只提供连线锚点。
            private sealed class Anchor : Port
            {
                internal Anchor(bool input) : base(Orientation.Horizontal, input ? Direction.Input : Direction.Output, Capacity.Multi, typeof(object)) { }
            }

            private readonly Dictionary<long, Node> items = new();
            internal Action Changed;
            protected override bool canCopySelection => false;
            protected override bool canCutSelection => false;
            protected override bool canDuplicateSelection => false;
            protected override bool canPaste => false;
            public override EventPropagation DeleteSelection() => EventPropagation.Stop;
            public override void BuildContextualMenu(ContextualMenuPopulateEvent evt) { }
            public override List<Port> GetCompatiblePorts(Port port, NodeAdapter adapter) => new();

            internal Canvas(GraphPreviewData data)
            {
                name = "PreviewCanvas";
                style.flexGrow = 1;
                style.minWidth = 0;
                styleSheets.Add(GraphProcessorEditorStyles.DefaultStyles.BaseGraphViewStyle);
                Insert(0, new GridBackground());
                this.AddManipulator(new ContentZoomer { minScale = .05f, maxScale = 4 });
                this.AddManipulator(new ContentDragger());
                this.AddManipulator(new RectangleSelector());
                foreach (var annotation in data.annotations) AddAnnotation(annotation);
                var ports = new Dictionary<(long, bool, string), Port>();
                foreach (var item in data.nodes)
                {
                    var node = new Node { name = "PreviewNode-" + item.id, title = item.title ?? $"#{item.id}",
                        userData = item.id, capabilities = Capabilities.Selectable };
                    node.styleSheets.Add(GraphProcessorEditorStyles.DefaultStyles.BaseNodeViewStyle);
                    node.titleContainer.style.backgroundColor = BlueprintArt.ColorOf("#314862");
                    var heading = node.titleContainer.Q<Label>();
                    if (heading != null) heading.enableRichText = false;
                    node.style.minWidth = 154;
                    foreach (var socket in item.ports)
                    {
                        var port = new Anchor(socket.input) { portName = string.IsNullOrEmpty(socket.label) ? socket.key : socket.label,
                            tooltip = socket.type, portColor = BlueprintArt.ColorOf("#92caff") };
                        GraphNodePreview.MakeReadOnly(port);
                        (socket.input ? node.inputContainer : node.outputContainer).Add(port);
                        ports.Add((item.id, socket.input, socket.key), port);
                    }
                    node.RefreshPorts();
                    node.SetPosition(new Rect(item.position, Vector2.zero));
                    AddElement(node);
                    items.Add(item.id, node);
                }
                foreach (var link in data.links)
                {
                    var output = ports[(link.from, false, link.output)];
                    var input = ports[(link.to, true, link.input)];
                    var edge = new Edge { input = input, output = output, capabilities = 0 };
                    output.Connect(edge);
                    input.Connect(edge);
                    GraphNodePreview.MakeReadOnly(edge);
                    AddElement(edge);
                }
            }

            private void AddAnnotation(GraphPreviewData.Annotation item)
            {
                var label = new Label(item.note ? item.title + "\n" + item.text : item.title)
                { pickingMode = PickingMode.Ignore, enableRichText = false, tooltip = item.text };
                label.style.position = Position.Absolute;
                label.style.left = item.rect.x;
                label.style.top = item.rect.y;
                label.style.width = Mathf.Max(100, item.rect.width);
                label.style.height = Mathf.Max(28, item.rect.height);
                label.style.whiteSpace = WhiteSpace.Normal;
                label.style.overflow = Overflow.Hidden;
                label.style.paddingLeft = label.style.paddingTop = 6;
                label.style.backgroundColor = item.note ? new Color(.55f, .41f, .16f, .75f) : new Color(.35f, .5f, .7f, .16f);
                contentViewContainer.Add(label);
            }

            internal void Fit() { if (items.Count != 0) FrameAll(); }
            internal HashSet<long> SelectedIds() => new(selection.OfType<Node>().Select(n => (long)n.userData));
            internal void SelectId(long id) { if (items.TryGetValue(id, out var node)) AddToSelection(node); }
            public override void AddToSelection(ISelectable item) { base.AddToSelection(item); Changed?.Invoke(); }
            public override void RemoveFromSelection(ISelectable item) { base.RemoveFromSelection(item); Changed?.Invoke(); }
            public override void ClearSelection() { base.ClearSelection(); Changed?.Invoke(); }
        }
    }
}
#endif
