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
        private readonly GraphEditorElement window;
        internal GraphPreviewController(GraphEditorElement window) => this.window = window;

        internal bool IsOpen => previewPanel != null;

        private VisualElement previewPanel;

        internal void AddEditActions(ContextualMenuPopulateEvent evt)
        {
            var hit = evt.target as VisualElement;
            var port = (hit as BasePortView ?? hit?.GetFirstAncestorOfType<BasePortView>())?.ViewModel;
            if (GraphVariableController.CanPromote(port)) evt.menu.AppendAction("提升为变量", _ => window.Variables.PromoteVariable(port));
            if (window.GraphProcessor.NodeDefinitions == null || !(evt.target is VisualElement target)) return;
            var edge = (target as BaseConnectionView ?? target.GetFirstAncestorOfType<BaseConnectionView>())?.ViewModel;
            var point = evt.mousePosition;
            if (window.Library != null && edge != null && edge.Model.data == null)
                evt.menu.AppendAction("在线上插入…", _ => window.Library.OpenInsertion(edge, point));
        }

        internal void ClosePreview()
        {
            previewPanel?.RemoveFromHierarchy();
            previewPanel = null;
        }

        private static string DescribeChange(GraphChange change)
        {
            string Value(object v) => v is int[] xy ? $"({xy[0]}, {xy[1]})" : v?.ToString() ?? "—";
            if (change.op == "setGraphData" || change.op == "setNodeData" || change.op == "setConnectionData")
            {
                var target = change.op == "setGraphData" ? "图" : (change.op == "setNodeData" ? "节点 #" : "连线 #") + change.id;
                return $"修改{target} · {change.parameter}   {Value(change.before)} → {Value(change.after)}";
            }
            var path = change.link;
            if (change.op == "reorderDynamicPorts") return $"调整动态端口顺序 #{change.id}";
            if (change.op == "setPort") return $"修改端口 #{change.id} · {change.parameter}";
            if (change.op is "addDynamicPort" or "removeDynamicPort" or "addInstancePort" or "removeInstancePort")
                return $"{(change.after != null ? "添加端口" : "移除端口")} #{change.id} · {change.parameter}";
            if (path != null) return (change.op == "connect" ? "+ 连接" : change.op == "disconnect" ? "− 断开" : change.op == "reconnect" ? "更改端点" : "调整顺序") +
                $"   {path.from}.{path.fromPort} → {path.to}.{path.toPort}";
            if (change.before is GraphNodeInfo removed) return $"− 移除   {removed.type}   #{removed.id}";
            if (change.after is GraphNodeInfo node) return $"+ 新增   {node.type}   #{node.id}   ({node.x}, {node.y})";
            var action = change.before == null ? "新增" : change.after == null ? "移除" : "修改";
            var item = change.after ?? change.before;
            if (item is GraphDocumentV3.Frame frame) return $"{action}分组   {frame.name}   #{frame.id}";
            if (item is GraphDocumentV3.Note note) return $"{action}便签   {note.title}   #{note.id}";
            if (item is GraphVariable variable) return $"{action}变量   {variable.name}   ({variable.kind})";
            var name = change.op == "move" ? "移动" : change.op == "changeNodeType" ? "节点类型变化" : change.parameter;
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
                var original = GraphRuntimeUtil.Clone(data).CreateProcessor();
                var before = GraphWorkflow.Inspect(original);
                var after = GraphWorkflow.Inspect(window.GraphProcessor);
                if (!before.IsValid || !after.IsValid) throw new InvalidOperationException("图结构异常，请先查看诊断。");
                var diff = GraphDiff.Between(before, after);
                info.text = $"{diff.changes.Count} 项差异 · 业务数据、节点、位置、连线、黑板、分组和便签";
                var list = new ScrollView();
                panel.Add(list);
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

        internal void PreviewEdit(string title, GraphEdit edit) => PreviewBatch(title, new[] { edit });

        internal void PreviewBatch(string title, IReadOnlyList<GraphEdit> batch)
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
                if (batch.Count == 0) { info.text = "没有变化"; return; }
                var edits = batch.Select(item => item.Copy()).ToArray();
                var result = window.Context.Session.Preview(edits);
                if (result.Graph == null) { Report(result.Report); return; }
                var diff = result.Diff;
                info.text = diff.Changed ? $"{diff.changes.Count} 项变化 · 可一次撤销" : "没有变化";
                if (!diff.Changed) return;
                var single = edits.Length == 1 ? edits[0] : null;
                if (single?.op == "insert") list.Add(new Label("应用后可继续连接其他输入。"));
                ShowChanges(list, diff);
                var apply = new Button { text = "应用", name = "ApplyEdit" };
                apply.clicked += () =>
                {
                    if (previewPanel != panel || window.GraphProcessor != graph) return;
                    apply.SetEnabled(false);
                    var current = GraphWorkflow.Inspect(graph);
                    if (window.Context.Session.IsEditing || state != window.EditDocument.Revision || GraphDiff.Between(before, current, useDisplayRules: false).Changed)
                    {
                        Error("图已变化，请关闭后重新预览。");
                        return;
                    }
                    var live = window.Context.Session.Execute(edits);
                    if (live.Graph == null) { Report(live.Report); return; }
                    ClosePreview();
                    window.RefreshInspectorPanel();
                    window.Toolbar.RefreshStatus();
                };
                footer.Add(apply);
            }
            catch (Exception ex) { Error(ex.GetBaseException().Message); }
        }

        public void Dispose() => ClosePreview();
    }
}
#endif
