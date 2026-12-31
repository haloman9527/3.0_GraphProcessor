#region 注 释

/***
 *
 *  Title:
 *
 *  Description:
 *
 *  Date:
 *  Version:
 *  Writer: 半只龙虾人
 *  Github: https://github.com/haloman9527
 *  Blog: https://www.haloman.net/
 *
 */

#endregion

#if UNITY_EDITOR
using System;
using Atom.UnityEditors;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.UIElements;
using UnityEditor.Experimental.GraphView;
using UnityObject = UnityEngine.Object;

namespace Atom.GraphProcessor.Editors
{
    public enum GraphWindowMode
    {
        PerInstance,
        PerType
    }

    [EditorWindowTitle(title = "Graph Processor")]
    public abstract class BaseGraphWindow : BaseEditorWindow
    {
        [SerializeField] private BaseGraphWindow parentWindow;
        [SerializeField] private UnityObject unityGraphOwner, unityGraphAsset;
        public GraphEditorElement Editor { get; private set; }
        protected virtual GraphEditorElement CreateEditor() => new GraphEditorElement();
        protected virtual void OnEnable()
        {
            if (Editor != null) { if (Editor.parent == null) rootVisualElement.Add(Editor); return; }
            Editor = CreateEditor();
            Editor.Standalone = true;
            Editor.FocusExisting = (asset, model, reload) => FocusExisting(asset, model, reload ? this : null) != null;
            Editor.OpenChild = asset => OpenDocument(asset, null, child => child.Editor.LoadFromGraphAsset(asset), this);
            Editor.FocusParent = () => { if (parentWindow) parentWindow.FocusIfVisible(); };
            Editor.ParentEditor = parentWindow ? parentWindow.Editor : null;
            Editor.Notification += message => ShowNotification(message);
            Editor.DirtyChanged += dirty => hasUnsavedChanges = dirty;
            Editor.TitleChanged += title => { if (titleContent.text != title) titleContent = new GUIContent(title, titleContent.image); };
            Editor.SourceChanged += CaptureSource;
            saveChangesMessage = "图有未保存的修改。关闭前是否保存？";
            rootVisualElement.Add(Editor);
            if (unityGraphAsset is IGraphAsset asset) Editor.Load(graph: null, graphOwner: unityGraphOwner as IGraphOwner, graphAsset: asset);
            else if (unityGraphOwner is IGraphOwner owner) Editor.LoadFromGraphOwner(owner);
        }
        private void CaptureSource()
        {
            unityGraphOwner = Editor.UnityGraphOwner;
            unityGraphAsset = Editor.UnityGraphAsset;
            if (Editor.ParentEditor == null) parentWindow = null;
        }
        protected virtual void OnDisable() => Editor?.RemoveFromHierarchy();
        protected virtual void OnDestroy() => Editor?.Dispose();
        public override void SaveChanges() => Editor.SaveChanges();

        #region Static

        /// <summary> 按图类型创建空窗口。打开已有图请使用 Open 指定复用方式。 </summary>
        public static BaseGraphWindow GetGraphWindow(Type graphType)
        {
            var windowType = GraphProcessorEditorUtil.GetViewType(graphType);
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                return CreateInstance(windowType) as BaseGraphWindow;

            // Unity 只提供泛型 CreateWindow，业务窗口类型由图注册表在运行时决定。
            return (BaseGraphWindow)typeof(BaseGraphWindow)
                .GetMethod(nameof(CreateGraphTab), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                .MakeGenericMethod(windowType).Invoke(null, null);
        }

        private static T CreateGraphTab<T>() where T : BaseGraphWindow => CreateWindow<T>(typeof(T));

        private void FocusIfVisible()
        {
            // 非当前标签的视图可能已从面板分离，仍需激活它所在的标签。
            if (rootVisualElement.panel != null || docked) Focus();
        }

        // 同一个窗口类可以承载多种图。资产和内存图分开匹配，避免预览占用资产编辑窗口。
        private static BaseGraphWindow FindTypeWindow(IGraphAsset asset, Type graphType)
        {
            var windowType = GraphProcessorEditorUtil.GetViewType(graphType);
            BaseGraphWindow candidate = null;
            foreach (var open in Resources.FindObjectsOfTypeAll<BaseGraphWindow>())
            {
                if (!open || open.Editor == null || open.GetType() != windowType || open.Editor.OpeningAsset != null || open.Editor.EditDocument == null) continue;
                if (open.Editor.GraphAsset?.GetType() != asset?.GetType() || open.Editor.GraphProcessor?.ModelType != graphType) continue;
                if (open == focusedWindow) return open;
                if (!candidate || open.GetInstanceID() < candidate.GetInstanceID()) candidate = open;
            }
            return candidate;
        }

        private static BaseGraphWindow OpenDocument(IGraphAsset asset, Graph model,
            Action<BaseGraphWindow> load, BaseGraphWindow parent = null, GraphWindowMode mode = GraphWindowMode.PerInstance)
        {
            var existing = FocusExisting(asset, model);
            if (existing) return existing;

            var graphType = asset?.GraphType ?? model.data?.GetType() ?? typeof(GraphData);
            var reuse = mode == GraphWindowMode.PerType ? FindTypeWindow(asset, graphType) : null;
            var window = reuse ? reuse : GetGraphWindow(graphType);
            if (!window) return null;
            try
            {
                var previous = window.Editor.EditDocument;
                load(window);
                // 用户取消切图或读取失败时，复用窗口仍然持有原文档。
                if (window.Editor.EditDocument == null || window.Editor.EditDocument == previous) return null;
                // 只在首次打开子图时记录父窗口，循环引用只聚焦已有窗口。
                if (parent)
                {
                    window.parentWindow = parent;
                    window.Editor.ParentEditor = parent.Editor;
                    window.Editor.Toolbar.RefreshBreadcrumbs();
                }
                window.FocusIfVisible();
                return window;
            }
            finally
            {
                if (!reuse && window && window.Editor.EditDocument == null)
                {
                    if (window.rootVisualElement.panel != null) window.Close();
                    else DestroyImmediate(window);
                }
            }
        }

        private static IGraphAsset AssetOf(IGraphOwner owner) =>
            (owner as IGraphAssetOwner)?.GraphAsset ?? owner as IGraphAsset;

        // 资产按 Unity 对象识别，内存图按模型实例识别。检查必须早于克隆、切图提示和窗口分配。
        private static BaseGraphWindow FocusExisting(IGraphAsset asset, Graph model, BaseGraphWindow except = null)
        {
            foreach (var open in Resources.FindObjectsOfTypeAll<BaseGraphWindow>())
            {
                if (!open || open.Editor == null || open == except) continue;
                bool same = asset != null && (ReferenceEquals(open.Editor.OpeningAsset, asset) ||
                    ReferenceEquals(open.Editor.GraphAsset, asset) || asset is UnityObject target && target && target == open.Editor.UnityGraphAsset && open.Editor.EditDocument != null);
                if (!same && (model == null || !ReferenceEquals(open.Editor.GraphProcessor?.Model, model))) continue;
                open.FocusIfVisible();
                return open;
            }
            return null;
        }

        /// <summary> 从GraphOwner打开Graph </summary>
        public static BaseGraphWindow Open(IGraphOwner graphOwner) => Open(graphOwner, GraphWindowMode.PerInstance);

        public static BaseGraphWindow Open(IGraphOwner graphOwner, GraphWindowMode mode)
        {
            var asset = AssetOf(graphOwner);
            var graph = asset == null ? graphOwner.Graph : null;
            return OpenDocument(asset, graph?.Model, window => window.Editor.Load(graph, graphOwner, asset), mode: mode);
        }

        /// <summary> 从GraphAssetOwner打开Graph </summary>
        public static BaseGraphWindow Open(IGraphAssetOwner graphAssetOwner) => Open(graphAssetOwner, GraphWindowMode.PerInstance);

        public static BaseGraphWindow Open(IGraphAssetOwner graphAssetOwner, GraphWindowMode mode)
        {
            return Open((IGraphOwner)graphAssetOwner, mode);
        }

        /// <summary> 从GraphAsset打开Graph </summary>
        public static BaseGraphWindow Open(IGraphAsset graphAsset) => Open(graphAsset, GraphWindowMode.PerInstance);

        public static BaseGraphWindow Open(IGraphAsset graphAsset, GraphWindowMode mode)
        {
            return OpenDocument(graphAsset, null, window => window.Editor.LoadFromGraphAsset(graphAsset), mode: mode);
        }

        /// <summary> 打开Graph </summary>
        public static BaseGraphWindow Open(BaseGraphProcessor graph) => Open(graph, GraphWindowMode.PerInstance);

        public static BaseGraphWindow Open(BaseGraphProcessor graph, GraphWindowMode mode)
        {
            return OpenDocument(null, graph.Model, window => window.Editor.LoadFromGraphVM(graph), mode: mode);
        }

        /// <summary> 打开Graph </summary>
        public static BaseGraphWindow Open(Graph graph) => Open(graph, GraphWindowMode.PerInstance);

        public static BaseGraphWindow Open(Graph graph, GraphWindowMode mode)
        {
            return OpenDocument(null, graph, window => window.Editor.LoadFromGraph(graph), mode: mode);
        }

        /// <summary> 双击资源 </summary>
        [OnOpenAsset(0)]
        public static bool OnOpen(int instanceID, int line)
        {
            UnityObject go = EditorUtility.InstanceIDToObject(instanceID);
            if (go == null)
                return false;
            IGraphAsset graphAsset = go as IGraphAsset;
            if (graphAsset == null)
                return false;
            if (Selection.activeGameObject != null)
            {
                var owner = Selection.activeGameObject.GetComponent<IGraphAssetOwner>();
                if (owner != null && owner.GraphAsset == graphAsset)
                    Open(owner);
                else
                    Open(graphAsset);
            }
            else
                Open(graphAsset);

            return true;
        }

        #endregion
    }
}
#endif
