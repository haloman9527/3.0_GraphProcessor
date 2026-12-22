#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Atom.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    public enum PropertyDisplayMode { Inline, Inspector, Blackboard }

    public sealed class PropertyEditorContext
    {
        public string Label { get; internal set; }
        public Type ValueType { get; internal set; }
        public PropertyDisplayMode Mode { get; internal set; }
        public PropertyDescriptor Options { get; internal set; }
        public object InitialValue { get; internal set; }
        public IReadOnlyList<string> Choices { get; internal set; }
        internal PropertyEditorContext() { }
    }

    // 注册表只保存工厂。控件、刷新回调和拖动事务均属于当前视图。
    public sealed class PropertyEditorRegistry
    {
        private delegate VisualElement Factory(PropertyEditorContext info, Binding binding);
        private readonly Dictionary<Type, Func<PropertyEditorContext, PropertyDraft, VisualElement>> composites = new();
        private readonly Dictionary<Type, Factory> factories = new Dictionary<Type, Factory>();
        public static PropertyEditorRegistry Default { get; } = new PropertyEditorRegistry();

        public PropertyEditorRegistry()
        {
            Register<float>(c => new ScrubbableFloatField(c.Label) { MinValue = (float)(c.Options.Minimum ?? float.MinValue),
                MaxValue = (float)(c.Options.Maximum ?? float.MaxValue), Step = c.Options.Step ?? .05, Precision = c.Options.Precision });
            Register<double>(c => new ScrubbableDoubleField(c.Label) { MinValue = c.Options.Minimum ?? double.MinValue,
                MaxValue = c.Options.Maximum ?? double.MaxValue, Step = c.Options.Step ?? .05, Precision = c.Options.Precision });
            Register<int>(c => new ScrubbableIntegerField(c.Label) { MinValue = (int)(c.Options.Minimum ?? int.MinValue),
                MaxValue = (int)(c.Options.Maximum ?? int.MaxValue), Step = c.Options.Step ?? .25 });
            Register<long>(c => new LongField(c.Label) { isDelayed = true });
            Register<bool>(c => new Toggle(c.Label));
            Register<Vector2>(c => ConfigureVector(new ScrubbableVector2Field(c.Label), c.Options));
            Register<Vector3>(c => ConfigureVector(new ScrubbableVector3Field(c.Label), c.Options));
            Register<Vector4>(c => ConfigureVector(new ScrubbableVector4Field(c.Label), c.Options));
            Register<Color>(c => new UnityEditor.UIElements.ColorField(c.Label));
            Register<string>(c => c.Choices?.Count > 0 ? (BaseField<string>)new DropdownField(c.Label, new List<string>(c.Choices), 0) :
                new TextField(c.Label) { isDelayed = true, multiline = c.Options.Multiline && c.Mode == PropertyDisplayMode.Inspector });
        }

        private static ScrubbableVectorField<T> ConfigureVector<T>(ScrubbableVectorField<T> field, PropertyDescriptor options) where T : struct
        {
            field.Step = options.Step ?? .05;
            field.Precision = options.Precision;
            field.MinValue = (float)(options.Minimum ?? float.MinValue);
            field.MaxValue = (float)(options.Maximum ?? float.MaxValue);
            return field;
        }

        public void Register<T>(Func<PropertyEditorContext, BaseField<T>> factory)
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            factories[typeof(T)] = (info, binding) => binding.Bind(factory(info));
        }

        public void RegisterComposite<T>(Func<PropertyEditorContext, PropertyDraft, VisualElement> factory)
        {
            composites[typeof(T)] = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        internal sealed class Binding
        {
            internal Func<PropertyDraft> CreateDraft;
            internal Func<object> Read;
            internal Action<object> Write;
            internal Action<object> Preview;
            internal Action Refresh;
            internal VisualElement Bind<T>(BaseField<T> field)
            {
                Refresh = () =>
                {
                    var value = (T)Read();
                    if (!EqualityComparer<T>.Default.Equals(value, field.value)) field.SetValueWithoutNotify(value);
                };
                field.RegisterValueChangedCallback(e =>
                {
                    if (Preview != null) { Preview(e.newValue); return; }
                    try { Write(e.newValue); }
                    finally { Refresh(); }
                });
                return field;
            }
        }

        internal VisualElement Create(PropertyEditorContext info, Binding binding)
        {
            var type = info.ValueType;
            bool inspector = info.Mode == PropertyDisplayMode.Inspector && binding.CreateDraft != null;
            VisualElement Composite(Func<PropertyEditorContext, PropertyDraft, VisualElement> factory)
            {
                var draft = binding.CreateDraft();
                binding.Refresh = draft.Refresh;
                info.InitialValue = draft.Value;
                var view = factory(info, draft) ?? throw new InvalidOperationException("复合编辑器没有返回控件。");
                view.RegisterCallback<DetachFromPanelEvent>(_ => { if (draft.IsEditing) draft.Cancel(); });
                return view;
            }
            if (inspector && composites.TryGetValue(type, out var composite)) return Composite(composite);
            if (factories.TryGetValue(type, out var create)) return create(info, binding);
            if (type.IsEnum) return binding.Bind(new EnumField(info.Label, (Enum)info.InitialValue));
            if (typeof(UnityEngine.Object).IsAssignableFrom(type))
                return binding.Bind(new UnityEditor.UIElements.ObjectField(info.Label) { objectType = type, allowSceneObjects = false });
            if (inspector && !type.IsPointer && !typeof(Delegate).IsAssignableFrom(type))
                return Composite((c, draft) => new OdinPropertyEditor(c, draft));
            var text = new Label { enableRichText = false };
            binding.Refresh = () => text.text = $"{info.Label}   {binding.Read()}";
            return text;
        }
    }
}
#endif
