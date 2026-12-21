#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using Parameter = Atom.GraphProcessor.GraphNodeRegistry.Parameter;

namespace Atom.GraphProcessor.Editors
{
    internal static class BlueprintFields
    {
        internal static VisualElement Create(GraphViewContext context, BaseNodeProcessor node, Parameter parameter,
            BlueprintPort port, bool inline, out Action refresh)
        {
            var label = inline ? null : parameter.Label;
            var type = parameter.ValueType;
            Action update = null;
            VisualElement result;
            if (type == typeof(float)) result = Bind(new FloatField(label) { isDelayed = true });
            else if (type == typeof(int)) result = Bind(new IntegerField(label) { isDelayed = true });
            else if (type == typeof(bool)) result = Bind(new Toggle(label));
            else if (type == typeof(string) && port?.Choices?.Length > 0)
                result = Bind(new DropdownField(label, new List<string>(port.Choices), 0));
            else if (type == typeof(string)) result = Bind(new TextField(label) { isDelayed = true });
            else
            {
                var text = new Label();
                result = text;
                update = () => text.text = $"{parameter.Label}   {parameter.Read(node.Model)}";
            }
            result.name = (inline ? "Default-" : "Parameter-") + parameter.Name;
            result.tooltip = parameter.Label;
            if (inline)
            {
                result.AddToClassList("gp-inline");
                // 输入框的鼠标事件不能启动父端口的拖线手势。
                if (type == typeof(float) || type == typeof(int))
                    AddScrubber(result, context, node, parameter);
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
                    if (port != null && port.Connections.Count > 0) { update(); return; }
                    try { context.SetParameter(node, parameter.Name, evt.newValue); }
                    catch (ArgumentException error) { context.graphWindow.ShowNotification(new GUIContent(error.Message)); }
                    update();
                });
                return field;
            }
        }

        private static void AddScrubber(VisualElement field, GraphViewContext context, BaseNodeProcessor node, Parameter parameter)
        {
            var grip = new Label("↔") { name = "Scrub-" + parameter.Name, tooltip = "左右拖动调整数值，Shift 加速，Esc 取消", focusable = true };
            grip.AddToClassList("gp-scrub");
            field.Insert(0, grip);
            IGraphValueEdit<object> edit = null;
            int pointer = -1;
            float start = 0;
            double original = 0;
            void End(bool commit)
            {
                var current = edit;
                if (current == null) return;
                edit = null;
                if (grip.HasPointerCapture(pointer)) grip.ReleasePointer(pointer);
                if (commit) current.Commit();
                current.Dispose();
            }
            grip.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0 || edit != null || context.Session.IsEditing) return;
                grip.Focus();
                start = e.position.x;
                pointer = e.pointerId;
                original = Convert.ToDouble(parameter.Read(node.Model));
                edit = context.Session.BeginParameterEdit(node, parameter.Name);
                grip.CapturePointer(pointer);
                e.StopPropagation();
            });
            grip.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (edit == null || e.pointerId != pointer) return;
                double delta = (e.position.x - start) * (e.shiftKey ? 5 : 1);
                if (parameter.ValueType == typeof(int))
                    edit.Update((int)Math.Max(int.MinValue, Math.Min(int.MaxValue, original + Math.Round(delta / 4))));
                else edit.Update((float)Math.Round(original + delta * .05, 5));
                e.StopPropagation();
            });
            grip.RegisterCallback<PointerUpEvent>(e => { if (e.pointerId == pointer) End(true); });
            grip.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Escape) { End(false); e.StopPropagation(); } });
            grip.RegisterCallback<PointerCaptureOutEvent>(_ => End(false));
            grip.RegisterCallback<PointerCancelEvent>(_ => End(false));
            grip.RegisterCallback<DetachFromPanelEvent>(_ => End(false));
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
                var port = input as BlueprintPort;
                var p = port?.DefaultParameter == null ? null : entry.Find(port.DefaultParameter);
                if (p == null && port == null) continue;
                var slot = new VisualElement();
                inputs.Add(slot);
                if (p != null) inline.Add(p.Name);
                var field = p == null ? null : MakeField(p, port);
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
                        if (edge == null) slot.Add(field ?? new Label(input.Name + "    未连接"));
                        else
                        {
                            slot.Add(Link(input.Name, edge, true));
                            if (p != null) slot.Add(saved);
                        }
                    }
                    if (source != null && p != null) saved.text = $"断开后恢复   {p.Read(node.Model)}";
                }
                Sync();
                refreshFields += Sync;
            }
            foreach (var p in entry.Parameters.Values)
                if (!inline.Contains(p.Name)) advanced.Add(MakeField(p, null));
            void RefreshLinks()
            {
                related.Clear();
                foreach (var port in node.Ports.Values)
                {
                    bool input = port.Direction.IsInput();
                    if (input && port is BlueprintPort) continue;
                    if (port.Connections.Count == 0)
                        related.Add(new Label($"{(input ? "输入" : "输出")}   {port.Name}   ·   {port.PortType.Name}"));
                    foreach (var edge in port.Connections) related.Add(Link(port.Name, edge, input));
                }
            }
            RefreshLinks();
            refreshFields += RefreshLinks;
            Section("输入参数", inputs);
            Section("高级配置", advanced);
            Section("关联节点", related);
            context.Session.Changed += RefreshRegistered;

            VisualElement MakeField(Parameter parameter, BlueprintPort port)
            {
                var field = BlueprintFields.Create(context, node, parameter, port, false, out var refresh);
                refreshFields += refresh;
                return field;
            }
            void Section(string heading, VisualElement content)
            {
                if (content.childCount == 0) return;
                var label = new Label(heading);
                label.AddToClassList("gp-section");
                body.Add(label);
                body.Add(content);
            }
            VisualElement Link(string name, BaseConnectionProcessor edge, bool input)
            {
                var row = new VisualElement();
                row.AddToClassList("gp-link");
                row.Add(new Label(name));
                var target = input ? edge.FromNodeID : edge.ToNodeID;
                var origin = new Button(() => FocusNode(target)) { text = GraphProcessor.Nodes[target].Title, tooltip = $"定位节点 #{target}" };
                origin.AddToClassList("gp-origin");
                row.Add(origin);
                row.Add(new Button(() => context.Disconnect(edge)) { text = "断开", name = "Disconnect-" + name });
                return row;
            }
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
