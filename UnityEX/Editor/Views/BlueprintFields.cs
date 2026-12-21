#if UNITY_EDITOR
using System;
using Atom.UIElements;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using Parameter = Atom.GraphProcessor.GraphNodeRegistry.Parameter;

namespace Atom.GraphProcessor.Editors
{
    internal static class PortFieldFactory
    {
        internal static VisualElement Create(GraphViewContext context, BaseNodeProcessor node, Parameter parameter,
            PortProcessor port, bool inline, out Action refresh)
        {
            var label = inline ? null : parameter.Label;
            var type = parameter.ValueType;
            var choices = (port as BlueprintPort)?.Choices ?? (context.Session.Graph as IBlueprintDocument)?.Options(parameter.Name);
            Action update = null;
            VisualElement result;
            if (type == typeof(float)) result = Bind(new ScrubbableFloatField(label));
            else if (type == typeof(double)) result = Bind(new ScrubbableDoubleField(label));
            else if (type == typeof(int)) result = Bind(new ScrubbableIntegerField(label));
            else if (type == typeof(bool)) result = Bind(new Toggle(label));
            else if (type == typeof(Vector2)) result = Bind(new Vector2Field(label));
            else if (type == typeof(Vector3)) result = Bind(new Vector3Field(label));
            else if (type == typeof(Color)) result = Bind(new UnityEditor.UIElements.ColorField(label));
            else if (typeof(UnityEngine.Object).IsAssignableFrom(type))
                result = Bind(new UnityEditor.UIElements.ObjectField(label) { objectType = type, allowSceneObjects = false });
            else if (type.IsEnum) result = Bind(new EnumField(label, (Enum)parameter.Read(node.Model)));
            else if (type == typeof(string) && choices?.Length > 0)
                result = Bind(new DropdownField(label, new List<string>(choices), 0));
            else if (type == typeof(string)) result = Bind(new TextField(label) { isDelayed = true });
            else
            {
                var text = new Label();
                result = text;
                update = () => text.text = $"{parameter.Label}   {parameter.Read(node.Model)}";
            }
            result.name = (inline ? "Default-" : "Parameter-") + parameter.Name;
            result.tooltip = parameter.Label;
            if (result is DropdownField && result.Q(className: "unity-base-popup-field__arrow") is VisualElement arrow)
            {
                arrow.style.backgroundImage = StyleKeyword.None;
                arrow.generateVisualContent += ctx =>
                {
                    var center = arrow.contentRect.center;
                    var pen = ctx.painter2D;
                    pen.strokeColor = BlueprintArt.ColorOf("#e4e7ed");
                    pen.lineWidth = 1.6f;
                    pen.BeginPath();
                    pen.MoveTo(center + new Vector2(-4, -2));
                    pen.LineTo(center + new Vector2(0, 2));
                    pen.LineTo(center + new Vector2(4, -2));
                    pen.Stroke();
                };
            }
            if (type == typeof(bool))
            {
                result.AddToClassList("bp-toggle");
                result.Q("unity-checkmark")?.Add(new VisualElement { name = "SwitchThumb", pickingMode = PickingMode.Ignore });
            }
            if (inline) result.AddToClassList("gp-inline");
            if (result is IScrubbableField number)
                BindScrubber(number, context.Session, parameter.Name, () => context.Session.BeginParameterEdit(node, parameter.Name));
            if (inline)
            {
                // 输入框的鼠标事件不能启动父端口的拖线手势。
                result.RegisterCallback<MouseDownEvent>(e => e.StopPropagation());
                result.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            }
            refresh = update;
            refresh();
            return result;

            VisualElement Bind<T>(BaseField<T> field)
            {
                update = () => field.SetValueWithoutNotify((T)parameter.Read(node.Model));
                field.RegisterValueChangedCallback(evt =>
                {
                    if (field is IScrubbableField number && number.Scrubber.IsDragging) return;
                    if (port?.ValueMode == PortValueMode.InputDefault && port.Connections.Count > 0) { update(); return; }
                    try { context.SetParameter(node, parameter.Name, evt.newValue); }
                    catch (ArgumentException error) { context.graphWindow.ShowNotification(new GUIContent(error.Message)); }
                    update();
                });
                return field;
            }
        }

        internal static void BindScrubber(IScrubbableField field, GraphEditSession session, string name,
            Func<IGraphValueEdit<object>> begin)
        {
            var scrub = field.Scrubber;
            scrub.Grip.name = "Scrub-" + name;
            scrub.Grip.AddToClassList("gp-scrub");
            IGraphValueEdit<object> edit = null;
            scrub.CanStart = () => !session.IsEditing && !session.IsApplying;
            scrub.Started += () => edit = begin();
            scrub.ValueChanged += value => edit?.Update(value);
            scrub.Committed += () => End(true);
            scrub.Canceled += () => End(false);
            void End(bool commit)
            {
                using var current = edit;
                edit = null;
                if (commit) current?.Commit();
            }
        }
    }

    public abstract partial class BaseGraphWindow
    {
        private Action refreshFields;

        private void AddRegisteredFields(BaseNodeView view, VisualElement body, GraphNodeRegistry.Definition entry)
        {
            var node = view.ViewModel;
            var inline = new HashSet<string>();
            var inputs = new VisualElement();
            var advanced = new VisualElement();
            var related = new VisualElement();
            foreach (var input in node.InPorts)
            {
                if (input.IsExecution) continue;
                var p = input.BoundParameter;
                if (p == null && !(input is BlueprintPort)) continue;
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
                    void SyncResult() => context.Preview(output, result);
                    SyncResult();
                    refreshFields += SyncResult;
                }
            }
            foreach (var p in entry.Parameters.Values)
                if (!inline.Contains(p.Name)) advanced.Add(MakeField(p, null));
            void RefreshLinks()
            {
                related.Clear();
                if (node is IBlueprintHeader)
                {
                    var ids = new HashSet<long>();
                    foreach (var port in node.Ports.Values)
                    foreach (var edge in port.Connections)
                    {
                        var target = port.Direction.IsInput() ? edge.FromNodeID : edge.ToNodeID;
                        ids.Add(target);
                    }
                    foreach (var id in ids.OrderBy(id => id))
                        if (GraphProcessor.Nodes.TryGetValue(id, out var other)) related.Add(RelatedButton(other));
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
            refreshFields += RefreshLinks;
            Section("输入参数", inputs);
            Section("输出参数", outputs);
            Section("高级配置", advanced);
            if (node is IBlueprintHeader header && header.IconName == "curve") advanced.Add(BlueprintCurve.Create(node, context));
            Section("关联节点", related);
            context.Session.Changed += RefreshRegistered;

            VisualElement MakeField(Parameter parameter, PortProcessor port)
            {
                var field = PortFieldFactory.Create(context, node, parameter, port, false, out var refresh);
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
            }
            VisualElement Link(string name, BaseConnectionProcessor edge, bool input, string label = null)
            {
                var row = new VisualElement();
                row.AddToClassList("gp-link");
                row.Add(new Label(label ?? name));
                var target = input ? edge.FromNodeID : edge.ToNodeID;
                var origin = new Button(() => FocusNode(target)) { name = "Origin-" + name, tooltip = $"定位节点 #{target}" };
                origin.AddToClassList("gp-origin");
                origin.Add(BlueprintArt.Glyph("path", 14, "#a1cfff"));
                origin.Add(new Label(GraphProcessor.Nodes[target].Title));
                var socket = new VisualElement();
                socket.AddToClassList("bp-socket");
                row.Add(socket);
                socket.Add(origin);
                var cut = new Button(() => context.Disconnect(edge)) { tooltip = "断开" + name, name = "Disconnect-" + name };
                cut.Add(BlueprintArt.Glyph("unlink", 15));
                socket.Add(cut);
                return row;
            }
        }

        private void ChooseSource(PortProcessor input)
        {
            var menu = new UnityEditor.GenericMenu();
            foreach (var node in GraphProcessor.Nodes.Values)
            foreach (var output in node.OutPorts)
                if (node != input.Owner && GraphProcessor.CanConnect(output, input, out _))
                    menu.AddItem(new GUIContent($"{node.Title} #{node.ID} · {output.Name}"), false,
                        () => context.Do(new ConnectCommand(GraphProcessor, output, input)));
            if (menu.GetItemCount() == 0) menu.AddDisabledItem(new GUIContent("没有兼容的输出"));
            menu.ShowAsContext();
        }

        internal void FocusNode(long id)
        {
            if (!GraphView.NodeViews.TryGetValue(id, out var view)) return;
            GraphView.ClearSelection();
            GraphView.AddToSelection(view);
            GraphView.FrameSelection();
            RefreshInspectorPanel();
        }

        private void RefreshRegistered(GraphChangeSet change) => refreshFields?.Invoke();
    }
}
#endif
