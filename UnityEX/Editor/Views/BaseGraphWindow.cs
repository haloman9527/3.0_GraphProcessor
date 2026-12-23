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
    [EditorWindowTitle(title = "Graph Processor")]
    public abstract class BaseGraphWindow : BaseEditorWindow, IGraphWorkspace, IGraphNavigation
    {
        #region Fields

        private Toolbar toolbarLeft;
        private Toolbar toolbarCenter;
        private Toolbar toolbarRight;
        private VisualElement graphViewContainer;

        [SerializeField] private BaseGraphWindow parentWindow;

        [SerializeField] private UnityObject unityGraphOwner;
        [SerializeField] private UnityObject unityGraphAsset;
        private IGraphAsset graphAsset;
        private IGraphAsset openingAsset;
        private BaseGraphProcessor graphProcessor;
        private BaseGraphView graphView;
        private GraphViewContext context;

        private GraphShortcutController shortcuts;
        private GraphDocumentController document;
        internal GraphDocumentController Document => document ??= new GraphDocumentController(this);
        internal GraphExtensionHost Extensions { get; private set; }
        internal GraphToolbarController Toolbar { get; private set; }
        internal GraphPanelController Panels { get; private set; }
        internal GraphInspectorController Inspector { get; private set; }
        internal GraphVariableController Variables { get; private set; }
        internal GraphLibraryController Library { get; private set; }
        internal GraphPreviewController Preview { get; private set; }
        internal GraphSelectionController SelectionTools { get; private set; }
        internal GraphViewContext Context => context;
        internal BaseGraphWindow ParentWindow => parentWindow;
        internal UnityObject UnityGraphOwner => unityGraphOwner;

        #endregion

        #region Properties

        internal VisualElement GraphViewContainer => graphViewContainer;

        public Toolbar ToolbarLeft => toolbarLeft;

        public Toolbar ToolbarCenter => toolbarCenter;

        public Toolbar ToolbarRight => toolbarRight;

        public IGraphOwner GraphOwner => unityGraphOwner as IGraphOwner;

        public IGraphAsset GraphAsset => graphAsset;

        public UnityObject UnityGraphAsset => unityGraphAsset;

        public GraphEditDocument EditDocument { get; private set; }
        public BaseGraphProcessor GraphProcessor => graphProcessor;

        public BaseGraphView GraphView => graphView;

        #endregion

        #region Unity

        protected virtual void OnEnable()
        {
            EditorApplication.projectChanged += SyncSubGraphs;
            InitRootVisualElement();
            Reload();

            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        protected virtual void OnDisable()
        {
            EditorApplication.projectChanged -= SyncSubGraphs;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            shortcuts?.Dispose();
            Inspector?.Dispose();
        }

        protected virtual void OnDestroy()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            Clear();
        }

        protected virtual void OnGUI()
        {
        }

        public override void SaveChanges()
        {
            this.Save();
        }

        #endregion

        #region Private Methods

        protected virtual void InitRootVisualElement()
        {
            rootVisualElement.Clear();
            GraphProcessorEditorStyles.DefaultStyles.GraphWindowTree.CloneTree(rootVisualElement);
            rootVisualElement.name = "rootVisualContainer";
            shortcuts?.Dispose();
            shortcuts = new GraphShortcutController(this, OnKeyDownCallback);
            rootVisualElement.styleSheets.Add(GraphProcessorEditorStyles.DefaultStyles.BasicStyle);

            toolbarLeft = rootVisualElement.Q<Toolbar>("ToolbarLeft", "unity-toolbar");
            toolbarCenter = rootVisualElement.Q<Toolbar>("ToolbarCenter", "unity-toolbar");
            toolbarRight = rootVisualElement.Q<Toolbar>("ToolbarRight", "unity-toolbar");
            graphViewContainer = rootVisualElement.Q("GraphViewContainer");

        }

        protected virtual void BeforeLoad(BaseGraphProcessor graph, IGraphOwner graphOwner, IGraphAsset graphAsset)
        {
        }

        protected void Load(BaseGraphProcessor graph, IGraphOwner graphOwner, IGraphAsset graphAsset)
        {
            if (graphAsset != null)
            {
                LoadAsset(graphAsset, graphOwner);
                return;
            }
            if (graph == null || FocusExisting(null, graph.Model) != null) return;
            if (Document.CanLeaveGraph()) LoadCore(graph, graphOwner, null);
        }

        // 资产入口共用同一条读取路径，场景组件只提供来源信息，编辑时不借用其运行实例。
        private void LoadAsset(IGraphAsset asset, IGraphOwner owner, bool reload = false)
        {
            if (asset == null || openingAsset != null) return;
            var existing = FocusExisting(asset, null, reload ? this : null);
            if (existing != null) return;
            // 自定义资产读取、切图确认和视图初始化都可能触发再次打开。
            openingAsset = asset;
            try
            {
                var copy = Document.ReadAsset(asset);
                if (copy != null) LoadCore(copy, owner, asset);
            }
            finally { openingAsset = null; }
        }

        private void LoadCore(BaseGraphProcessor graph, IGraphOwner graphOwner, IGraphAsset graphAsset)
        {
            // 先取得新图的独占文档，绑定失败时旧图和历史保持原样。
            var historyLimit = Mathf.Max(50, GraphProcessorEditorSettings.CommandHistoryLimit.Value);
            var next = new GraphEditDocument(graph, historyLimit);
            Mount(next, graphOwner, graphAsset);
        }

        private void Mount(GraphEditDocument next, IGraphOwner graphOwner, IGraphAsset graphAsset)
        {
            var graph = next.Graph;
            var previous = EditDocument;
            var oldAsset = this.graphAsset;
            var oldParent = parentWindow;
            var oldOwner = GraphOwner;
            try { BeforeLoad(graph, graphOwner, graphAsset); }
            catch { next.Dispose(); throw; }
            // 旧视图可以拆掉，旧文档与历史等新窗口装配成功后再释放。
            EditDocument = null;
            try
            {
                if (!ReferenceEquals(oldAsset, graphAsset)) parentWindow = null;
                Clear();
                BindDocument(next, graphOwner, graphAsset);
            }
            catch (Exception failure)
            {
                try { if (EditDocument == next) Clear(); }
                finally { next.Dispose(); }
                if (previous != null)
                {
                    parentWindow = oldParent;
                    try { BindDocument(previous, oldOwner, oldAsset); }
                    catch (Exception restore)
                    {
                        Clear();
                        throw new AggregateException("切图和恢复旧窗口均失败。", failure, restore);
                    }
                }
                throw;
            }
            previous?.Dispose();
        }

        private void BindDocument(GraphEditDocument next, IGraphOwner graphOwner, IGraphAsset graphAsset)
        {
            var graph = next.Graph;
            EditDocument = next;
            this.context = new GraphViewContext(this, EditDocument.Session);
            this.graphProcessor = graph;
            this.unityGraphOwner = graphOwner as UnityObject;
            this.graphAsset = graphAsset;
            this.unityGraphAsset = graphAsset as UnityObject;
            Document.CaptureVersion();

            saveChangesMessage = "图有未保存的修改。关闭前是否保存？";

            Toolbar = new GraphToolbarController(this);
            Panels = new GraphPanelController(this);
            Inspector = new GraphInspectorController(this);
            Variables = new GraphVariableController(this);
            Library = new GraphLibraryController(this);
            Preview = new GraphPreviewController(this);
            SelectionTools = new GraphSelectionController(this);

            this.graphView = NewGraphView();
            this.graphView.SetUp(GraphProcessor, this.context);
            this.graphView.Init();
            this.GraphViewContainer.Add(graphView);

            BuildToolBar();

            GraphProcessorEditorSettings.MiniMapActive.OnValueChanged += OnMiniMapActiveChanged;
            OnMiniMapActiveChanged(GraphProcessorEditorSettings.MiniMapActive.Value);

            AfterLoad();
            Toolbar.BuildStatusBar();
            Panels.BuildCanvasTools();
            Extensions = new GraphExtensionHost(this, Panels);
            SetHasUnsavedChanges(EditDocument.IsDirty);
            SyncSubGraphs();
        }

        private void SyncSubGraphs()
        {
            if (GraphProcessor == null || context == null || context.Session.IsEditing || context.Session.IsApplying ||
                context.Session.IsNotifying || context.Session.IsDisposed || GraphProcessor.HasUnresolvedIssues) return;
            foreach (var node in GraphProcessor.Nodes.Values)
            {
                if (!(node is SubGraphProcessor call) || !call.Call.Asset) continue;
                try
                {
                    var command = new BindSubGraphCommand(call, call.Call.Asset, GraphAsset);
                    if (!command.HasChanges) continue;
                    if (command.DisconnectedCount == 0) context.Do(command);
                    else ShowNotification(new GUIContent($"{call.Title} 接口已变化，请在检查器确认同步。"));
                    RefreshInspectorPanel();
                }
                catch (Exception e) { ShowNotification(new GUIContent(e.Message)); }
            }
        }

        internal void NotifySubGraphSaved()
        {
            foreach (var parent in Resources.FindObjectsOfTypeAll<BaseGraphWindow>())
                if (parent != this && parent.GraphProcessor != null)
                    foreach (var node in parent.GraphProcessor.Nodes.Values)
                        if (node is SubGraphProcessor call && call.Call.Asset == UnityGraphAsset)
                        {
                            parent.SyncSubGraphs();
                            break;
                        }
        }

        protected virtual void BuildToolBar() => Toolbar.BuildToolBar();
        protected virtual void AddNodeProperties(BaseNodeView node, VisualElement container) => Inspector.AddNodeProperties(node, container);
        internal void DrawNodeProperties(BaseNodeView node, VisualElement container) => AddNodeProperties(node, container);
        protected virtual void Save() => Document.SaveDocument();
        public void SaveAs() => Document.SaveDocument(true);
        public bool TrySaveAs(string path, out string error) => Document.TrySave(path ?? string.Empty, out error);
        public bool TrySave(out string error) => Document.TrySave(null, out error);

        // 业务图可以显式指定首次保存的资产类型，已有资产另存为时沿用原类型。
        protected virtual Type NewGraphAssetType => null;
        internal Type AssetType => GraphAsset?.GetType() ?? NewGraphAssetType ?? GraphDocumentController.FindAssetType(GraphProcessor.ModelType);

        internal void AssociateAsset(IGraphAsset asset)
        {
            graphAsset = asset;
            unityGraphAsset = (UnityObject)asset;
            parentWindow = null;
            Toolbar.RefreshBreadcrumbs();
        }
        protected virtual void OnKeyDownCallback(KeyDownEvent evt) => GraphShortcutController.HandleSelection(GraphView, evt);

        protected virtual void AfterLoad()
        {
            Toolbar.RefreshBreadcrumbs();
            Panels.BuildInspectorPanel();
            Library.BuildItemLibraryPanel();
            RefreshInspectorPanel();
            Library.RefreshItemLibraryPanel();
        }

        protected void OnMiniMapActiveChanged(bool newValue)
        {
            graphView.MiniMapActive = newValue;
        }

        internal void NavigateHistory(bool redo)
        {
            var result = redo ? context.Session.Redo() : context.Session.Undo();
            if (result.IsFailure && result.Issues.Count > 0)
                ShowNotification(new GUIContent(result.Issues[0].Message));
            if (!Inspector.IsBound) RefreshInspectorPanel();
            Toolbar.RefreshStatus();
        }

        // 只平移和高亮，目标不存在时保持当前视图。
        public IGraphNavigation Navigation => this;
        public bool PingNode(long id) => SelectionTools?.PingNode(id) == true;

        // 自定义面板和业务窗口复用同一套节点导航交互。
        public Button CreateNodeLink(long id, string missingMessage = null)
        {
            var button = new Button { tooltip = $"节点 #{id} · 单击定位，双击选中" };
            SelectionTools.BindNodeLink(button, () => id, missingMessage);
            return button;
        }
        public void PreviewImport(string formatId, string text)
        {
            if (Preview == null) throw new InvalidOperationException("请先打开图文档。");
            Preview.ClosePreview();
            var plan = GraphExchangeFormats.PlanImport(GraphProcessor, formatId, text);
            Preview.PreviewBatch("导入 " + formatId, plan);
        }

        internal void RequestInspectorRefresh(BaseGraphView source) => Inspector?.RequestInspectorRefresh(source);
        internal void RefreshInspectorPanel() => Inspector?.RefreshPanel();
        internal void AddEditActions(ContextualMenuPopulateEvent evt) => Preview?.AddEditActions(evt);
        internal void PreviewEdit(string title, GraphEdit edit) => Preview?.PreviewEdit(title, edit);
        internal void OpenLibrarySearch(Vector2 panelPosition, PortProcessor source = null) => Library?.OpenLibrarySearch(panelPosition, source);
        internal void BlueprintReady(BaseGraphView view) => Panels?.BlueprintReady(view);
        internal VisualElement AddOverlay(string id, string title, Action close) => CreateOverlay(id, title, close);

        protected VisualElement CreateOverlay(string id, string title, Action close)
        {
            return CreatePanel(id, title, close, GraphViewContainer, "gp-panel");
        }

        private static VisualElement CreatePanel(string id, string title, Action close, VisualElement parent, string styleClass)
        {
            var panel = new VisualElement { name = id };
            panel.AddToClassList(styleClass);
            var header = new VisualElement();
            header.AddToClassList("gp-head");
            header.Add(new Label(title));
            header.Add(new Button(close) { text = "×", tooltip = "收起" });
            panel.Add(header);
            parent.Add(panel);
            return panel;
        }

        #endregion

        #region Public Methods

        public virtual void Clear()
        {

            GraphProcessorEditorSettings.MiniMapActive.OnValueChanged -= OnMiniMapActiveChanged;
            Extensions?.Dispose();
            Extensions = null;
            Preview?.Dispose();
            Inspector?.Dispose();
            Library?.Dispose();
            Variables?.Dispose();
            Panels?.Dispose();
            Toolbar?.Dispose();
            context?.Dispose();
            EditDocument?.Dispose();
            EditDocument = null;
            Preview = null;
            Inspector = null;
            Library = null;
            Variables = null;
            Panels = null;
            Toolbar = null;
            SelectionTools?.ClearPing();
            SelectionTools = null;

            ToolbarLeft.Clear();
            ToolbarCenter.Clear();
            ToolbarRight.Clear();
            GraphViewContainer.Clear();

            graphProcessor = null;
            graphView = null;
            unityGraphOwner = null;
            graphAsset = null;
            unityGraphAsset = null;
            context = null;

            this.rootVisualElement.Unbind();

            this.SetHasUnsavedChanges(false);
        }

        // 重新加载Graph
        public virtual void Reload()
        {

            var owner = GraphOwner;
            var saved = graphAsset ?? unityGraphAsset as IGraphAsset ?? AssetOf(owner);
            if (saved != null)
                LoadAsset(saved, ReferenceEquals(AssetOf(owner), saved) ? owner : null, true);
            else if (GraphProcessor != null && graphView?.parent != GraphViewContainer)
            {
                // 内存图没有可重读的资产。窗口重新启用时保留会话，重建已经解除订阅的面板。
                var current = EditDocument;
                EditDocument = null;
                Mount(current, owner, null);
            }
        }

        // 从GraphOwner加载
        public void LoadFromGraphOwner(IGraphOwner graphOwner)
        {
            var asset = AssetOf(graphOwner);
            if (asset != null) LoadAsset(asset, graphOwner);
            else Load(graphOwner.Graph, graphOwner, null);
        }

        // 从GraphAssetOwner加载
        public void LoadFromGraphAssetOwner(IGraphAssetOwner graphAssetOwner)
        {
            LoadFromGraphOwner(graphAssetOwner);
        }

        // 从Graph资源加载

        public void LoadFromGraphAsset(IGraphAsset graphAsset)
        {
            LoadAsset(graphAsset, null);
        }

        // 直接加载GraphVM对象
        public void LoadFromGraphVM(BaseGraphProcessor graph)
        {
            Load(graph, null, null);
        }

        // 直接加载Graph对象
        public void LoadFromGraph(Graph graph)
        {
            if (FocusExisting(null, graph) != null) return;
            Load(graph.CreateProcessor(), null, null);
        }

        public void SetHasUnsavedChanges(bool value)
        {
            if (hasUnsavedChanges == value) return;
            this.hasUnsavedChanges = value;
            Toolbar?.RefreshBreadcrumbs();
        }

        public virtual void OpenSubgraph(IGraphAsset subgraphAsset)
        {
            if (subgraphAsset == null)
                return;

            // 每张子图保留独立窗口、命令栈、选择和视口。循环引用只切回原窗口。
            if (FocusExisting(subgraphAsset, null) != null) return;
            var type = GraphProcessorEditorUtil.GetViewType(subgraphAsset.GraphType);
            var child = CreateInstance(type) as BaseGraphWindow;
            if (!child) return;
            child.Show();
            child.LoadFromGraphAsset(subgraphAsset);
            if (child.GraphProcessor == null)
            {
                child.Close();
                return;
            }
            child.parentWindow = this;
            child.Toolbar.RefreshBreadcrumbs();
            child.Focus();
        }

        public virtual bool TryGoBackFromSubgraph()
        {
            if (!parentWindow) return false;
            parentWindow.Focus();
            return true;
        }

        #endregion

        private void OnPlayModeStateChanged(PlayModeStateChange obj)
        {
            switch (obj)
            {
                case PlayModeStateChange.EnteredEditMode:
                    Reload();
                    break;
            }
        }

        protected virtual BaseGraphView NewGraphView()
        {
            return new DefaultGraphView();
        }

        #region Static

        /// <summary> 从Graph类型获取对应的GraphWindow </summary>
        public static BaseGraphWindow GetGraphWindow(Type graphType)
        {
            var windowType = GraphProcessorEditorUtil.GetViewType(graphType);
            var windows = Resources.FindObjectsOfTypeAll(windowType);
            BaseGraphWindow window = null;
            foreach (var _window in windows)
            {
                if (_window.GetType() == windowType)
                {
                    window = _window as BaseGraphWindow;
                    break;
                }
            }

            if (window == null)
            {
                window = GetWindow(windowType) as BaseGraphWindow;
            }

            window.Focus();
            return window;
        }

        private static IGraphAsset AssetOf(IGraphOwner owner) =>
            (owner as IGraphAssetOwner)?.GraphAsset ?? owner as IGraphAsset;

        // 资产按 Unity 对象识别，内存图按模型实例识别。检查必须早于克隆、切图提示和窗口分配。
        private static BaseGraphWindow FocusExisting(IGraphAsset asset, Graph model, BaseGraphWindow except = null)
        {
            foreach (var open in Resources.FindObjectsOfTypeAll<BaseGraphWindow>())
            {
                if (!open || open == except) continue;
                bool same = asset != null && (ReferenceEquals(open.openingAsset, asset) ||
                    ReferenceEquals(open.GraphAsset, asset) || asset is UnityObject target && target && target == open.UnityGraphAsset && open.EditDocument != null);
                if (!same && (model == null || !ReferenceEquals(open.GraphProcessor?.Model, model))) continue;
                if (open.rootVisualElement.panel != null) open.Focus();
                return open;
            }
            return null;
        }

        /// <summary> 从GraphOwner打开Graph </summary>
        public static BaseGraphWindow Open(IGraphOwner graphOwner)
        {
            var asset = AssetOf(graphOwner);
            var graph = asset == null ? graphOwner.Graph : null;
            var existing = FocusExisting(asset, graph?.Model);
            if (existing != null) return existing;
            var window = GetGraphWindow(asset?.GraphType ?? graph.ModelType);
            window.LoadFromGraphOwner(graphOwner);
            return window;
        }

        /// <summary> 从GraphAssetOwner打开Graph </summary>
        public static BaseGraphWindow Open(IGraphAssetOwner graphAssetOwner)
        {
            return Open((IGraphOwner)graphAssetOwner);
        }

        /// <summary> 从GraphAsset打开Graph </summary>
        public static BaseGraphWindow Open(IGraphAsset graphAsset)
        {
            var existing = FocusExisting(graphAsset, null);
            if (existing != null) return existing;
            var window = GetGraphWindow(graphAsset.GraphType);
            window.LoadFromGraphAsset(graphAsset);
            return window;
        }

        /// <summary> 打开Graph </summary>
        public static BaseGraphWindow Open(BaseGraphProcessor graph)
        {
            var existing = FocusExisting(null, graph.Model);
            if (existing != null) return existing;
            var window = GetGraphWindow(graph.ModelType);
            window.LoadFromGraphVM(graph);
            return window;
        }

        /// <summary> 打开Graph </summary>
        public static BaseGraphWindow Open(Graph graph)
        {
            var existing = FocusExisting(null, graph);
            if (existing != null) return existing;
            var window = GetGraphWindow(graph.data.GetType());
            window.LoadFromGraph(graph);
            return window;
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
