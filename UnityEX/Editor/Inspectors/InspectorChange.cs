#if UNITY_EDITOR
using System;
using UnityEngine;
using UnityEditor;

namespace Atom.GraphProcessor.Editors
{
    // Odin 直接写模型。只保存当前节点的 Unity 可序列化字段，历史不持有 PropertyTree 或控件。
    internal sealed class InspectorChange : GraphCommand
    {
        private readonly BaseNodeProcessor node;
        public override BaseGraphProcessor Target => node.Owner;
        private readonly string before;
        private string after;
        private bool initial = true;
        public override string Description => $"修改节点 #{node.ID}";
        private InspectorChange(BaseNodeProcessor node)
        {
            this.node = node;
            before = EditorJsonUtility.ToJson(node.Model);
        }
        internal static InspectorChange Capture(BaseNodeProcessor node)
        {
            var evt = Event.current;
            return evt != null && (evt.type == EventType.Layout || evt.type == EventType.Repaint) ? null : new InspectorChange(node);
        }
        internal void Commit(GraphViewContext context)
        {
            after = EditorJsonUtility.ToJson(node.Model);
            if (before == after) return;
            if (context.Do(this).IsFailure) Restore(before);
        }
        private void Restore(string json)
        {
            var id = node.ID;
            var position = node.Position;
            EditorJsonUtility.FromJsonOverwrite(json, node.Model);
            node.Model.id = id;
            node.Model.position = position;
            Notify();
        }
        private void Notify()
        {
            var entry = (node.Owner as IGraphProfile)?.Registry.Find(node.ModelType);
            if (entry != null) foreach (var parameter in entry.Parameters.Values) node.OnParameterChanged(parameter.Name);
            else node.OnParameterChanged(string.Empty);
        }
        internal override CommandResult ExecuteCore()
        {
            if (initial) Notify();
            else Restore(after);
            initial = false;
            return CommandResult.Success();
        }
        internal override CommandResult UndoCore() { Restore(before); return CommandResult.Success(); }
    }
}
#endif
