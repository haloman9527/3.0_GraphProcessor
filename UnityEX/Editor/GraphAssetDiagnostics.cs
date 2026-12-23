#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    public static class GraphAssetDiagnostics
    {
        public static GraphReport Check(BaseGraphProcessor graph, IGraphAsset owner, bool includeTopology = false)
        {
            var report = GraphDiagnostics.Check(graph, includeTopology: includeTopology);
            foreach (var node in graph.Nodes.Values)
            {
                if (!(node is SubGraphProcessor call)) continue;
                try
                {
                    var target = call.Call.Asset;
                    if (!target || !(target is ISubGraphAsset asset)) throw new ArgumentException("请指定有效的子图资产。");
                    SubGraphProcessor.CheckReference(target, owner);
                    if (!call.MatchesInterface(asset.LoadGraph()))
                        report.Error("SubGraphInterface", "子图接口已变化，请在检查器同步端口。", GraphWorkflow.Id(node.ID));
                    if (!EditorUtility.IsPersistent(target)) report.Warn("TransientSubGraph", "保存父图前请先保存子图。", GraphWorkflow.Id(node.ID));
                }
                catch (Exception ex) { report.Error("SubGraphReference", ex.GetBaseException().Message, GraphWorkflow.Id(node.ID)); }
            }
            return report;
        }

        // 仅检查已序列化的断链，不将可选的空引用误判为丢失资源。
        internal static void CheckSavedReferences(UnityEngine.Object source, GraphReport report)
        {
            using var serialized = new SerializedObject(source);
            using var property = serialized.GetIterator();
            var visited = new HashSet<long>();
            bool descend = true;
            while (property.Next(descend))
            {
                descend = property.propertyType != SerializedPropertyType.String;
                if (property.propertyType == SerializedPropertyType.ManagedReference)
                    descend = visited.Add(property.managedReferenceId);
                if (property.propertyType != SerializedPropertyType.ObjectReference || property.objectReferenceValue || property.objectReferenceInstanceIDValue == 0) continue;
                report.Error("MissingAssetReference", "资源引用已丢失，字段 " + property.propertyPath);
            }
        }

        public static IEnumerable<string> FindAssets(string folder = "Assets")
        {
            if (string.IsNullOrWhiteSpace(folder) || !(folder == "Assets" || folder.StartsWith("Assets/", StringComparison.Ordinal)) || !AssetDatabase.IsValidFolder(folder))
                throw new ArgumentException("请选择 Assets 内的目录。");
            foreach (var path in AssetDatabase.FindAssets("t:ScriptableObject", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).Distinct().OrderBy(p => p, StringComparer.Ordinal))
                if (typeof(IGraphAsset).IsAssignableFrom(AssetDatabase.GetMainAssetTypeAtPath(path))) yield return path;
        }
    }

    public sealed class GraphAssetDiagnosticsWindow : EditorWindow
    {
        [MenuItem("Tools/Atom Graph/检查项目图资产")]
        public static void ScanProject()
        {
            var window = GetWindow<GraphAssetDiagnosticsWindow>("图资产诊断");
            window.Scan();
        }

        private void Scan()
        {
            rootVisualElement.Clear();
            rootVisualElement.Add(new Button(Scan) { text = "重新检查 Assets 中已保存的图" });
            var summary = new Label();
            rootVisualElement.Add(summary);
            var list = new ScrollView();
            rootVisualElement.Add(list);
            var paths = GraphAssetDiagnostics.FindAssets().ToArray();
            int checkedCount = 0, errors = 0, warnings = 0;
            try
            {
                foreach (var path in paths)
                {
                    if (EditorUtility.DisplayCancelableProgressBar("检查图资产", path, (float)checkedCount / paths.Length)) break;
                    var item = GraphBatch.Process(path, "validate");
                    checkedCount++;
                    errors += item.report.issues.Count;
                    warnings += item.report.warnings.Count;
                    if (item.ok && item.report.warnings.Count == 0) continue;
                    var link = new Button(() => EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(path))) { text = path, tooltip = "在项目中定位资产", enableRichText = false };
                    list.Add(link);
                    foreach (var issue in item.report.issues.Concat(item.report.warnings))
                    {
                        var level = item.report.issues.Contains(issue) ? "错误" : "警告";
                        var line = new Label($"{level} · {issue.code}   {issue.node} {issue.port}   {issue.message}") { enableRichText = false };
                        line.style.whiteSpace = WhiteSpace.Normal;
                        list.Add(line);
                    }
                }
            }
            finally { EditorUtility.ClearProgressBar(); }
            summary.text = $"已检查 {checkedCount}/{paths.Length} 张图　错误 {errors}　警告 {warnings}" + (checkedCount < paths.Length ? "　已取消" : "");
        }
    }
}
#endif
