#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using Object = UnityEngine.Object;
using UnityEngine;

namespace Atom.GraphProcessor.Editors
{
    internal sealed class GraphDocumentController
    {
        private readonly GraphEditorElement window;
        internal GraphDocumentController(GraphEditorElement window) => this.window = window;

        internal void CaptureVersion() => sourceVersion = AssetVersion();

        internal BaseGraphProcessor ReadAsset(IGraphAsset graphAsset)
        {
            // 先保存当前工作副本，再读取目标资产，避免重新加载时拿到旧快照。
            if (graphAsset == null || !CanLeaveGraph()) return null;
            var graphData = graphAsset.LoadCloneOrCreate(out var message);
            if (graphData == null)
            {
                Debug.LogError(message);
                return null;
            }

            if (!string.IsNullOrEmpty(message))
                Debug.LogWarning(message);

            var graph = graphData.CreateProcessor();
            if (graph == null)
            {
                Debug.LogError($"No graph processor is registered for graph type {graphData.data?.GetType().Name ?? "<missing>"}.");
                return null;
            }

            return graph;
        }

        private Hash128 sourceVersion;
        private Hash128 AssetVersion()
        {
            return window.UnityGraphAsset && EditorUtility.IsPersistent(window.UnityGraphAsset)
                ? AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(window.UnityGraphAsset))
                : default;
        }

        internal bool CanLeaveGraph()
        {
            if (!window.HasUnsavedChanges || window.GraphProcessor == null) return true;
            var action = EditorUtility.DisplayDialogComplex("切换图", "当前图有未保存的修改。", "保存并继续", "取消", "放弃修改");
            if (action == 0)
            {
                window.SaveChanges();
            }
            return action == 2 || !window.HasUnsavedChanges;
        }

        // 仅尝试创建与模型同名的资产，其他命名由业务窗口显式指定。
        internal static Type FindAssetType(Type model)
        {
            var candidates = TypeCache.GetTypesDerivedFrom<IGraphAsset>().Where(t => !t.IsAbstract && !t.ContainsGenericParameters &&
                typeof(ScriptableObject).IsAssignableFrom(t) && t.Name == model.Name + "Asset").ToArray();
            return candidates.Length == 1 ? candidates[0] : null;
        }

        private bool Conflicted => sourceVersion != AssetVersion() ||
            (window.UnityGraphAsset && EditorUtility.IsPersistent(window.UnityGraphAsset) && EditorUtility.IsDirty(window.UnityGraphAsset));

        internal string SaveBlockReason(bool newFile = false, bool alreadyValidated = false)
        {
            if (window.IsReadOnlyProjection) return "只读图不支持保存。";
            if (window.GraphProcessor == null) return "尚未打开图。";
            var session = window.EditDocument.Session;
            if (session.IsFaulted) return session.FaultReason;
            if (session.IsEditing || session.IsApplying || session.IsNotifying) return "请先结束当前编辑。";
            if (!newFile && NeedsFirstSave) return "尚未关联磁盘资产，请先另存为。";
            if (!newFile && window.GraphAsset is Object missing && !missing) return "原资产已删除，请另存为。";
            if (window.GraphProcessor.QuarantinedConnections.Count > 0)
                return "存在异常连线。请右键标记的端口修复，或恢复节点脚本后重新加载。";
            if (window.GraphProcessor.HasUnresolvedIssues) return "加载时发现无法还原的记录，已保护原资产。请修复原始记录后重新加载。";
            if (window.UnityGraphAsset && UnityEditor.SerializationUtility.HasManagedReferencesWithMissingTypes(window.UnityGraphAsset))
                return "资产中存在缺失类型，请先恢复脚本或类型映射。";
            if (!newFile && Conflicted) return "磁盘资产或其依赖已更新，请先核对外部修改。";
            if (!newFile && window.UnityGraphAsset && EditorUtility.IsPersistent(window.UnityGraphAsset) && !AssetDatabase.IsOpenForEdit(window.UnityGraphAsset))
                return "资产只读，请检查版本控制和写入权限。";
            if (window.GraphProcessor.NodeDefinitions != null)
                foreach (var node in window.GraphProcessor.Nodes.Values)
                    if (!GraphCapabilities.Accepts(window.GraphProcessor, node.Model)) return $"节点 {node.ID} 未在当前图注册，请检查资产类型。";
            if (alreadyValidated) return null;
            var validation = window.GraphProcessor.ValidateModel();
            return validation.HasIssues ? validation.Messages[0] : null;
        }

        private bool NeedsFirstSave => window.GraphAsset == null ||
            window.UnityGraphAsset && !EditorUtility.IsPersistent(window.UnityGraphAsset);

        internal void SaveDocument(bool saveAs = false)
        {
            if (window.IsReadOnlyProjection || window.GraphProcessor == null) return;
            string path = null;
            if (saveAs || NeedsFirstSave)
            {
                string name = window.UnityGraphAsset ? window.UnityGraphAsset.name + " Copy" : window.GraphProcessor.ModelType.Name;
                path = EditorUtility.SaveFilePanelInProject("保存图资产", name, "asset", "选择新资产的位置");
                if (string.IsNullOrEmpty(path)) return;
            }
            if (TrySave(path, out var error)) return;
            if (path == null && Conflicted)
            {
                var choice = EditorUtility.DisplayDialogComplex("资产已变化", error, "查看差异", "取消", "另存为");
                if (choice == 0) window.Preview.CompareAsset();
                if (choice == 2) SaveDocument(true);
            }
            else EditorUtility.DisplayDialog("无法保存图", error, "返回检查");
        }

        private bool saving;
        internal bool TrySave(string path, out string error)
        {
            if (saving) { error = "正在保存图。"; return false; }
            saving = true;
            bool written = false;
            try
            {
                error = SaveBlockReason(path != null);
                if (error != null) return false;
                var document = window.EditDocument;
                var revision = document.Revision;
                var model = document.Graph.Model;
                foreach (var record in model.nodes)
                {
                    if (!(record.data is SubGraphNode call)) continue;
                    if (!call.Asset || !EditorUtility.IsPersistent(call.Asset))
                        throw new InvalidOperationException($"节点 #{record.id} 需要引用已保存的子图资产。");
                    SubGraphProcessor.CheckReference(call.Asset, path == null ? window.GraphAsset : null);
                }
                document.Graph.CapturePortSnapshots();
                var snapshot = GraphProcessorEditorUtil.Clone(model);
                document.Graph.ValidateSnapshot(snapshot);
                if (GraphValidationUtil.Validate(snapshot).HasIssues)
                    throw new InvalidOperationException("序列化副本未通过校验，保留原资产。");
                if (revision != document.Revision) throw new InvalidOperationException("生成快照期间工作图已变化。");
                if (path == null) WriteExisting(snapshot);
                else
                {
                    var saved = WriteNew(snapshot, path);
                    written = true;
                    window.AssociateAsset(saved);
                }
                written = true;
                CaptureVersion();
                document.MarkSaved(revision);
                window.NotifySubGraphSaved();
                return true;
            }
            catch (Exception ex)
            {
                if (written)
                {
                    error = null;
                    Debug.LogWarning("图已写入，窗口状态或子图同步未完成。" + ex.Message);
                    window.ShowNotification(new GUIContent("图已写入，请核对窗口和子图状态。"));
                    return true;
                }
                error = "图未确认保存成功，保留工作副本。" + ex.Message;
                return false;
            }
            finally { saving = false; }
        }

        private void WriteExisting(Graph snapshot)
        {
            var asset = window.GraphAsset;
            var target = window.UnityGraphAsset;
            var previous = asset.LoadGraph();
            var backup = GraphRuntimeUtil.Clone(previous);
            var dirty = target && EditorUtility.IsDirty(target);
            if (Conflicted) throw new IOException("资产已变化，请先查看差异。");
            try
            {
                asset.SaveGraph(snapshot);
                window.GraphProcessor.ValidateSnapshot(asset.LoadGraph());
                if (!target) return;
                EditorUtility.SetDirty(target);
                if (!EditorUtility.IsPersistent(target)) throw new IOException("目标资产尚未写入磁盘。");
                AssetDatabase.SaveAssetIfDirty(target);
                if (EditorUtility.IsDirty(target)) throw new IOException("Unity 未完成资产写入。");
            }
            catch (Exception write)
            {
                try
                {
                    asset.SaveGraph(backup);
                    if (target && !dirty) EditorUtility.ClearDirty(target);
                }
                catch (Exception rollback) { throw new AggregateException("写入及恢复均失败，请检查原资产。", write, rollback); }
                throw;
            }
        }

        private IGraphAsset WriteNew(Graph snapshot, string path)
        {
            path = path.Replace('\\', '/');
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) || !path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) ||
                path.Split('/').Any(p => p == ".." || p == "." || p.Length == 0) ||
                !AssetDatabase.IsValidFolder(path.Substring(0, path.LastIndexOf('/'))))
                throw new ArgumentException("请选择 Assets 下已有目录中的 .asset 文件。");
            if (File.Exists(path) || File.Exists(path + ".meta") || AssetDatabase.LoadMainAssetAtPath(path))
                throw new IOException("目标已存在，请选择新名称。");
            var type = window.AssetType;
            if (type == null || !typeof(ScriptableObject).IsAssignableFrom(type) || !typeof(IGraphAsset).IsAssignableFrom(type))
                throw new InvalidOperationException("请在业务窗口中指定 NewGraphAssetType。");
            var copy = window.UnityGraphAsset is ScriptableObject source ? Object.Instantiate(source) : ScriptableObject.CreateInstance(type);
            var temp = "Assets/GraphSave_" + Guid.NewGuid().ToString("N") + ".asset";
            try
            {
                var asset = (IGraphAsset)copy;
                if (asset.GraphType != snapshot.data?.GetType()) throw new InvalidOperationException("资产类型与工作图不匹配。");
                copy.name = Path.GetFileNameWithoutExtension(path);
                asset.SaveGraph(snapshot);
                window.GraphProcessor.ValidateSnapshot(asset.LoadGraph());
                AssetDatabase.CreateAsset(copy, temp);
                if (AssetDatabase.GetAssetPath(copy) != temp) throw new IOException("创建临时资产失败。");
                AssetDatabase.SaveAssetIfDirty(copy);
                if (EditorUtility.IsDirty(copy)) throw new IOException("写入临时资产失败。");
                window.GraphProcessor.ValidateSnapshot(asset.LoadGraph());
                var reason = AssetDatabase.MoveAsset(temp, path);
                if (!string.IsNullOrEmpty(reason)) throw new IOException(reason);
                return asset;
            }
            finally
            {
                if (copy && AssetDatabase.GetAssetPath(copy) == temp) AssetDatabase.DeleteAsset(temp);
                else if (copy && !EditorUtility.IsPersistent(copy)) Object.DestroyImmediate(copy);
            }
        }
    }
}
#endif
