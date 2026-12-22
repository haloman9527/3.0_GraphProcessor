#if UNITY_EDITOR
using System;
using System.Collections;
using Sirenix.OdinInspector;
using Sirenix.OdinInspector.Editor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    // 每个树只持有一个强类型属性副本。禁用 Odin 自带的 Undo，由图会话记录历史。
    internal sealed class OdinPropertyEditor : VisualElement
    {
        private interface IBox { object Current { get; set; } }
        private sealed class Box<T> : IBox
        {
            [ShowInInspector] public T Value;
            object IBox.Current { get => Value; set => Value = (T)value; }
        }
        private readonly IBox box;
        private readonly PropertyDraft draft;
        private readonly GUIContent caption;
        private readonly IMGUIContainer container;
        private PropertyTree tree;
        private bool changed, reset, dragging;

        internal OdinPropertyEditor(PropertyEditorContext info, PropertyDraft draft)
        {
            this.draft = draft;
            caption = new GUIContent(info.Label, info.Options.Tooltip);
            box = (IBox)Activator.CreateInstance(typeof(Box<>).MakeGenericType(info.ValueType));
            box.Current = draft.Value;
            container = new IMGUIContainer(Draw) { name = "OdinField" };
            Add(container);
            if (typeof(IDictionary).IsAssignableFrom(info.ValueType) &&
                !typeof(ISerializationCallbackReceiver).IsAssignableFrom(info.ValueType))
                Add(new HelpBox("Unity 默认不保存字典。请确认图资产使用了支持字典的序列化方式。", HelpBoxMessageType.Warning));
            draft.Refreshed += Refresh;
            draft.Disposed += Release;
            RegisterCallback<DetachFromPanelEvent>(_ => { if (draft.IsEditing) draft.Cancel(); Release(); });
            container.RegisterCallback<FocusOutEvent>(_ => { if (draft.IsEditing) draft.Commit(); });
        }

        private void Refresh()
        {
            reset = true;
            container.MarkDirtyRepaint();
        }

        private void Release()
        {
            tree?.Dispose();
            tree = null;
            changed = dragging = false;
        }

        private void EnsureTree()
        {
            if (reset || tree == null)
            {
                box.Current = draft.Value;
                reset = false;
                changed = false;
            }
            if (tree != null) return;
            tree = PropertyTree.Create(box);
        }

        private void ApplyPending()
        {
            // 先执行队列中的集合操作，再用实际写入结果判断是否有数据变化。
            tree.InvokeDelayedActions();
            changed |= tree.ApplyChanges();
        }

        private void Draw()
        {
            var evt = Event.current;
            if (evt.type == EventType.KeyDown && evt.keyCode == KeyCode.Escape && draft.IsEditing)
            {
                draft.Cancel();
                dragging = false;
                evt.Use();
            }
            EnsureTree();
            var raw = evt.rawType;
            tree.BeginDraw(false);
            try
            {
                tree.GetPropertyAtPath("Value").Draw(caption);
                ApplyPending();
            }
            finally { tree.EndDraw(); }
            // 单击、展开和折叠不生成历史，拖动合并到松开鼠标时提交。
            Flush(GUIUtility.hotControl != 0 && raw != EventType.MouseUp);
            if (!string.IsNullOrEmpty(draft.Error)) UnityEditor.EditorGUILayout.HelpBox(draft.Error, UnityEditor.MessageType.Error);
        }

        private void Flush(bool held)
        {
            if (changed)
            {
                changed = false;
                dragging = held;
                if (!draft.Submit(box.Current, dragging)) Refresh();
            }
            if (dragging && !held)
            {
                dragging = false;
                draft.Commit();
            }
        }
    }
}
#endif
