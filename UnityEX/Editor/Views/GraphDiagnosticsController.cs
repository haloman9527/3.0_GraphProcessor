#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    internal sealed class GraphDiagnosticsController : IDisposable
    {
        private readonly GraphEditorElement window;
        private readonly IGraphNavigation navigation;
        private readonly GraphEditSession session;
        private readonly Button badge, problems, dependencies;
        private readonly VisualElement panel;
        private readonly ScrollView list = new ScrollView { name = "DiagnosticList" };
        private readonly TextField query = new TextField { name = "DiagnosticSearch", tooltip = "搜索消息、规则、节点或端口" };
        private GraphReport report;
        private bool dirty = true, showDependencies;
        private int previousCount = -1;
        private long? selected;
        private int filter;
        private readonly Button severity;

        internal GraphDiagnosticsController(GraphEditorElement window, VisualElement status)
        {
            this.window = window;
            navigation = window.Navigation;
            session = window.Context.Session;
            badge = new Button(() => { if (Visible) Hide(); else Show(false); }) { name = "Diagnostics", tooltip = "检查当前工作副本，查看问题和上下游依赖" };
            status.Add(badge);
            panel = window.AddOverlay("Issues", "图诊断", Hide);
            Hide();
            var bar = new VisualElement { name = "DiagnosticTabs" };
            problems = new Button(() => Show(false)) { text = "问题", name = "IssuesTab" };
            dependencies = new Button(() => Show(true)) { text = "依赖", name = "DependencyTab" };
            severity = new Button(() => { filter = (filter + 1) % 3; Render(); }) { name = "SeverityFilter", tooltip = "切换全部、错误、警告" };
            bar.Add(problems);
            bar.Add(dependencies);
            bar.Add(severity);
            bar.Add(query);
            bar.Add(new Button(() => Show(showDependencies)) { text = "重查", name = "RecheckGraph" });
            panel.Add(bar);
            panel.Add(list);
            query.RegisterValueChangedCallback(_ => Render());
            session.Changed += Changed;
            RefreshIfNeeded();
            if (session.Graph.HasUnresolvedIssues) Show(false);
        }

        private bool Visible => panel.style.display.value != DisplayStyle.None;
        private void Hide() => panel.style.display = DisplayStyle.None;
        private void Changed(GraphChangeSet change) => dirty = true;
        private long? Selected()
        {
            var nodes = window.GraphView.selection.OfType<BaseNodeView>().Take(2).ToArray();
            return nodes.Length == 1 ? nodes[0].ViewModel.ID : (long?)null;
        }

        internal void Show(bool links)
        {
            showDependencies = links;
            panel.style.display = DisplayStyle.Flex;
            panel.BringToFront();
            dirty = true;
            RefreshIfNeeded();
        }

        internal void RefreshIfNeeded()
        {
            if (session.IsDisposed || session.IsApplying || session.IsEditing || session.IsNotifying) return;
            var graph = session.Graph;
            if (!dirty && graph.Diagnostics.Count == previousCount)
            {
                if (Visible && showDependencies && selected != Selected()) Render();
                return;
            }
            dirty = false;
            previousCount = graph.Diagnostics.Count;
            report = GraphAssetDiagnostics.Check(graph, window.GraphAsset);
            foreach (var message in graph.Diagnostics)
                if (!graph.HasUnresolvedIssues) report.Warn("Runtime", message);
            var errors = report.issues.Count;
            var warnings = report.warnings.Count;
            badge.text = (graph.HasUnresolvedIssues ? "禁止覆盖 · " : "") + (errors + warnings == 0 ? "●  结构正常" : $"错误 {errors}  ·  警告 {warnings}");
            badge.EnableInClassList("gp-warning", errors + warnings > 0);
            if (Visible) Render();
        }

        private void Render()
        {
            if (report == null || !Visible) return;
            list.Clear();
            problems.EnableInClassList("gp-active", !showDependencies);
            dependencies.EnableInClassList("gp-active", showDependencies);
            severity.style.display = showDependencies ? DisplayStyle.None : DisplayStyle.Flex;
            severity.text = filter == 0 ? "全部" : filter == 1 ? "错误" : "警告";
            if (showDependencies)
            {
                selected = Selected();
                if (!selected.HasValue || !session.Graph.Nodes.TryGetValue(selected.Value, out var start))
                {
                    list.Add(new Label("请单选一个节点，查看上下游依赖。"));
                    return;
                }
                foreach (bool upstream in new[] { true, false })
                {
                    var links = GraphDiagnostics.Dependencies(start, upstream);
                    foreach (var (id, depth) in links)
                        Row(id, $"{(upstream ? "上游" : "下游")} · {depth} 层", "", false);
                }
            }
            else
            {
                if (filter != 2) foreach (var issue in report.issues) Issue(issue, true);
                if (filter != 1) foreach (var issue in report.warnings) Issue(issue, false);
                var reason = window.Document.SaveBlockReason(alreadyValidated: true);
                if (filter == 0 && reason != null && !report.issues.Any(i => i.message == reason)) Row(null, "保存", reason, false);
            }
            if (list.contentContainer.childCount == 0)
                list.Add(new Label(filter != 0 && !showDependencies || !string.IsNullOrEmpty(query.value) ? "没有匹配项。" : showDependencies ? "当前节点没有上下游连接。" : "未发现问题。"));
        }

        private void Issue(GraphIssue issue, bool error)
        {
            long? id = long.TryParse(issue.node, out var parsed) ? parsed : (long?)null;
            Row(id, (error ? "错误" : "警告") + " · " + issue.code, issue.message, error, issue.port);
        }

        private void Row(long? id, string prefix, string message, bool error, string port = null)
        {
            var node = id.HasValue && session.Graph.Nodes.TryGetValue(id.Value, out var target) ? target : null;
            string text = prefix + (id.HasValue ? $"   {node?.Title} #{id}" : "") + (string.IsNullOrEmpty(port) ? "" : " / " + port) + "  " + message;
            if (text.IndexOf(query.value?.Trim() ?? "", StringComparison.OrdinalIgnoreCase) < 0) return;
            TextElement row = node != null ? navigation.CreateNodeLink(id.Value) : new Label();
            row.enableRichText = false;
            row.text = text.TrimEnd();
            row.name = "DiagnosticRow";
            row.AddToClassList(error ? "diagnostic-error" : "diagnostic-detail");
            list.Add(row);
        }

        public void Dispose()
        {
            session.Changed -= Changed;
            panel.RemoveFromHierarchy();
        }
    }
}
#endif
