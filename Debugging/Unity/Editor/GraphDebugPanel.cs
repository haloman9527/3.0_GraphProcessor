#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Random = UnityEngine.Random;

namespace Atom.GraphProcessor.Editors
{
    // 调试页按文档修订创建，切换文档或重建页面时取消等待中的采集。
    public sealed class GraphDebugPanel
    {
        public static IDisposable Register<T>(Func<T, Action<IGraphExecutionSink>> create) where T : BaseGraphProcessor
        {
            if (create == null) throw new ArgumentNullException(nameof(create));
            return GraphEditorExtensions.RegisterPanel<T>("debug", "调试", (window, body) =>
                new GraphDebugPanel(window, body, graph => create((T)graph)), right: true, toolbar: true, icon: "bolt");
        }

        private readonly IGraphWorkspace window;
        private readonly GraphEditDocument document;
        private readonly long revision;
        private readonly VisualElement root = new VisualElement { name = "DebugRoot" };
        private readonly Label status = new Label { name = "DebugStatus", enableRichText = false };
        private readonly VisualElement rows = new VisualElement { name = "DebugRows" };
        private readonly TextField query = new TextField { name = "DebugQuery", tooltip = "搜索节点 ID、端口、类型或值" };
        private readonly ObjectField source = new ObjectField { name = "DebugSource", objectType = typeof(MonoBehaviour), allowSceneObjects = true, tooltip = "拖入使用当前图资产的运行组件" };
        private readonly Func<BaseGraphProcessor, Action<IGraphExecutionSink>> create;
        private readonly Button capture, previous, next, filter;
        private readonly List<GraphDebugFrame.Row> matches = new List<GraphDebugFrame.Row>();
        private readonly string[] filters = { "全部", "输出", "错误", "缓存", "写入" };
        private int mode, cursor = -1;
        private GraphDebugFrame snapshot;
        private GraphDebugProbe.Request pending;
        private IVisualElementScheduledItem poll;
        private BaseGraphProcessor sandbox;
        private Action<IGraphExecutionSink> execute;
        private Random.State? sequence;
        private int round;
        private const int PageSize = 60;
        private bool Current => window.EditDocument == document && !document.IsClosed && document.Revision == revision && root.parent != null;
        private bool Ready => Current && !document.Session.IsEditing && !document.Session.IsApplying && !document.Session.IsFaulted;

        private GraphDebugPanel(IGraphWorkspace window, VisualElement body, Func<BaseGraphProcessor, Action<IGraphExecutionSink>> create)
        {
            this.window = window;
            document = window.EditDocument;
            revision = document.Revision;
            this.create = create;
            body.Add(root);
            root.RegisterCallback<DetachFromPanelEvent>(_ => Cancel());
            root.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                if (pending != null && root.layout.width == 0) { Cancel(); Show(null, "已取消采集。"); }
            });
            var local = Bar();
            Add(local, "DebugRun", "运行副本", Run);
            Add(local, "DebugReset", "重置", Reset);
            root.Add(local);
            if (window.GraphAsset is UnityEngine.Object asset && asset)
            {
                root.Add(new Label("场景实例 · Play Mode"));
                source.SetValueWithoutNotify(window.GraphOwner as MonoBehaviour);
                source.RegisterValueChangedCallback(_ => Reset());
                root.Add(source);
                capture = Add(root, "DebugCapture", "采集下一帧", Capture);
            }
            root.Add(status);
            var search = Bar();
            filter = Add(search, "DebugFilter", filters[0], () => { mode = (mode + 1) % filters.Length; Filter(); });
            query.RegisterValueChangedCallback(_ => Filter());
            search.Add(query);
            root.Add(search);
            var steps = Bar();
            previous = Add(steps, "DebugPrevious", "上一条", () => Step(-1));
            next = Add(steps, "DebugNext", "下一条", () => Step(1));
            root.Add(steps);
            root.Add(rows);
            Reset();
        }

        private static VisualElement Bar()
        {
            var bar = new VisualElement();
            bar.AddToClassList("gp-debug-bar");
            return bar;
        }
        private static Button Add(VisualElement parent, string name, string text, Action action)
        {
            var button = new Button(action) { name = name, text = text };
            parent.Add(button);
            return button;
        }
        private void Cancel()
        {
            pending?.Dispose();
            pending = null;
            poll?.Pause();
            poll = null;
            if (capture != null) capture.text = "采集下一帧";
        }
        private void Reset()
        {
            Cancel();
            sandbox = null;
            execute = null;
            sequence = null;
            round = 0;
            mode = 0;
            query.SetValueWithoutNotify("");
            Show(null, capture == null ? "运行当前工作副本。编辑后快照自动清除。" :
                "运行当前工作副本，或在播放时拖入场景组件。编辑后快照自动清除。");
        }
        private void Run()
        {
            if (!Ready) return;
            Cancel();
            var saved = Random.state;
            try
            {
                if (sequence.HasValue) Random.state = sequence.Value;
                if (sandbox == null)
                {
                    var model = GraphRuntimeUtil.Clone(document.Graph.Model);
                    var copy = document.Graph.CreatePreviewProcessor(model);
                    if (copy == null || !ReferenceEquals(copy.Model, model) || copy.GetType() != document.Graph.GetType())
                        throw new InvalidOperationException("无法创建独立调试副本。");
                    sandbox = copy;
                    execute = create(copy) ?? throw new InvalidOperationException("缺少调试执行器。");
                }
                var result = GraphDebugProbe.Capture(++round, execute);
                sequence = Random.state;
                Show(result, $"工作副本 · 第 {round} 轮");
            }
            catch (Exception ex) { Reset(); Show(null, ex.GetBaseException().Message); }
            finally { Random.state = saved; }
        }

        private bool Matches(MonoBehaviour component) => Application.isPlaying && component && component.isActiveAndEnabled &&
            component.gameObject.scene.isLoaded && component is IGraphDebugSource owner && window.GraphAsset is UnityEngine.Object asset && asset &&
            ReferenceEquals(owner.GraphAsset, window.GraphAsset);

        private void Capture()
        {
            if (pending != null) { Cancel(); Show(null, "已取消采集。"); return; }
            if (!Ready) return;
            var component = source.value as MonoBehaviour;
            if (!Matches(component)) { Show(null, "请进入播放模式，选择使用当前图资产且已启用的调试组件。"); return; }
            try { pending = GraphDebugCapture.Next((IGraphDebugSource)component); }
            catch (Exception error) { Show(null, error.GetBaseException().Message); return; }
            capture.text = "取消采集";
            Show(null, "等待该实例的下一次执行，暂停时请继续播放。");
            var deadline = EditorApplication.timeSinceStartup + 15;
            poll = root.schedule.Execute(() =>
            {
                if (pending == null) return;
                if (!Ready || !Matches(component) || !root.visible || root.parent.resolvedStyle.display == DisplayStyle.None)
                { Cancel(); Show(null, "文档或运行实例已变化，采集已取消。"); return; }
                if (pending.Pending && EditorApplication.timeSinceStartup < deadline) return;
                var result = pending.Result;
                Cancel();
                Show(result, result == null ? "未收到快照，请检查组件是否正在执行。" :
                    $"场景 · {component.name} · 帧 {result.Frame}（实例数据）");
            }).Every(60);
        }

        private void Show(GraphDebugFrame frame, string title)
        {
            snapshot = frame;
            status.text = frame == null ? title : $"{title}\n{frame.Rows.Count} 条 · 根图缓存 {frame.CacheHits} · 错误 {frame.Errors}" +
                (frame.Truncated ? " · 已截断" : "");
            status.EnableInClassList("gp-error", frame?.Errors > 0);
            Filter();
        }
        private static string ActionName(string action) => action switch
        {
            "evaluate" => "计算", "output" => "输出", "default" => "默认", "cache" => "缓存",
            "convert" => "转换", "error" => "错误", "write" => "写入", _ => action
        };
        private static string Text(GraphDebugFrame.Row row) => $"{ActionName(row.Action)}  {row.Path}  {row.Port}  ·  {row.Value}";
        private void Filter()
        {
            filter.text = filters[mode];
            matches.Clear();
            if (snapshot != null)
                foreach (var row in snapshot.Rows)
                    if ((mode == 0 || ActionName(row.Action) == filters[mode]) &&
                        (string.IsNullOrWhiteSpace(query.value) || (Text(row) + " " + row.Type).IndexOf(query.value.Trim(), StringComparison.OrdinalIgnoreCase) >= 0))
                        matches.Add(row);
            cursor = -1;
            Render();
        }
        private void Step(int delta)
        {
            if (!Current || cursor + delta < 0 || cursor + delta >= matches.Count) return;
            cursor += delta;
            if (matches[cursor].Target is long id) window.Navigation.PingNode(id);
            Render();
        }
        private void Render()
        {
            previous.SetEnabled(cursor > 0);
            next.SetEnabled(cursor + 1 < matches.Count);
            rows.Clear();
            if (snapshot == null) return;
            if (matches.Count == 0) { rows.Add(new Label("没有匹配记录")); return; }
            int start = Math.Max(0, cursor) / PageSize * PageSize;
            int end = Math.Min(start + PageSize, matches.Count);
            rows.Add(new Label($"{start + 1}–{end} / {matches.Count} · 单击定位，双击选中"));
            for (int i = start; i < end; i++)
            {
                var item = matches[i];
                var button = item.Target is long id ? window.Navigation.CreateNodeLink(id, "当前工作图中未找到该节点。") : new Button();
                button.name = "DebugRow";
                button.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (!Current) e.StopImmediatePropagation();
                }, TrickleDown.TrickleDown);
                button.enableRichText = false;
                button.text = Text(item);
                button.tooltip = button.text + "  " + item.Type;
                button.EnableInClassList("gp-error", item.Action == "error");
                button.EnableInClassList("gp-active", i == cursor);
                rows.Add(button);
                if (i == cursor) button.schedule.Execute(() => button.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(button));
            }
            if (start > 0) Add(rows, "DebugPageBack", "上一页", () => { cursor = start - PageSize; Render(); });
            if (end < matches.Count) Add(rows, "DebugPageNext", "下一页", () => { cursor = end; Render(); });
        }
    }
}
#endif
