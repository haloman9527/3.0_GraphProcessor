#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    internal sealed class GraphPreviewController : IDisposable
    {
        private readonly BaseGraphWindow window;
        internal GraphPreviewController(BaseGraphWindow window) => this.window = window;

        internal bool IsOpen => previewPanel != null;

        private VisualElement previewPanel;

        private BaseNodeProcessor[] SelectedNodes() => window.GraphView.selection.OfType<BaseNodeView>()
            .Select(v => v.ViewModel).OrderBy(n => n.ID).ToArray();

        internal void AddEditActions(ContextualMenuPopulateEvent evt)
        {
            var hit = evt.target as VisualElement;
            var port = (hit as BasePortView ?? hit?.GetFirstAncestorOfType<BasePortView>())?.ViewModel;
            if (GraphVariableController.CanPromote(port)) evt.menu.AppendAction("提升为变量", _ => window.Variables.PromoteVariable(port));
            var selected = SelectedNodes();
            if (selected.Length > 1)
                evt.menu.AppendAction($"布局所选节点 ({selected.Length})", _ => PreviewEdit("选区布局", new GraphEdit
                    { op = "layout", ids = selected.Select(n => GraphWorkflow.Id(n.ID)).ToArray() }));
            if (!(window.GraphProcessor is IGraphProfile profile) || !(evt.target is VisualElement target)) return;
            var node = (target as BaseNodeView ?? target.GetFirstAncestorOfType<BaseNodeView>())?.ViewModel;
            var edge = (target as BaseConnectionView ?? target.GetFirstAncestorOfType<BaseConnectionView>())?.ViewModel;
            if (node != null)
            {
                foreach (var entry in profile.Registry.Entries)
                    if (entry.ModelType != typeof(GraphVariableNode) && entry.ModelType != node.ModelType)
                        evt.menu.AppendAction("替换节点/" + entry.Key, _ => PreviewEdit("替换节点", new GraphEdit
                            { op = "replace", id = GraphWorkflow.Id(node.ID), type = entry.Key }));
            }
            if (edge == null || edge.Model.GetType() != typeof(BaseConnection)) return;
            bool matched = false;
            foreach (var entry in profile.Registry.Entries)
            {
                if (entry.ModelType == typeof(GraphVariableNode)) continue;
                var candidate = window.GraphView.CreateTemporaryNode(entry.ModelType);
                if (candidate == null) continue;
                foreach (var input in candidate.Ports.Values.Where(p => BaseGraphProcessor.ArePortsCompatible(edge.FromPort, p)))
                foreach (var output in candidate.Ports.Values.Where(p => BaseGraphProcessor.ArePortsCompatible(p, edge.ToPort)))
                {
                    matched = true;
                    var edit = GraphEdit.Unlink(edge);
                    edit.op = "insert";
                    edit.type = entry.Key;
                    edit.id = GraphWorkflow.Id(candidate.ID);
                    edit.input = input.Name;
                    edit.output = output.Name;
                    evt.menu.AppendAction($"在线上插入/{entry.Key}   {input.Name} → {output.Name}", _ => PreviewEdit("在线上插入", edit));
                }
            }
            if (!matched) evt.menu.AppendAction("无兼容节点可插入", _ => { }, DropdownMenuAction.Status.Disabled);
        }

        internal void ClosePreview()
        {
            previewPanel?.RemoveFromHierarchy();
            previewPanel = null;
        }

        private static string DescribeChange(GraphChange change)
        {
            string Value(object v) => v is int[] xy ? $"({xy[0]}, {xy[1]})" : v?.ToString() ?? "—";
            var path = change.link;
            if (change.op == "addPin" || change.op == "removePin")
                return $"{(change.op == "addPin" ? "添加端口" : "移除端口")} #{change.id} · {change.parameter}";
            if (path != null) return (change.op == "connect" ? "+ 连接" : change.op == "disconnect" ? "− 断开" : "调整顺序") +
                $"   {path.from}.{path.fromPort} → {path.to}.{path.toPort}";
            if (change.before is GraphNodeInfo removed) return $"− 移除   {removed.type}   #{removed.id}";
            if (change.after is GraphNodeInfo node) return $"+ 新增   {node.type}   #{node.id}   ({node.x}, {node.y})";
            var action = change.before == null ? "新增" : change.after == null ? "移除" : "修改";
            var item = change.after ?? change.before;
            if (item is GraphDocumentV3.Frame frame) return $"{action}分组   {frame.name}   #{frame.id}";
            if (item is GraphDocumentV3.Note note) return $"{action}便签   {note.title}   #{note.id}";
            if (item is GraphVariable variable) return $"{action}变量   {variable.name}   ({variable.kind})";
            var name = change.op == "move" ? "移动" : change.op == "replace" ? "替换" : change.parameter;
            return $"{name}   #{change.id}   {Value(change.before)} → {Value(change.after)}";
        }

        private static void ShowChanges(ScrollView list, GraphDiff diff)
        {
            int offset = 0;
            var more = new Button { name = "ShowMore" };
            void Next()
            {
                more.RemoveFromHierarchy();
                int end = Math.Min(offset + 150, diff.changes.Count);
                while (offset < end)
                    list.Add(new Label(DescribeChange(diff.changes[offset++])) { enableRichText = false });
                if (offset == diff.changes.Count) return;
                more.text = $"继续查看 · 剩余 {diff.changes.Count - offset} 项";
                list.Add(more);
            }
            more.clicked += Next;
            Next();
        }

        internal void CompareAsset()
        {
            ClosePreview();
            var panel = previewPanel = window.AddOverlay("EditPreview", "资产 → 当前画布 · 只读对比", ClosePreview);
            var info = new Label { enableRichText = false };
            panel.Add(info);
            try
            {
                if (window.UnityGraphAsset && UnityEditor.SerializationUtility.HasManagedReferencesWithMissingTypes(window.UnityGraphAsset))
                    throw new InvalidOperationException("资产存在缺失类型，请先恢复脚本或类型映射。");
                var data = window.GraphAsset?.LoadGraph();
                if (data == null) throw new InvalidOperationException("没有可比较的图资产。");
                var original = (BaseGraphProcessor)ViewModelFactory.ProduceViewModel(GraphRuntimeUtil.Clone(data));
                var before = GraphWorkflow.Inspect(original);
                var after = GraphWorkflow.Inspect(window.GraphProcessor);
                if (!before.IsValid || !after.IsValid) throw new InvalidOperationException("图结构异常，请先查看诊断。");
                var diff = GraphDiff.Between(before, after);
                info.text = $"{diff.changes.Count} 项差异 · 节点、注册参数、位置、连线、黑板、分组和便签";
                if (original.Upgrades.Count != 0) info.text += $" · {original.Upgrades.Count} 项加载升级";
                var list = new ScrollView();
                panel.Add(list);
                foreach (var upgrade in original.Upgrades) list.Add(new Label("升级 · " + upgrade) { enableRichText = false });
                ShowChanges(list, diff);
            }
            catch (Exception ex)
            {
                info.text = ex.GetBaseException().Message;
                info.AddToClassList("gp-error");
            }
        }

        internal static InternalVector2Int MeasureNode(BaseNodeView view)
        {
            // 使用未受画布缩放影响的本地尺寸，兼顾内容边框超出节点容器的情况。
            int Pixels(float value) => value > 0 && !float.IsInfinity(value) ? Mathf.CeilToInt(value) : 0;
            var box = view.layout;
            var border = view.nodeBorder.layout;
            return new InternalVector2Int(Math.Max(Pixels(box.width), Pixels(border.width)),
                Math.Max(Pixels(box.height), Pixels(border.height)));
        }

        internal void PreviewEdit(string title, GraphEdit edit)
        {
            ClosePreview();
            var graph = window.GraphProcessor;
            var state = window.EditDocument.Revision;
            var panel = previewPanel = window.AddOverlay("EditPreview", "变更预览 · " + title, ClosePreview);
            var info = new Label { enableRichText = false };
            panel.Add(info);
            var list = new ScrollView();
            panel.Add(list);
            var footer = new VisualElement { name = "PreviewActions" };
            footer.Add(new Button(ClosePreview) { text = "取消", name = "CancelEdit" });
            panel.Add(footer);
            void Error(string reason)
            {
                info.text = reason;
                info.AddToClassList("gp-error");
            }
            void Report(GraphReport report)
            {
                Error("无法应用，请检查以下问题");
                foreach (var issue in report.issues) list.Add(new Label($"{issue.node} {issue.port}  {issue.message}") { enableRichText = false });
            }
            try
            {
                var before = GraphWorkflow.Inspect(graph);
                if (!before.IsValid) { Report(before); return; }
                edit = edit.Copy();
                if (edit.op == "layout")
                {
                    var ids = edit.ids?.Select(GraphTransaction.ParseId) ?? window.GraphView.NodeViews.Keys;
                    edit.layoutSizes = ids.Distinct().Where(window.GraphView.NodeViews.ContainsKey)
                        .ToDictionary(id => id, id => MeasureNode(window.GraphView.NodeViews[id]));
                }
                var edits = new[] { edit };
                var result = window.Context.Session.Preview(edits);
                if (result.Graph == null) { Report(result.Report); return; }
                var diff = result.Diff;
                info.text = diff.Changed ? $"{diff.changes.Count} 项变化 · 可一次撤销" : "没有变化";
                if (!diff.Changed) return;
                if (edit.op == "replace") list.Add(new Label("仅迁移同名同类型的注册参数，保留现有连线和分组。"));
                if (edit.op == "insert") list.Add(new Label("应用后可继续连接其他输入。"));
                ShowChanges(list, diff);
                var apply = new Button { text = "应用", name = "ApplyEdit" };
                apply.clicked += () =>
                {
                    if (previewPanel != panel || window.GraphProcessor != graph) return;
                    apply.SetEnabled(false);
                    var current = GraphWorkflow.Inspect(graph);
                    if (window.Context.Session.IsEditing || state != window.EditDocument.Revision || !current.IsValid || GraphDiff.Between(before, current).Changed)
                    {
                        Error("图已变化，请关闭后重新预览。");
                        return;
                    }
                    var live = window.Context.Session.Execute(edits);
                    if (live.Graph == null) { Report(live.Report); return; }
                    ClosePreview();
                    window.RefreshInspectorPanel();
                    window.Toolbar.RefreshStatus();
                    if (edit.op == "layout" && edit.ids == null) window.GraphView.FrameAll();
                };
                footer.Add(apply);
            }
            catch (Exception ex) { Error(ex.GetBaseException().Message); }
        }

        public void Dispose() => ClosePreview();
    }
}
#endif
