#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    internal sealed partial class GraphLibraryController
    {
        internal void OpenReplacement(BaseNodeProcessor node, Vector2 position) => OpenPicker(position, null, node, null);
        internal void OpenInsertion(BaseConnectionProcessor edge, Vector2 position) => OpenPicker(position, null, null, edge);

        private void AddOperationRows(LibraryPane pane, List<NodeDescriptor> entries)
        {
            var registry = window.GraphProcessor.NodeDefinitions;
            if (registry == null) return;
            var edge = pane.Edge;
            foreach (var entry in entries)
            {
                var def = registry.Find(entry.Type);
                if (def == null || pane.Replace?.ModelType == entry.Type) continue;
                if (edge != null)
                {
                    foreach (var input in entry.Ports.Where(p => p.IsActive && p.IsExecution == edge.FromPort.IsExecution && BaseGraphProcessor.ArePortsCompatible(edge.FromPort, p)))
                    foreach (var output in entry.Ports.Where(p => p.IsActive && p.IsExecution == edge.ToPort.IsExecution && BaseGraphProcessor.ArePortsCompatible(p, edge.ToPort)))
                    {
                        var edit = GraphEdit.Unlink(edge);
                        edit.op = "insert";
                        edit.id = GraphWorkflow.Id(GraphProcessorUtil.GenerateId());
                        edit.type = def.Key;
                        edit.input = input.Name;
                        edit.output = output.Name;
                        pane.Rows.Add(new LibraryItem { Descriptor = entry, Insert = edit,
                            Caption = $"{entry.Title}   ·   {input.DisplayName ?? input.Name} → {output.DisplayName ?? output.Name}  ·  {entry.Category}" });
                    }
                    continue;
                }
                if (!pane.Plans.TryGetValue(entry.Type, out var plan))
                {
                    try { plan = GraphReplacementService.Analyze(pane.Replace, def.Key); }
                    catch (Exception ex)
                    {
                        pane.Empty.text = "无法生成替换方案 · " + ex.GetBaseException().Message;
                        continue;
                    }
                    pane.Plans.Add(entry.Type, plan);
                }
                if (plan.Compatibility == ReplacementCompatibility.None && !pane.ShowAll) continue;
                string level = plan.Compatibility == ReplacementCompatibility.Full ? "完全兼容" :
                    plan.Compatibility == ReplacementCompatibility.Partial ? "部分兼容" : "不兼容";
                pane.Rows.Add(new LibraryItem { Descriptor = entry, Plan = plan,
                    Caption = $"{entry.Title}   ·   {level}   {plan.KeptLinks}/{plan.LinkCount}  ·  {entry.Category}" });
            }
            if (pane.Replace != null)
            {
                var sorted = pane.Rows.OrderBy(r => r.Plan.Compatibility).ToArray();
                pane.Rows.Clear();
                pane.Rows.AddRange(sorted);
            }
        }

        private bool Current(LibraryPane pane)
        {
            if (pane != popupLibrary) return false;
            if (pane.Revision == window.EditDocument.Revision && !window.Context.Session.IsEditing) return true;
            CloseLibraryPopup();
            window.ShowNotification(new GUIContent("图已变化，请重新选择"));
            return false;
        }

        private void ChooseOperation(LibraryPane pane, LibraryItem item)
        {
            if (!Current(pane)) return;
            HideLibraryPreview();
            if (item.Insert != null)
            {
                CloseLibraryPopup();
                window.PreviewEdit("在线上插入", item.Insert);
                return;
            }
            if (item.Plan.HasLoss) ShowMapping(pane, item.Plan);
            else ApplyReplacement(pane, item.Plan, false);
        }

        private void ApplyReplacement(LibraryPane pane, GraphReplacementPlan plan, bool confirmed)
        {
            if (!Current(pane)) return;
            HideLibraryPreview();
            ClearGhost();
            var edits = new[] { plan.BuildEdit(confirmed) };
            var session = window.Context.Session;
            var result = session.Preview(edits);
            if (result.Graph != null)
            {
                CloseLibraryPopup();
                result = session.Execute(edits);
            }
            if (result.Graph == null)
            {
                window.ShowNotification(new GUIContent(result.Report.issues[0].message));
                return;
            }
            window.RefreshInspectorPanel();
            window.Toolbar.RefreshStatus();
        }

        private void ShowMapping(LibraryPane pane, GraphReplacementPlan initial)
        {
            var box = pane.List.parent;
            var sheet = new VisualElement { name = "ReplacementMapping" };
            sheet.StretchToParentSize();
            sheet.style.backgroundColor = BlueprintArt.ColorOf("#24282f");
            sheet.style.paddingLeft = sheet.style.paddingRight = sheet.style.paddingTop = sheet.style.paddingBottom = 10;
            box.Add(sheet);
            pane.Mapping = sheet;
            sheet.focusable = true;
            sheet.Focus();
            sheet.Add(new Label(initial.Source.Title + "  →  " + initial.Sample.Title) { style = { unityFontStyleAndWeight = FontStyle.Bold } });
            var scroll = new ScrollView();
            sheet.Add(scroll);
            var summary = new Label { name = "ReplacementLoss", style = { whiteSpace = WhiteSpace.Normal, color = BlueprintArt.ColorOf("#ffc76b") } };
            sheet.Add(summary);
            var actions = new VisualElement { name = "PreviewActions" };
            sheet.Add(actions);
            actions.Add(new Button(() => BackToResults(pane)) { text = "返回" });
            var plan = initial;
            var apply = new Button(() => ApplyReplacement(pane, plan, true)) { name = "ApplyReplacement" };
            actions.Add(apply);
            void Draw()
            {
                scroll.Clear();
                void Fields(bool isPort, IReadOnlyDictionary<string,string[]> choices, IReadOnlyDictionary<string,string> map)
                {
                    if (map.Count == 0) return;
                    scroll.Add(new Label(isPort ? "已连接端口" : "注册参数") { style = { marginTop = 10, color = BlueprintArt.ColorOf("#99ceff") } });
                    foreach (var pair in map)
                    {
                        var names = choices[pair.Key].ToList();
                        var labels = new List<string> { isPort ? "断开" : "不迁移" };
                        labels.AddRange(names);
                        var field = new DropdownField(pair.Key, labels, names.IndexOf(pair.Value) + 1)
                            { name = (isPort ? "MapPort-" : "MapParameter-") + pair.Key };
                        field.labelElement.style.minWidth = 90;
                        scroll.Add(field);
                        field.RegisterValueChangedCallback(_ =>
                        {
                            if (!Current(pane)) return;
                            var next = map.ToDictionary(m => m.Key, m => m.Value);
                            var value = field.index == 0 ? null : names[field.index - 1];
                            if (value != null)
                                foreach (var other in map.Where(m => m.Value == value)) next[other.Key] = null;
                            next[pair.Key] = value;
                            try
                            {
                                plan = GraphReplacementService.Analyze(initial.Source, initial.TypeKey,
                                    isPort ? next : plan.Ports, isPort ? plan.Parameters : next);
                                Draw();
                            }
                            catch (Exception ex)
                            {
                                field.SetValueWithoutNotify(labels[names.IndexOf(pair.Value) + 1]);
                                summary.text = ex.GetBaseException().Message;
                            }
                        });
                    }
                }
                Fields(true, plan.PortChoices, plan.Ports);
                Fields(false, plan.ParameterChoices, plan.Parameters);
                var dropped = plan.Parameters.Where(p => p.Value == null).Select(p => p.Key).ToArray();
                summary.text = $"断开 {plan.LinkCount - plan.KeptLinks} 条连线 · 不迁移 {dropped.Length} 个参数" +
                    (dropped.Length == 0 ? "" : "\n" + string.Join("、", dropped));
                apply.text = plan.HasLoss ? "确认损失并替换" : "应用替换";
                ShowGhost(plan);
            }
            Draw();
        }

        private void BackToResults(LibraryPane pane)
        {
            ClearGhost();
            pane.Mapping.RemoveFromHierarchy();
            pane.Mapping = null;
            pane.Search.Focus();
        }

        private VisualElement ghost;
        private readonly Dictionary<VisualElement, StyleFloat> dimmed = new Dictionary<VisualElement, StyleFloat>();
        private void ClearGhost()
        {
            ghost?.RemoveFromHierarchy();
            ghost = null;
            foreach (var pair in dimmed) pair.Key.style.opacity = pair.Value;
            dimmed.Clear();
        }

        private void ShowGhost(GraphReplacementPlan plan)
        {
            ClearGhost();
            var graph = window.GraphView;
            if (!graph.NodeViews.TryGetValue(plan.Source.ID, out var original) || original.ViewModel != plan.Source) return;
            // 预览和画布同级，避免 GraphView 的节点查询、全图取景和小地图收录临时节点。
            var canvas = graph.parent;
            var overlay = ghost = new VisualElement { name = "ReplacementGhost", pickingMode = PickingMode.Ignore };
            overlay.style.position = Position.Absolute;
            overlay.style.left = graph.layout.x;
            overlay.style.top = graph.layout.y;
            overlay.style.width = graph.layout.width;
            overlay.style.height = graph.layout.height;
            overlay.style.overflow = Overflow.Hidden;
            var view = GraphNodePreview.CreateView(graph, plan.Sample);
            var origin = original.ChangeCoordinatesTo(graph, Vector2.zero);
            view.style.transformOrigin = new TransformOrigin(0, 0);
            view.style.scale = new Scale(graph.viewTransform.scale);
            view.style.left = origin.x;
            view.style.top = origin.y;
            overlay.Add(view);
            foreach (var pair in plan.Ports)
                if (pair.Value != null && view.PortViews.TryGetValue(pair.Value, out var connected))
                {
                    connected.AddToClassList("gp-connected");
                    if (connected.ViewModel.ValueMode == PortValueMode.InputDefault && connected.Q(className: "gp-inline") is VisualElement field)
                        field.style.display = DisplayStyle.None;
                }
            var paths = new List<(BasePortView from, BasePortView to, Color color, bool dashed)>();
            void Dim(VisualElement element)
            {
                if (dimmed.ContainsKey(element)) return;
                dimmed.Add(element, element.style.opacity);
                element.style.opacity = .12f;
            }
            Dim(original);
            foreach (var pair in plan.Ports)
            {
                var source = plan.Source.Ports[pair.Key];
                var portView = pair.Value == null ? original.PortViews[pair.Key] : view.PortViews[pair.Value];
                bool input = source.Direction.IsInput();
                bool lost = pair.Value == null;
                bool pending = lost && plan.PortChoices[pair.Key].Length > 0;
                var color = BlueprintArt.ColorOf(pending ? "#ffc66d" : lost ? "#ff7277" : "#74e7ac");
                foreach (var link in source.Connections)
                {
                    var other = input ? link.FromPort : link.ToPort;
                    if (!graph.NodeViews.TryGetValue(other.Owner.ID, out var neighbor) || !neighbor.PortViews.TryGetValue(other.Name, out var target)) continue;
                    if (graph.ConnectionViews.TryGetValue(link, out var edge)) Dim(edge);
                    paths.Add((input ? target : portView, input ? portView : target, color, lost && !pending));
                }
            }
            overlay.generateVisualContent += ctx =>
            {
                var pen = ctx.painter2D;
                Vector2 Center(BasePortView portView) => portView.Connector.ChangeCoordinatesTo(overlay, portView.Connector.contentRect.center);
                foreach (var path in paths)
                {
                    if (path.from.panel == null || path.to.panel == null) continue;
                    var a = Center(path.from);
                    var b = Center(path.to);
                    var d = Vector2.right * Mathf.Max(36, Mathf.Abs(a.x - b.x) * .45f);
                    pen.strokeColor = path.color;
                    pen.lineWidth = 3;
                    pen.BeginPath();
                    if (!path.dashed) { pen.MoveTo(a); pen.BezierCurveTo(a + d, b - d, b); }
                    else
                    {
                        Vector2 At(float t) => Vector2.Lerp(Vector2.Lerp(a, a + d, t), Vector2.Lerp(a + d, b - d, t), t) * (1 - t) +
                            Vector2.Lerp(Vector2.Lerp(a + d, b - d, t), Vector2.Lerp(b - d, b, t), t) * t;
                        int count = Mathf.Clamp(Mathf.CeilToInt(Vector2.Distance(a, b) / 12), 5, 200);
                        for (int i = 0; i < count; ++i) { pen.MoveTo(At((float)i / count)); pen.LineTo(At((i + .55f) / count)); }
                    }
                    pen.Stroke();
                }
            };
            view.RegisterCallback<GeometryChangedEvent>(_ => overlay.MarkDirtyRepaint());
            canvas.Add(overlay);
        }
    }
}
#endif
