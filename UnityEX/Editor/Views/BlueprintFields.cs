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
            PortProcessor port, bool inline, out Action refresh, Action<PropertyDraft> track = null)
            => BuildField(context, node, parameter, port, inline, out refresh, track, false);

        internal static VisualElement BuildField(GraphViewContext context, BaseNodeProcessor node, Parameter parameter,
            PortProcessor port, bool inline, out Action refresh, Action<PropertyDraft> track, bool preview)
        {
            var type = parameter.ValueType;
            var options = parameter.Editor;
            var choices = (port as BlueprintPort)?.Choices ?? (context.Session.Graph as IBlueprintDocument)?.Options(parameter.Name);
            bool Connected() => port?.ValueMode == PortValueMode.InputDefault && port.Connections.Count > 0;
            bool Editable() => !preview && !Connected() && port?.IsActive != false &&
                (options.Availability(node) is ConditionState.Active or ConditionState.Runtime) &&
                (options.Visibility(node) is ConditionState.Active or ConditionState.Runtime);
            var binding = new PropertyEditorRegistry.Binding
            {
                CreateDraft = () =>
                {
                    var draft = new PropertyDraft(context.Session, () => parameter.Read(node.Model), Editable,
                        () => context.Session.BeginParameterEdit(node, parameter.Name));
                    track?.Invoke(draft);
                    return draft;
                },
                Read = () => parameter.Read(node.Model),
                Write = value =>
                {
                    if (!Editable()) return;
                    try { context.SetParameter(node, parameter.Name, value); }
                    catch (Exception ex) when (ex is ArgumentException || ex is OverflowException)
                    { context.graphWindow?.ShowNotification(new GUIContent(ex.Message)); }
                }
            };
            var result = context.Editors.Create(new PropertyEditorContext { Label = inline ? null : parameter.Label,
                ValueType = type, Mode = inline ? PropertyDisplayMode.Inline : PropertyDisplayMode.Inspector,
                Options = options, InitialValue = binding.Read(), Choices = choices }, binding);
            result.name = (inline ? "Default-" : "Parameter-") + parameter.Name;
            result.tooltip = options.Tooltip ?? parameter.Label;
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
            if (result is Toggle)
            {
                result.AddToClassList("bp-toggle");
                result.Q("unity-checkmark")?.Add(new VisualElement { name = "SwitchThumb", pickingMode = PickingMode.Ignore });
            }
            if (inline)
            {
                result.AddToClassList("gp-inline");
                result.RegisterCallback<MouseDownEvent>(e => e.StopPropagation());
                result.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            }
            if (!preview) BindScrubber(result, context.Session, parameter.Name, () => context.Session.BeginParameterEdit(node, parameter.Name),
                binding, Editable, message => context.graphWindow?.ShowNotification(new GUIContent(message)));
            refresh = () =>
            {
                var visible = options.Visibility(node, out var visibilityError);
                var enabled = options.Availability(node, out var availabilityError);
                var error = visibilityError ?? availabilityError;
                result.style.display = !Connected() && port?.IsActive != false && visible != ConditionState.Inactive ? DisplayStyle.Flex : DisplayStyle.None;
                result.SetEnabled(error == null && enabled != ConditionState.Inactive);
                result.EnableInClassList("gp-error", error != null);
                result.tooltip = (options.Tooltip ?? parameter.Label) + (error != null ? "\n" + error :
                    visible == ConditionState.Runtime || enabled == ConditionState.Runtime ? "\n条件由运行时输入决定，当前保留配置。" : "");
                binding.Refresh();
            };
            refresh();
            return result;
        }

        internal static void BindScrubber(VisualElement field, GraphEditSession session, string name,
            Func<IGraphValueEdit<object>> begin, PropertyEditorRegistry.Binding binding, Func<bool> editable = null, Action<string> error = null)
        {
            IGraphValueEdit<object> edit = null;
            if (field is IScrubbableField number) Bind(number.Scrubber, name);
            else if (field is IScrubbableVectorField vector)
                foreach (var axis in vector.Components) Bind(axis.Scrubber, name + "-" + axis.Scrubber.Grip.text);

            void Bind(NumberScrubber scrub, string id)
            {
                scrub.Grip.name = "Scrub-" + id;
                scrub.Grip.AddToClassList("gp-scrub");
                scrub.CanStart = () => !session.IsEditing && !session.IsApplying && (editable == null || editable());
                scrub.Started += () => { edit = begin(); binding.Preview = Preview; };
                scrub.Committed += () => End(true);
                scrub.Canceled += () => End(false);
            }

            // 通过外层字段预览完整值，分量的浮点事件不直接写入向量参数。
            void Preview(object value)
            {
                var result = edit.Update(value);
                if (result.IsSuccess) return;
                binding.Refresh();
                if (result.Issues.Count > 0) error?.Invoke(result.Issues[0].Message);
            }
            void End(bool commit)
            {
                using var current = edit;
                edit = null;
                binding.Preview = null;
                if (commit) current?.Commit();
            }
        }
    }
}
#endif
