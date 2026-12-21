#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    public abstract partial class BaseGraphWindow
    {
        private VisualElement previewPanel;

        private BaseNodeProcessor[] SelectedNodes() => GraphView.selection.OfType<BaseNodeView>()
            .Select(v => v.ViewModel).OrderBy(n => n.ID).ToArray();

        internal void AddEditActions(ContextualMenuPopulateEvent evt)
        {
            var hit = evt.target as VisualElement;
            var port = (hit as BasePortView ?? hit?.GetFirstAncestorOfType<BasePortView>())?.ViewModel;
            if (CanPromote(port)) evt.menu.AppendAction("提升为变量", _ => PromoteVariable(port));
            var selected = SelectedNodes();
            if (selected.Length > 1)
                evt.menu.AppendAction($"布局所选节点 ({selected.Length})", _ => PreviewEdit("选区布局", new GraphEdit
                    { op = "layout", ids = selected.Select(n => GraphWorkflow.Id(n.ID)).ToArray() }));
            if (!(GraphProcessor is IGraphProfile profile) || !(evt.target is VisualElement target)) return;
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
                var candidate = GraphView.CreateTemporaryNode(entry.ModelType);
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

        private void AddBatchFields()
        {
            var nodes = SelectedNodes();
            if (nodes.Length < 2 || !(GraphProcessor is IGraphProfile profile)) return;
            var entries = nodes.Select(n => profile.Registry.Find(n.ModelType)).ToArray();
            if (entries.Any(e => e == null)) return;
            var section = new VisualElement { name = "BatchFields" };
            section.Add(new Label($"批量修改 · {nodes.Length} 个节点"));
            foreach (var p in entries[0].Parameters.Values)
            {
                if (entries.Any(e => e.Find(p.Name)?.ValueType != p.ValueType)) continue;
                if (p.ValueType == typeof(string)) Bind(new TextField(p.Label) { isDelayed = true }, p);
                else if (p.ValueType == typeof(int)) Bind(new IntegerField(p.Label) { isDelayed = true }, p);
                else if (p.ValueType == typeof(float)) Bind(new FloatField(p.Label) { isDelayed = true }, p);
                else if (p.ValueType == typeof(bool)) Bind(new Toggle(p.Label), p);
                else if (p.ValueType == typeof(long)) Bind(new LongField(p.Label) { isDelayed = true }, p);
                else if (p.ValueType == typeof(double)) Bind(new DoubleField(p.Label) { isDelayed = true }, p);
            }
            if (section.childCount == 1) section.Add(new Label("没有可批量修改的共同参数"));
            inspectorBody.Add(section);

            void Bind<T>(BaseField<T> field, GraphNodeRegistry.Parameter p)
            {
                var value = p.Read(nodes[0].Model);
                bool mixed = nodes.Where((n, i) => !Equals(value, entries[i].Find(p.Name).Read(n.Model))).Any();
                field.name = "Batch-" + p.Name;
                field.tooltip = mixed ? "当前值不同，修改后可预览全部变化" : "修改后预览";
                field.SetValueWithoutNotify((T)value);
                field.showMixedValue = mixed;
                field.RegisterValueChangedCallback(evt =>
                {
                    var proposal = evt.newValue;
                    field.SetValueWithoutNotify((T)value);
                    field.showMixedValue = mixed;
                    PreviewEdit("批量修改 · " + p.Label, new GraphEdit { op = "setMany", parameter = p.Name,
                        value = proposal, ids = nodes.Select(n => GraphWorkflow.Id(n.ID)).ToArray() });
                });
                section.Add(field);
            }
        }

        private void ClosePreview()
        {
            previewPanel?.RemoveFromHierarchy();
            previewPanel = null;
        }

        private static string DescribeChange(GraphChange change)
        {
            string Value(object v) => v is int[] xy ? $"({xy[0]}, {xy[1]})" : v?.ToString() ?? "—";
            var path = change.link;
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

        private void CompareAsset()
        {
            ClosePreview();
            var panel = previewPanel = CreateOverlay("EditPreview", "资产 → 当前画布 · 只读对比", ClosePreview);
            var info = new Label { enableRichText = false };
            panel.Add(info);
            try
            {
                if (unityGraphAsset && UnityEditor.SerializationUtility.HasManagedReferencesWithMissingTypes(unityGraphAsset))
                    throw new InvalidOperationException("资产存在缺失类型，请先恢复脚本或类型映射。");
                var data = GraphAsset?.LoadGraph();
                if (data == null) throw new InvalidOperationException("没有可比较的图资产。");
                var original = (BaseGraphProcessor)ViewModelFactory.ProduceViewModel(GraphRuntimeUtil.Clone(data));
                var before = GraphWorkflow.Inspect(original);
                var after = GraphWorkflow.Inspect(GraphProcessor);
                if (!before.IsValid || !after.IsValid) throw new InvalidOperationException("图结构异常，请先查看诊断。");
                var diff = GraphDiff.Between(before, after);
                info.text = $"{diff.changes.Count} 项差异 · 节点、注册参数、位置、连线、黑板、分组和便签";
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

        private static InternalVector2Int MeasureNode(BaseNodeView view)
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
            var graph = GraphProcessor;
            var state = context.Session.CurrentStateId;
            var panel = previewPanel = CreateOverlay("EditPreview", "变更预览 · " + title, ClosePreview);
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
                    var ids = edit.ids?.Select(GraphTransaction.ParseId) ?? GraphView.NodeViews.Keys;
                    edit.layoutSizes = ids.Distinct().Where(GraphView.NodeViews.ContainsKey)
                        .ToDictionary(id => id, id => MeasureNode(GraphView.NodeViews[id]));
                }
                var edits = new[] { edit };
                var result = context.Session.Preview(edits);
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
                    if (previewPanel != panel || GraphProcessor != graph) return;
                    apply.SetEnabled(false);
                    var current = GraphWorkflow.Inspect(graph);
                    if (context.Session.IsEditing || state != context.Session.CurrentStateId || !current.IsValid || GraphDiff.Between(before, current).Changed)
                    {
                        Error("图已变化，请关闭后重新预览。");
                        return;
                    }
                    var live = context.Session.Execute(edits);
                    if (live.Graph == null) { Report(live.Report); return; }
                    ClosePreview();
                    RefreshInspectorPanel();
                    RefreshStatus();
                    if (edit.op == "layout" && edit.ids == null) GraphView.FrameAll();
                };
                footer.Add(apply);
            }
            catch (Exception ex) { Error(ex.GetBaseException().Message); }
        }
    }
}
#endif
