#if UNITY_EDITOR
using System.Linq;
using UnityEditor;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    internal static class RelationGraphExtensions
    {
        [InitializeOnLoadMethod]
        private static void Register()
        {
            GraphEditorExtensions.RegisterPanel<RelationGraphProcessor>("items", "条目", Draw, toolbar: true, icon: "graph");
            GraphEditorExtensions.RegisterAction<RelationGraphProcessor>("first", "定位最高优先级条目",
                w => w.PingNode(Enabled(w).First().id), w => Enabled(w).Any());
        }

        private static System.Collections.Generic.IEnumerable<(long id, RelationNode data)> Enabled(GraphEditorElement window) =>
            window.GraphProcessor.Nodes.Values.Where(n => n.Model is RelationNode).Select(n => (id: n.ID, data: (RelationNode)n.Model)).Where(n => n.data.enabled)
                .OrderByDescending(n => n.data.priority).ThenBy(n => n.id);

        private static void Draw(GraphEditorElement window, VisualElement body)
        {
            var all = window.GraphProcessor.Nodes.Values.Where(n => n.Model is RelationNode).Select(n => (id: n.ID, data: (RelationNode)n.Model))
                .OrderByDescending(n => n.data.priority).ThenBy(n => n.id).ToArray();
            body.Add(new Label($"共 {all.Length} 项 · 启用 {all.Count(n => n.data.enabled)} 项 · 优先级降序") { name = "ItemSummary" });
            if (all.Length == 0) body.Add(new Label("在节点库中添加关系条目。"));
            int offset = 0;
            var more = new Button();
            void Next()
            {
                more.RemoveFromHierarchy();
                int end = System.Math.Min(offset + 100, all.Length);
                while (offset < end)
                {
                    var node = all[offset++];
                    var link = window.CreateNodeLink(node.id);
                    link.enableRichText = false;
                    link.text = $"{node.data.priority}   {node.data.label}" + (node.data.enabled ? "" : "  · 已停用");
                    body.Add(link);
                }
                if (offset == all.Length) return;
                more.text = $"继续查看 · 剩余 {all.Length - offset} 项";
                body.Add(more);
            }
            more.clicked += Next;
            Next();
        }
    }
}
#endif
