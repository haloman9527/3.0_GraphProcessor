#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using System.Reflection;
using Sirenix.OdinInspector.Editor;
using UnityObject = UnityEngine.Object;
using Parameter = Atom.GraphProcessor.GraphNodeRegistry.Parameter;

namespace Atom.GraphProcessor.Editors
{
    internal sealed class GraphInspectorController : IDisposable
    {
        private readonly BaseGraphWindow window;
        internal GraphInspectorController(BaseGraphWindow window) => this.window = window;

        private VisualElement inspectorBody => window.Panels.InspectorBody;
        private Label inspectorHint => window.Panels.InspectorHint;
        internal bool IsBound => inspectedNode != null && window.Context.Session.Graph.Nodes.TryGetValue(inspectedNode.ID, out var active) && active == inspectedNode;

        private PropertyTree propertyTree;

        private IVisualElementScheduledItem inspectorRefresh;

        internal void RequestInspectorRefresh(BaseGraphView source)
        {
            // 框选、粘贴和切换节点会连续改变选择，等本轮操作结束后只构建一次属性面板。
            if (source != window.GraphView || inspectorBody == null || inspectorRefresh != null) return;
            if (!window.SelectionTools.Tracing && !GraphProcessorEditorSettings.InspectorActive.Value) return;
            inspectorRefresh = window.rootVisualElement.schedule.Execute(() =>
            {
                inspectorRefresh = null;
                if (source == window.GraphView) window.RefreshInspectorPanel();
            });
        }

        private void CancelInspectorRefresh()
        {
            inspectorRefresh?.Pause();
            inspectorRefresh = null;
        }


        internal void RefreshPanel()
        {
            CancelInspectorRefresh();
            if (window.GraphView != null) window.SelectionTools.RefreshTrace();
            if (inspectorBody == null || window.GraphView == null || !GraphProcessorEditorSettings.InspectorActive.Value)
                return;

            DisposeProperties();
            inspectorBody.Clear();
            var selectedCount = window.GraphView.selection.Count;
            if (selectedCount != 0) window.Variables.ClearVariableSelection();
            if (selectedCount == 0 && window.Variables.DrawVariableInspector()) return;
            inspectorHint.style.display = selectedCount == 1 && window.GraphView.selection[0] is BaseNodeView ? DisplayStyle.None : DisplayStyle.Flex;
            inspectorHint.text = selectedCount == 0 ? "图概览" : $"已选择 {selectedCount} 项";
            window.Toolbar.RefreshBreadcrumbs();
            if (selectedCount == 0)
            {
                var graphInfo = new Label($"节点  {window.GraphProcessor?.Model?.nodes?.Count ?? 0}\n连线  {window.GraphProcessor?.Model?.connections?.Count ?? 0}\n分组  {window.GraphProcessor?.Model?.groups?.Count ?? 0}\n便签  {window.GraphProcessor?.Model?.notes?.Count ?? 0}");
                graphInfo.style.whiteSpace = WhiteSpace.Normal;
                graphInfo.style.color = new Color(0.82f, 0.86f, 0.95f, 0.95f);
                inspectorBody.Add(graphInfo);
                return;
            }

            if (selectedCount > 1)
            {
                DrawSelectionSummary();
                return;
            }
            var subgraphAssets = CollectSelectedSubgraphAssets();
            if (subgraphAssets.Count > 0)
            {
                var sectionTitle = new Label("关联子图");
                sectionTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
                sectionTitle.style.marginTop = 6;
                sectionTitle.style.marginBottom = 4;
                inspectorBody.Add(sectionTitle);

                for (var i = 0; i < subgraphAssets.Count; i++)
                {
                    var subgraphAsset = subgraphAssets[i];
                    var btnOpenSubgraph = new Button(() => window.OpenSubgraph(subgraphAsset));
                    btnOpenSubgraph.text = $"打开 {(subgraphAsset as UnityObject)?.name ?? subgraphAsset.GraphType.Name}";
                    btnOpenSubgraph.style.marginBottom = 2;
                    inspectorBody.Add(btnOpenSubgraph);
                }
            }

            foreach (var item in window.GraphView.selection)
            {
                var title = new Label(item.GetType().Name);
                title.style.unityFontStyleAndWeight = FontStyle.Bold;
                title.style.marginTop = 6;
                inspectorBody.Add(title);
                if (item is BaseNodeView node)
                {
                    if (node.ViewModel.Header is IBlueprintHeader header)
                    {
                        title.RemoveFromHierarchy();
                        var summary = new VisualElement { name = "InspectorSummary" };
                        var icon = new VisualElement { name = "InspectorIcon" };
                        var glyph = BlueprintArt.Glyph(header.IconName, 23);
                        glyph.tintColor = node.ViewModel.TitleColor.ToColor();
                        icon.style.backgroundColor = Color.Lerp(BlueprintArt.ColorOf("#21242a"), glyph.tintColor, .15f);
                        icon.Add(glyph);
                        summary.Add(icon);
                        var labels = new VisualElement();
                        labels.Add(new Label(node.ViewModel.Title) { name = "SummaryTitle" });
                        labels.Add(new Label($"{header.Category}　·　#{node.ViewModel.ID:000}") { name = "SummaryMeta" });
                        summary.Add(labels);
                        inspectorBody.Add(summary);
                        window.DrawNodeProperties(node, inspectorBody);
                        continue;
                    }
                    title.text = node.ViewModel.Title;
                    title.AddToClassList("gp-title");
                    var meta = new Label($"{node.ViewModel.ModelType.Name}   ·   #{node.ViewModel.ID}");
                    meta.AddToClassList("gp-meta");
                    inspectorBody.Add(meta);
                    window.DrawNodeProperties(node, inspectorBody);
                }
                else if (item is GroupView group)
                {
                    title.text = group.ViewModel.GroupName;
                    inspectorBody.Add(new Label($"成员节点  {group.ViewModel.Nodes.Count}"));
                    AddGroupSizeFields(group);
                }
                else if (item is StickyNoteView note)
                    inspectorBody.Add(new Label(note.ViewModel.Title));
                else if (item is BaseConnectionView connection)
                    inspectorBody.Add(new Label($"{connection.ViewModel.FromNodeID}:{connection.ViewModel.FromPortName} -> {connection.ViewModel.ToNodeID}:{connection.ViewModel.ToPortName}"));
            }

        }

        // 多选只列出对象身份，不创建属性控件、编辑草稿或子图操作。
        private void DrawSelectionSummary()
        {
            var summary = new VisualElement { name = "SelectionSummary" };
            foreach (var item in window.GraphView.selection)
            {
                var text = item switch
                {
                    BaseNodeView node => $"节点  {node.ViewModel.Title}  ·  #{node.ViewModel.ID}",
                    GroupView group => $"分组  {group.ViewModel.GroupName}  ·  #{group.ViewModel.ID}",
                    StickyNoteView note => $"便签  {note.ViewModel.Title}  ·  #{note.ViewModel.ID}",
                    BaseConnectionView edge => $"连线  #{edge.ViewModel.FromNodeID}.{edge.ViewModel.FromPortName} → #{edge.ViewModel.ToNodeID}.{edge.ViewModel.ToPortName}",
                    _ => item.GetType().Name
                };
                summary.Add(new Label(text) { enableRichText = false, tooltip = text });
            }
            inspectorBody.Add(summary);
        }

        private void AddGroupSizeFields(GroupView group)
        {
            var model = group.ViewModel;
            var manual = new Toggle("手动尺寸") { name = "ManualGroupSize", value = model.ManualSize };
            var size = new Vector2IntField("宽度 / 高度") { name = "GroupSize", value = new Vector2Int(model.Size.x, model.Size.y) };
            size.SetEnabled(model.ManualSize);
            manual.RegisterValueChangedCallback(evt =>
            {
                var rect = group.GetPosition();
                var dimensions = evt.newValue && rect.width > 0 && rect.height > 0
                    ? rect.size.ToInternalVector2Int() : model.Size;
                group.SetBounds(dimensions, evt.newValue);
                size.SetValueWithoutNotify(new Vector2Int(model.Size.x, model.Size.y));
                size.SetEnabled(evt.newValue);
            });
            size.RegisterValueChangedCallback(evt =>
            {
                if (!model.ManualSize) return;
                var dimensions = new InternalVector2Int(Mathf.Max(1, evt.newValue.x), Mathf.Max(1, evt.newValue.y));
                group.SetBounds(dimensions, true);
                size.SetValueWithoutNotify(new Vector2Int(dimensions.x, dimensions.y));
            });
            inspectorBody.Add(manual);
            inspectorBody.Add(size);
        }

        private List<IGraphAsset> CollectSelectedSubgraphAssets()
        {
            var result = new List<IGraphAsset>(4);
            if (window.GraphView == null)
                return result;

            var set = new HashSet<IGraphAsset>();
            foreach (var item in window.GraphView.selection)
            {
                if (!(item is BaseNodeView nodeView))
                    continue;

                var model = nodeView.ViewModel?.Model;
                if (model == null)
                    continue;

                var modelType = model.GetType();
                var fields = modelType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (var i = 0; i < fields.Length; i++)
                {
                    var field = fields[i];
                    if (!typeof(UnityObject).IsAssignableFrom(field.FieldType))
                        continue;

                    var value = field.GetValue(model);
                    if (value is IGraphAsset graphAsset && set.Add(graphAsset))
                        result.Add(graphAsset);
                }
            }

            return result;
        }

        internal void AddNodeProperties(BaseNodeView node, VisualElement container)
        {
            var model = node.ViewModel.Model;
            if (model is GraphVariableNode link)
            {
                var variable = window.Variables.FindVariable(link.variableId);
                if (variable == null) { container.Add(new Label("引用的变量已丢失")); return; }
                container.Add(new Label($"{variable.kind}   ·   {GraphVariableController.ScopeLabel(variable.scope)}"));
                container.Add(new Button(() => { window.Variables.RevealVariable(variable); window.Variables.SelectVariable(variable.id); }) { text = "在黑板中编辑变量", name = "OpenVariable" });
                return;
            }
            var entry = (window.GraphProcessor as IGraphProfile)?.Registry.Find(model.GetType());
            if (model is MissingGraphNode missing)
            {
                container.Add(new Label($"{missing.typeKey} · v{missing.schemaVersion}\n原类型缺失，已禁止覆盖。请恢复脚本并重新加载。")
                    { style = { whiteSpace = WhiteSpace.Normal } });
                foreach (var edge in window.GraphProcessor.Model.connections)
                    if (edge != null && (edge.fromNode == missing.id || edge.toNode == missing.id))
                        container.Add(new Label($"#{edge.fromNode}.{edge.fromPort} → #{edge.toNode}.{edge.toPort}") { enableRichText = false });
                return;
            }
            if (entry != null)
            {
                AddRegisteredFields(node, container, entry);
                return;
            }

            propertyTree = PropertyTree.Create(model);
            var tree = propertyTree;
            container.Add(new IMGUIContainer(() =>
            {
                if (tree != propertyTree) return;
                var before = InspectorChange.Capture(node.ViewModel);
                EditorGUI.BeginChangeCheck();
                tree.BeginDraw(false);
                foreach (var property in tree.EnumerateTree(false, true))
                    if (property.Path != nameof(BaseNode.id) && property.Path != nameof(BaseNode.position)) property.Draw();
                tree.EndDraw();
                if (EditorGUI.EndChangeCheck()) before?.Commit(window.Context);
            }));
            AddPorts();
            void AddPorts()
            {
                foreach (var port in node.ViewModel.Ports.Values)
                {
                    var prefix = port.Direction.IsInput() ? "输入" : "输出";
                    container.Add(new Label($"{prefix}   {port.Name}   ·   {port.PortType.Name}   ({port.Connections.Count})"));
                }
            }
        }

        private void DisposeProperties()
        {
            if (window.Context != null) window.Context.Session.Changed -= RefreshRegistered;
            inspectedNode = null;
            refreshFields = refreshLinks = refreshResults = null;
            foreach (var draft in propertyDrafts) draft.Dispose();
            propertyDrafts.Clear();
            window.Context?.ClearBindings();
            propertyTree?.Dispose();
            propertyTree = null;
        }

        private readonly List<PropertyDraft> propertyDrafts = new List<PropertyDraft>();
        private Action refreshFields, refreshLinks, refreshResults;
        private BaseNodeProcessor inspectedNode;

        private void AddRegisteredFields(BaseNodeView view, VisualElement body, GraphNodeRegistry.Definition entry)
        {
            if (inspectedNode != null) DisposeProperties();
            var node = inspectedNode = view.ViewModel;
            var inline = new HashSet<string>();
            var inputs = new VisualElement();
            var advanced = new VisualElement();
            var related = new VisualElement();
            foreach (var input in node.InPorts)
            {
                if (input.IsExecution) continue;
                var p = input.BoundParameter;
                if (p == null && !(input is BlueprintPort) && (input.Capacity != BasePort.Capacity.Single ||
                    input.IsWildcard || input.IsVariablePin || node.Definition == null)) continue;
                var slot = new VisualElement();
                inputs.Add(slot);
                slot.AddToClassList("bp-slot");
                if (p != null) inline.Add(p.Name);
                var field = p == null ? null : MakeField(p, input);
                var saved = new Label();
                saved.AddToClassList("gp-saved");
                BaseConnectionProcessor source = null;
                void Sync()
                {
                    var edge = input.Connections.Count > 0 ? input.Connections[0] : null;
                    if (slot.childCount == 0 || edge != source)
                    {
                        slot.Clear();
                        source = edge;
                        if (edge == null) slot.Add(field ?? new Button(() => ChooseSource(input)) { text = input.Name + "　选择来源" });
                        else
                        {
                            slot.Add(Link(input.Name, edge, true, input.DisplayName));
                            if (p != null) slot.Add(saved);
                        }
                    }
                    slot.style.display = input.IsActive && (edge != null || p == null || p.Editor.IsVisible(node.Model)) ? DisplayStyle.Flex : DisplayStyle.None;
                    if (slot.Q("PinDot") == null)
                    {
                        var dot = new VisualElement { name = "PinDot", pickingMode = PickingMode.Ignore };
                        dot.style.backgroundColor = view.PortViews[input.Name].portColor;
                        slot.Add(dot);
                    }
                    if (source != null && p != null) saved.text = $"断开后恢复   {p.Read(node.Model)}";
                }
                Sync();
                refreshFields += Sync;
            }
            var outputs = new VisualElement();
            foreach (var output in node.OutPorts)
            {
                if (output.ValueMode == PortValueMode.OutputConstant && output.BoundParameter is Parameter parameter)
                {
                    outputs.Add(MakeField(parameter, output));
                    inline.Add(parameter.Name);
                }
                else if (output.ValueMode == PortValueMode.OutputComputed)
                {
                    var row = new VisualElement();
                    row.AddToClassList("gp-result-row");
                    row.Add(new Label(output.DisplayName ?? output.Name));
                    var result = new Label { name = "Preview-" + output.Name };
                    result.AddToClassList("gp-result");
                    row.Add(result);
                    outputs.Add(row);
                    void SyncResult() => window.Context.Preview(output, result);
                    SyncResult();
                    refreshResults += SyncResult;
                }
            }
            var groups = entry.Parameters.Values.Where(p => !inline.Contains(p.Name)).OrderBy(p => p.Editor.Order)
                .GroupBy(p => p.Editor.Group ?? "");
            foreach (var group in groups)
            {
                if (group.Key.Length == 0)
                {
                    foreach (var p in group) advanced.Add(MakeField(p, null));
                    continue;
                }
                var fold = new Foldout { text = group.Key, value = true, name = "PropertyGroup-" + group.Key };
                foreach (var p in group) fold.Add(MakeField(p, null));
                advanced.Add(fold);
                void SyncGroup() => fold.style.display = group.Any(p => p.Editor.IsVisible(node.Model)) ? DisplayStyle.Flex : DisplayStyle.None;
                SyncGroup();
                refreshFields += SyncGroup;
            }
            void RefreshLinks()
            {
                related.Clear();
                if (node.Header != null)
                {
                    foreach (var port in node.Ports.Values)
                    {
                        if (port.IsWildcard || port.IsVariablePin)
                            related.Add(new Label($"{port.DisplayName ?? port.Name} · {(port.PortType == typeof(object) ? "通配" : port.PortType.Name)}"));
                        if (!port.IsActive && port.Connections.Count != 0) related.Add(new Label($"{port.Name} 已停用，保留原连线"));
                    }
                    var ids = new HashSet<long>();
                    foreach (var port in node.Ports.Values)
                    foreach (var edge in port.Connections)
                    {
                        var target = port.Direction.IsInput() ? edge.FromNodeID : edge.ToNodeID;
                        ids.Add(target);
                    }
                    foreach (var id in ids.OrderBy(id => id))
                        if (window.GraphProcessor.Nodes.TryGetValue(id, out var other)) related.Add(window.SelectionTools.RelatedButton(other));
                    return;
                }
                foreach (var port in node.Ports.Values)
                {
                    bool input = port.Direction.IsInput();
                    if (input && (port is BlueprintPort || port.ValueMode == PortValueMode.InputDefault)) continue;
                    if (port.Connections.Count == 0)
                        related.Add(new Label($"{(input ? "输入" : "输出")}   {port.Name}   ·   {port.PortType.Name}"));
                    foreach (var edge in port.Connections) related.Add(Link(port.Name, edge, input));
                }
            }
            RefreshLinks();
            refreshLinks = RefreshLinks;
            Section("输入参数", inputs);
            Section("输出参数", outputs);
            if (node.Header is IBlueprintHeader header && header.IconName == "curve") advanced.Add(BlueprintCurve.Create(node, window.Context));
            Section("高级配置", advanced);
            Section("关联节点", related);
            window.Context.Session.Changed += RefreshRegistered;

            VisualElement MakeField(Parameter parameter, PortProcessor port)
            {
                var field = PortFieldFactory.Create(window.Context, node, parameter, port, false, out var refresh, propertyDrafts.Add);
                refreshFields += refresh;
                return field;
            }
            void Section(string heading, VisualElement content)
            {
                if (content.childCount == 0) return;
                var label = new VisualElement();
                label.AddToClassList("gp-section");
                if (content == inputs) label.AddToClassList("bp-first");
                if (heading == "关联节点")
                {
                    label.AddToClassList("bp-links");
                    var expand = new Button { text = "▼  关联节点" };
                    expand.clicked += () =>
                    {
                        bool show = content.style.display.value == DisplayStyle.None;
                        content.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                        expand.text = show ? "▼  关联节点" : "▶  关联节点";
                    };
                    label.Add(expand);
                }
                else
                {
                    label.Add(BlueprintArt.Glyph(heading == "输入参数" ? "graph" : "config", 16, "#96a7bd"));
                    label.Add(new Label(heading));
                }
                body.Add(label);
                body.Add(content);
                if (content == related) return;
                void SyncSection() => label.style.display = content.style.display = content.Children().Any(c => c.style.display.value != DisplayStyle.None)
                    ? DisplayStyle.Flex : DisplayStyle.None;
                SyncSection();
                refreshFields += SyncSection;
            }
            VisualElement Link(string name, BaseConnectionProcessor edge, bool input, string label = null)
            {
                var row = new VisualElement();
                row.AddToClassList("gp-link");
                row.Add(new Label(label ?? name));
                var target = input ? edge.FromNodeID : edge.ToNodeID;
                var origin = window.CreateNodeLink(target);
                origin.name = "Origin-" + name;
                origin.AddToClassList("gp-origin");
                origin.Add(BlueprintArt.Glyph("path", 14, "#a1cfff"));
                origin.Add(new Label(window.GraphProcessor.Nodes[target].Title));
                var socket = new VisualElement();
                socket.AddToClassList("bp-socket");
                row.Add(socket);
                socket.Add(origin);
                var cut = new Button(() => window.Context.Disconnect(edge)) { tooltip = "断开" + name, name = "Disconnect-" + name };
                cut.Add(BlueprintArt.Glyph("unlink", 15));
                socket.Add(cut);
                return row;
            }
        }

        private void ChooseSource(PortProcessor input)
        {
            var menu = new UnityEditor.GenericMenu();
            foreach (var node in window.GraphProcessor.Nodes.Values)
            foreach (var output in node.OutPorts)
                if (node != input.Owner && window.GraphProcessor.CanConnect(output, input, out _))
                    menu.AddItem(new GUIContent($"{node.Title} #{node.ID} · {output.Name}"), false,
                        () => window.Context.Do(new ConnectCommand(window.GraphProcessor, output, input)));
            if (menu.GetItemCount() == 0) menu.AddDisabledItem(new GUIContent("没有兼容的输出"));
            menu.ShowAsContext();
        }


        private void RefreshRegistered(GraphChangeSet change)
        {
            var node = inspectedNode;
            if (node == null || !window.Context.Session.Graph.Nodes.TryGetValue(node.ID, out var active) || node != active) return;
            var links = change.LinksChanged(node.ID) || change.TitlesChanged;
            if (links) refreshLinks?.Invoke();
            if (links || change.HasDirectChange(node.ID)) refreshFields?.Invoke();
            if (change.Affects(node.ID)) refreshResults?.Invoke();
        }

        public void Dispose()
        {
            CancelInspectorRefresh();
            DisposeProperties();
        }
    }
}
#endif
