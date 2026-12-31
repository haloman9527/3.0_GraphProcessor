#if UNITY_EDITOR
using System;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor;
using UnityEditor.UIElements;
using UnityObject = UnityEngine.Object;

namespace Atom.GraphProcessor.Editors
{
    public sealed class GraphEditorOptions
    {
        public bool ReadOnly { get; set; }
        public bool Toolbar { get; set; } = true;
        public bool StatusBar { get; set; } = true;
        public bool CanvasTools { get; set; } = true;
        public bool Blackboard { get; set; } = true;
        internal GraphEditorOptions Copy() => (GraphEditorOptions)MemberwiseClone();
        public string Title { get; set; }
        public string Icon { get; set; }
        public bool Inspector { get; set; } = true;
        public bool NodeLibrary { get; set; } = true;
        public bool Outline { get; set; } = true;
    }

    // 完整的图编辑器。脱离面板只暂停交互，宿主在永久移除时调用 Dispose。
    public class GraphEditorElement : VisualElement, IGraphWorkspace, IGraphNavigation, IDisposable
    {
        private readonly GraphEditorOptions defaults;
        private bool disposed;
        private bool listening;
        internal bool Standalone { get; set; }
        internal Func<IGraphAsset, Graph, bool, bool> FocusExisting;
        internal Action<IGraphAsset> OpenChild;
        internal Action FocusParent;
        internal GraphEditorElement ParentEditor { get; set; }
        internal IGraphAsset OpeningAsset => openingAsset;
        internal event Action SourceChanged;
        internal event Action<string> TitleChanged;
        public event Action<bool> DirtyChanged;
        public event Action<GUIContent> Notification;
        public bool HasUnsavedChanges { get; private set; }
        public bool IsDisposed => disposed;
        public string GraphTitle => Toolbar?.GraphName ?? string.Empty;
        public GraphEditorElement() : this(null) { }
        public GraphEditorElement(GraphEditorOptions options)
        {
            defaults = options?.Copy() ?? new GraphEditorOptions();
            style.flexGrow = 1;
            style.flexBasis = 0;
            style.minWidth = style.minHeight = 0;
            style.overflow = Overflow.Hidden;
            focusable = true;
            tabIndex = -1;
            InitRootVisualElement();
            RegisterCallback<AttachToPanelEvent>(_ => Resume());
            RegisterCallback<DetachFromPanelEvent>(_ => Suspend());
        }

        protected virtual void OnAttached() { }
        protected virtual void OnDetached() { }
        private static event Action<UnityObject> AssetSaved;
        private void Resume()
        {
            if (disposed || listening) return;
            listening = true;
            EditorApplication.projectChanged += ProjectChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            AssetSaved += OnAssetSaved;
            GraphProcessorEditorSettings.MiniMapActive.OnValueChanged += OnMiniMapActiveChanged;
            if (graphView != null && !IsReadOnlyProjection) OnMiniMapActiveChanged(GraphProcessorEditorSettings.MiniMapActive.Value);
            OnAttached();
            ProjectChanged();
        }
        private void Suspend()
        {
            if (!listening) return;
            listening = false;
            EditorApplication.projectChanged -= ProjectChanged;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            AssetSaved -= OnAssetSaved;
            GraphProcessorEditorSettings.MiniMapActive.OnValueChanged -= OnMiniMapActiveChanged;
            OnDetached();
        }
        private void ProjectChanged()
        {
            Toolbar?.RefreshBreadcrumbs();
            SyncSubGraphs();
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Suspend();
            shortcuts.Dispose();
            ClearDocument();
            RemoveFromHierarchy();
            DirtyChanged = null;
            Notification = null;
            TitleChanged = null;
            SourceChanged = null;
            FocusExisting = null;
            OpenChild = null;
            FocusParent = null;
            ParentEditor = null;
        }
        public void ShowNotification(GUIContent message)
        {
            if (Notification != null) Notification(message);
            else Debug.LogWarning(message.text);
        }
        internal void SetTitle(string title) => TitleChanged?.Invoke(title);
        public void SaveChanges() { if (!IsReadOnlyProjection && GraphProcessor != null) Save(); }
        private static IGraphAsset AssetOf(IGraphOwner owner) => (owner as IGraphAssetOwner)?.GraphAsset ?? owner as IGraphAsset;

        #region Fields

        private Toolbar toolbarLeft;
        private Toolbar toolbarCenter;
        private Toolbar toolbarRight;
        private VisualElement graphViewContainer;


        private IGraphOwner graphOwner;
        private UnityObject unityGraphAsset;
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
        private GraphWindowLayout panelLayout;
        internal GraphPanelController Panels { get; private set; }
        internal GraphInspectorController Inspector { get; private set; }
        internal GraphVariableController Variables { get; private set; }
        internal GraphLibraryController Library { get; private set; }
        internal GraphPreviewController Preview { get; private set; }
        internal GraphSelectionController SelectionTools { get; private set; }
        internal GraphViewContext Context => context;
        internal UnityObject UnityGraphOwner => graphOwner as UnityObject;

        #endregion

        #region Properties

        internal VisualElement GraphViewContainer => graphViewContainer;

        public Toolbar ToolbarLeft => toolbarLeft;

        public Toolbar ToolbarCenter => toolbarCenter;

        public Toolbar ToolbarRight => toolbarRight;

        public IGraphOwner GraphOwner => graphOwner;

        public IGraphAsset GraphAsset => graphAsset;

        public UnityObject UnityGraphAsset => unityGraphAsset;

        public GraphEditDocument EditDocument { get; private set; }
        public BaseGraphProcessor GraphProcessor => graphProcessor;

        public BaseGraphView GraphView => graphView;

        // 由业务资产持有数据和撤销记录的图，只挂载扩展页并使用原生画布导航。
        public virtual bool IsProjection => false;
        // 文档权限和界面使用同一份绑定时配置。
        private GraphEditorOptions currentOptions;
        public virtual bool IsReadOnlyProjection => (currentOptions ?? defaults).ReadOnly;
        internal bool HasBlackboard { get; private set; }
        internal bool HasToolbar { get; private set; }
        protected virtual void OnProjectionHistory(bool redo) { }
        protected virtual void OnProjectionCreate() { }
        protected virtual void ConfigureEditor(GraphEditorOptions options) { }
        internal bool HasOutline { get; private set; }
        internal bool CanCreateNode => !IsReadOnlyProjection && (IsProjection || Library != null);
        internal void CreateProjectionNode() { if (!IsReadOnlyProjection) OnProjectionCreate(); }

        #endregion

        #region Private Methods

        private void InitRootVisualElement()
        {
            GraphProcessorEditorStyles.DefaultStyles.GraphWindowTree.CloneTree(this);
            name = "rootVisualContainer";
            shortcuts = new GraphShortcutController(this, OnKeyDownCallback);
            this.styleSheets.Add(GraphProcessorEditorStyles.DefaultStyles.BasicStyle);

            toolbarLeft = this.Q<Toolbar>("ToolbarLeft", "unity-toolbar");
            toolbarCenter = this.Q<Toolbar>("ToolbarCenter", "unity-toolbar");
            toolbarRight = this.Q<Toolbar>("ToolbarRight", "unity-toolbar");
            graphViewContainer = this.Q("GraphViewContainer");

        }

        protected virtual void BeforeLoad(BaseGraphProcessor graph, IGraphOwner graphOwner, IGraphAsset graphAsset)
        {
        }

        protected internal void Load(BaseGraphProcessor graph, IGraphOwner graphOwner, IGraphAsset graphAsset)
        {
            if (disposed) throw new ObjectDisposedException(nameof(GraphEditorElement));
            if (graphAsset != null)
            {
                LoadAsset(graphAsset, graphOwner);
                return;
            }
            if (graph == null || FocusExisting?.Invoke(null, graph.Model, false) == true) return;
            if (Document.CanLeaveGraph()) LoadCore(graph, graphOwner, null);
        }

        // 资产入口共用同一条读取路径，场景组件只提供来源信息，编辑时不借用其运行实例。
        private void LoadAsset(IGraphAsset asset, IGraphOwner owner, bool reload = false)
        {
            if (disposed) throw new ObjectDisposedException(nameof(GraphEditorElement));
            if (asset == null || openingAsset != null) return;
            if (FocusExisting?.Invoke(asset, null, reload) == true) return;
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
            if (disposed) throw new ObjectDisposedException(nameof(GraphEditorElement));
            // 先取得新图的独占文档，绑定失败时旧图和历史保持原样。
            var historyLimit = Mathf.Max(50, GraphProcessorEditorSettings.CommandHistoryLimit.Value);
            var nextOptions = defaults.Copy();
            var previousOptions = currentOptions;
            ConfigureEditor(nextOptions);
            currentOptions = nextOptions;
            try
            {
                var next = new GraphEditDocument(graph, historyLimit, IsReadOnlyProjection);
                Mount(next, graphOwner, graphAsset, previousOptions);
            }
            catch { currentOptions = previousOptions; throw; }
        }

        private void Mount(GraphEditDocument next, IGraphOwner graphOwner, IGraphAsset graphAsset, GraphEditorOptions previousOptions)
        {
            var graph = next.Graph;
            var previous = EditDocument;
            var oldAsset = this.graphAsset;
            var oldParent = ParentEditor;
            var oldLayout = panelLayout;
            var oldOwner = GraphOwner;
            try { BeforeLoad(graph, graphOwner, graphAsset); }
            catch { next.Dispose(); throw; }
            // 旧视图可以拆掉，旧文档与历史等新窗口装配成功后再释放。
            EditDocument = null;
            try
            {
                if (!ReferenceEquals(oldAsset, graphAsset)) ParentEditor = null;
                ClearDocument();
                BindDocument(next, graphOwner, graphAsset);
            }
            catch (Exception failure)
            {
                try { if (EditDocument == next) ClearDocument(); }
                finally { next.Dispose(); }
                if (previous != null)
                {
                    currentOptions = previousOptions;
                    ParentEditor = oldParent;
                    panelLayout = oldLayout;
                    try { BindDocument(previous, oldOwner, oldAsset); SourceChanged?.Invoke(); }
                    catch (Exception restore)
                    {
                        ClearDocument();
                        throw new AggregateException("切图和恢复旧窗口均失败。", failure, restore);
                    }
                }
                throw;
            }
            previous?.Dispose();
            SourceChanged?.Invoke();
        }

        private void BindDocument(GraphEditDocument next, IGraphOwner graphOwner, IGraphAsset graphAsset)
        {
            var graph = next.Graph;
            EditDocument = next;
            this.context = new GraphViewContext(this, EditDocument.Session);
            this.graphProcessor = graph;
            this.graphOwner = graphOwner;
            this.graphAsset = graphAsset;
            this.unityGraphAsset = graphAsset as UnityObject;
            Document.CaptureVersion();

            var options = currentOptions;
            HasToolbar = options.Toolbar;
            HasBlackboard = options.Blackboard && !IsProjection && !IsReadOnlyProjection && GraphCapabilities.AllowsVariables(graph);
            HasOutline = options.Outline && !IsReadOnlyProjection;
            Toolbar = new GraphToolbarController(this, options);
            if (panelLayout?.ModelType != graph.ModelType || panelLayout.ReadOnly != IsReadOnlyProjection)
                panelLayout = new GraphWindowLayout(graph, IsProjection, IsReadOnlyProjection);
            Panels = new GraphPanelController(this, panelLayout);
            Inspector = options.Inspector ? new GraphInspectorController(this) : null;
            Variables = new GraphVariableController(this);
            Library = options.NodeLibrary && !IsProjection && !IsReadOnlyProjection ? new GraphLibraryController(this) : null;
            Preview = IsReadOnlyProjection ? null : new GraphPreviewController(this);
            SelectionTools = new GraphSelectionController(this);

            this.graphView = NewGraphView();
            this.graphView.SetUp(GraphProcessor, this.context);
            this.GraphViewContainer.Add(graphView);
            this.graphView.Init();

            bool readOnly = IsReadOnlyProjection;
            this.Q("GraphToolbar").style.display = options.Toolbar ? StyleKeyword.Null : DisplayStyle.None;
            this.Q("GraphStatus").style.display = readOnly || !options.StatusBar ? DisplayStyle.None : StyleKeyword.Null;
            if (readOnly)
            {
                graphView.MiniMapActive = false;
                if (options.Toolbar) Toolbar.BuildToolBar();
                Toolbar.RefreshBreadcrumbs();
                if (Inspector != null)
                {
                    Panels.BuildInspectorPanel();
                    Panels.RestoreLayout();
                }
                return;
            }
            if (options.Toolbar) BuildToolBar();
            OnMiniMapActiveChanged(GraphProcessorEditorSettings.MiniMapActive.Value);

            AfterLoad();
            Toolbar.BuildStatusBar(options.StatusBar);
            Panels.BuildCanvasTools(options.CanvasTools);
            Extensions = new GraphExtensionHost(this, Panels);
            Panels.RestoreLayout();
            SetHasUnsavedChanges(EditDocument.IsDirty);
            SyncSubGraphs();
        }

        private void SyncSubGraphs()
        {
            if (IsReadOnlyProjection || GraphProcessor == null || context == null || context.Session.IsEditing || context.Session.IsApplying ||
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

        internal void NotifySubGraphSaved() => AssetSaved?.Invoke(UnityGraphAsset);
        private void OnAssetSaved(UnityObject asset)
        {
            if (!asset || asset == UnityGraphAsset || GraphProcessor == null) return;
            foreach (var node in GraphProcessor.Nodes.Values)
                if (node is SubGraphProcessor call && call.Call.Asset == asset) { SyncSubGraphs(); break; }
        }

        protected virtual void BuildToolBar() => Toolbar.BuildToolBar();
        protected static Button CreateGraphAction(string id, string icon, string text, Action action, int width) =>
            BlueprintArt.ActionButton(id, icon, text, action, width);

        protected static VisualElement CreateInspectorSection(string title, bool first = false, string icon = "config") =>
            GraphInspectorController.CreateSectionHeader(title, first, icon);

        protected void AddOutlineToggle() => Toolbar.AddOutlineToggle();
        protected void AddInspectorToggle() => Toolbar.AddInspectorToggle();
        protected virtual void AddNodeProperties(BaseNodeView node, VisualElement container) => Inspector?.AddNodeProperties(node, container);
        protected virtual void AddGraphProperties(VisualElement container) => Inspector?.AddGraphProperties(container);
        protected virtual void AddConnectionProperties(BaseConnectionView edge, VisualElement container) => Inspector?.AddConnectionProperties(edge, container);
        internal void DrawGraphProperties(VisualElement container) => AddGraphProperties(container);
        internal void DrawConnectionProperties(BaseConnectionView edge, VisualElement container) => AddConnectionProperties(edge, container);
        internal void DrawNodeProperties(BaseNodeView node, VisualElement container) => AddNodeProperties(node, container);
        protected virtual void Save() => Document.SaveDocument();
        public void SaveAs() { if (IsReadOnlyProjection) return; if (IsProjection) Save(); else Document.SaveDocument(true); }
        public bool TrySaveAs(string path, out string error) => Document.TrySave(path ?? string.Empty, out error);
        public bool TrySave(out string error) => Document.TrySave(null, out error);

        // 业务图可以显式指定首次保存的资产类型，已有资产另存为时沿用原类型。
        protected virtual Type NewGraphAssetType => null;
        internal Type AssetType => GraphAsset?.GetType() ?? NewGraphAssetType ?? GraphDocumentController.FindAssetType(GraphProcessor.ModelType);

        internal void AssociateAsset(IGraphAsset asset)
        {
            graphAsset = asset;
            unityGraphAsset = (UnityObject)asset;
            ParentEditor = null;
            SourceChanged?.Invoke();
            Toolbar.RefreshBreadcrumbs();
        }
        protected virtual void OnKeyDownCallback(KeyDownEvent evt) => GraphShortcutController.HandleSelection(GraphView, evt);

        protected virtual void AfterLoad()
        {
            Toolbar.RefreshBreadcrumbs();
            Panels.BuildInspectorPanel();
            if (Library == null) return;
            Library.BuildItemLibraryPanel();
            Library.RefreshItemLibraryPanel();
        }

        protected void OnMiniMapActiveChanged(bool newValue)
        {
            if (graphView != null && !IsReadOnlyProjection) graphView.MiniMapActive = newValue;
        }

        internal void NavigateHistory(bool redo)
        {
            if (IsReadOnlyProjection) return;
            if (IsProjection) { OnProjectionHistory(redo); return; }
            var result = redo ? context.Session.Redo() : context.Session.Undo();
            if (result.IsFailure && result.Issues.Count > 0)
                ShowNotification(new GUIContent(result.Issues[0].Message));
            if (Inspector?.IsBound == false) RefreshInspectorPanel();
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
            if (IsReadOnlyProjection) throw new InvalidOperationException("只读图不支持导入。");
            if (Preview == null) throw new InvalidOperationException("请先打开图文档。");
            Preview.ClosePreview();
            var plan = GraphExchangeFormats.PlanImport(GraphProcessor, formatId, text);
            Preview.PreviewBatch("导入 " + formatId, plan);
        }

        internal void RequestInspectorRefresh(BaseGraphView source)
        {
            if (Inspector != null) Inspector.RequestInspectorRefresh(source);
            else if (SelectionTools?.Tracing == true) SelectionTools.RefreshTrace();
        }
        internal void RefreshInspectorPanel()
        {
            if (Inspector != null) Inspector.RefreshPanel();
            else if (SelectionTools?.Tracing == true) SelectionTools.RefreshTrace();
        }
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

        public virtual void ClearDocument()
        {

            Extensions?.Dispose();
            Extensions = null;
            Preview?.Dispose();
            Inspector?.Dispose();
            Library?.Dispose();
            Variables?.Dispose();
            Panels?.Dispose();
            Toolbar?.Dispose();
            // 切换标签也会触发 DetachFromPanelEvent，只有窗口释放画布时才解除节点绑定。
            graphView?.Uninit();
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
            graphOwner = null;
            graphAsset = null;
            unityGraphAsset = null;
            context = null;

            this.Unbind();

            this.SetHasUnsavedChanges(false);
            SourceChanged?.Invoke();
        }

        // 重新加载Graph
        public virtual void Reload()
        {

            var owner = GraphOwner;
            var saved = graphAsset ?? unityGraphAsset as IGraphAsset ?? AssetOf(owner);
            if (saved != null)
                LoadAsset(saved, ReferenceEquals(AssetOf(owner), saved) ? owner : null, true);
            else if (GraphProcessor != null)
            {
                // 内存图没有可重读的资产。保留原会话并重建界面。
                var current = EditDocument;
                EditDocument = null;
                Mount(current, owner, null, currentOptions);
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
            if (FocusExisting?.Invoke(null, graph, false) == true) return;
            Load(graph.CreateProcessor(), null, null);
        }

        public void SetHasUnsavedChanges(bool value)
        {
            if (HasUnsavedChanges == value) return;
            HasUnsavedChanges = value;
            DirtyChanged?.Invoke(value);
            Toolbar?.RefreshBreadcrumbs();
        }

        public virtual void OpenSubgraph(IGraphAsset subgraphAsset)
        {
            if (subgraphAsset == null)
                return;

            if (OpenChild != null) OpenChild(subgraphAsset);
            else BaseGraphWindow.Open(subgraphAsset);
        }

        public virtual bool TryGoBackFromSubgraph()
        {
            if (ParentEditor == null || ParentEditor.IsDisposed) return false;
            FocusParent?.Invoke();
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

    }
}
#endif
