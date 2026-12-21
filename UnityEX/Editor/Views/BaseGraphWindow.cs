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
using System.Collections.Generic;
using System.Reflection;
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
    public abstract partial class BaseGraphWindow : BaseEditorWindow
    {
        #region Fields

        private Toolbar toolbarLeft;
        private Toolbar toolbarCenter;
        private Toolbar toolbarRight;
        private VisualElement graphViewContainer;
        private VisualElement inspectorView;
        private VisualElement inspectorBody;
        private VisualElement itemLibraryBody;
        private Label inspectorHint;
        private ListView itemLibraryList;
        private TextField itemLibrarySearch;
        private List<NodeMenuWindow.INodeEntry> itemLibraryEntries;
        private List<NodeMenuWindow.INodeEntry> itemLibraryFiltered;
        private VisualElement blackboardFoldout;
        private TextField blackboardKeyField;
        private TextField blackboardValueField;
        private Button blackboardSetButton;
        private Button blackboardRemoveButton;
        private ListView blackboardList;
        private readonly List<KeyValuePair<string, object>> blackboardEntries = new List<KeyValuePair<string, object>>(64);
        [SerializeField] private BaseGraphWindow parentWindow;
        private VisualElement breadcrumbContainer;
        private Label breadcrumbPath;
        private Button diagnosticBadge;
        private ToolbarButton breadcrumbBackButton;

        [SerializeField] private UnityObject unityGraphOwner;
        [SerializeField] private UnityObject unityGraphAsset;
        private SerializedObject unityGraphAssetSO;
        private IGraphAsset graphAsset;
        private BaseGraphProcessor graphProcessor;
        private BaseGraphView graphView;
        private GraphViewContext context;
        private ToolbarButton togSnap;
        private ToolbarButton togInspector;
        private ToolbarButton togItemLibrary;

        #endregion

        #region Properties

        private VisualElement GraphViewContainer => graphViewContainer;
        private VisualElement InspectorView => inspectorView;

        public Toolbar ToolbarLeft => toolbarLeft;

        public Toolbar ToolbarCenter => toolbarCenter;

        public Toolbar ToolbarRight => toolbarRight;

        public IGraphOwner GraphOwner => unityGraphOwner as IGraphOwner;

        public IGraphAsset GraphAsset => graphAsset;

        public UnityObject UnityGraphAsset => unityGraphAsset;

        public SerializedObject UnityGraphAssetSO => unityGraphAssetSO;

        public BaseGraphProcessor GraphProcessor => graphProcessor;

        public BaseGraphView GraphView => graphView;

        #endregion

        #region Unity

        protected virtual void OnEnable()
        {
            InitRootVisualElement();
            Reload();

            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        protected virtual void OnDestroy()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            if (Selection.activeObject is ObjectInspector objectInspector && objectInspector.target is GraphElement)
                Selection.activeObject = null;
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
            rootVisualElement.RegisterCallback<KeyDownEvent>(DispatchShortcut, TrickleDown.TrickleDown);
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
            LoadCore(graph, graphOwner, graphAsset, false);
        }

        private void LoadCore(BaseGraphProcessor graph, IGraphOwner graphOwner, IGraphAsset graphAsset, bool confirmed)
        {
            if (graph == null || (!confirmed && !CanLeaveGraph()))
                return;
            if (!ReferenceEquals(this.graphAsset, graphAsset))
                parentWindow = null;
            Clear();

            BeforeLoad(graph, graphOwner, graphAsset);

            var historyLimit = Mathf.Max(50, GraphProcessorEditorSettings.CommandHistoryLimit.Value);
            this.context = new GraphViewContext(this, new GraphEditSession(graph, historyLimit));
            this.graphProcessor = graph;
            this.unityGraphOwner = graphOwner as UnityObject;
            this.graphAsset = graphAsset;
            this.unityGraphAsset = graphAsset as UnityObject;
            sourceVersion = AssetVersion();
            saveChangesMessage = "图有未保存的修改。关闭前是否保存？";

            if (unityGraphAsset)
            {
                if (this.unityGraphAssetSO?.targetObject != unityGraphAsset)
                    this.unityGraphAssetSO = new SerializedObject(unityGraphAsset);
            }
            else
            {
                this.unityGraphAssetSO = null;
            }

            this.graphView = NewGraphView();
            this.graphView.SetUp(GraphProcessor, this.context);
            this.graphView.Init();
            this.GraphViewContainer.Add(graphView);

            BuildToolBar();

            GraphProcessorEditorSettings.MiniMapActive.OnValueChanged += OnMiniMapActiveChanged;
            OnMiniMapActiveChanged(GraphProcessorEditorSettings.MiniMapActive.Value);
            GraphProcessorEditorSettings.GridSnapActive.OnValueChanged += OnGridSnapActiveChanged;
            OnGridSnapActiveChanged(GraphProcessorEditorSettings.GridSnapActive.Value);

            AfterLoad();
            BuildStatusBar();
        }

        protected virtual void AfterLoad()
        {
            RefreshBreadcrumbs();
            BuildInspectorPanel();
            BuildItemLibraryPanel();
            GraphView.graphViewChanged += OnGraphViewChangedRefreshInspector;
            GraphView.RegisterCallback<MouseUpEvent>(OnGraphMouseUpRefreshInspector);
            RefreshInspectorPanel();
            RefreshItemLibraryPanel();
        }

        protected void OnMiniMapActiveChanged(bool newValue)
        {
            graphView.MiniMapActive = newValue;
            mapToggle?.EnableInClassList("gp-active", newValue);
        }

        protected void OnGridSnapActiveChanged(bool newValue)
        {
            if (togSnap != null)
                togSnap.EnableInClassList("gp-active", newValue);
        }

        #endregion

        #region Public Methods

        public virtual void Clear()
        {
            if (graphView != null)
            {
                graphView.graphViewChanged -= OnGraphViewChangedRefreshInspector;
                graphView.UnregisterCallback<MouseUpEvent>(OnGraphMouseUpRefreshInspector);
            }

            context?.Dispose();
            ClearPanels();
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

            GraphProcessorEditorSettings.MiniMapActive.OnValueChanged -= OnMiniMapActiveChanged;
            GraphProcessorEditorSettings.GridSnapActive.OnValueChanged -= OnGridSnapActiveChanged;
            GraphProcessorEditorSettings.InspectorActive.OnValueChanged -= OnInspectorActiveChanged;
            GraphProcessorEditorSettings.ItemLibraryActive.OnValueChanged -= OnItemLibraryActiveChanged;
            togSnap = null;
            togInspector = null;
            togItemLibrary = null;
            breadcrumbBackButton = null;
            itemLibraryEntries = null;
            itemLibraryFiltered = null;
            blackboardFoldout = null;
            blackboardKeyField = null;
            blackboardValueField = null;
            blackboardSetButton = null;
            blackboardRemoveButton = null;
            blackboardList = null;
            blackboardEntries.Clear();
            breadcrumbContainer = null;
            breadcrumbPath = null;
            diagnosticBadge = null;

            this.SetHasUnsavedChanges(false);
        }

        // 重新加载Graph
        public virtual void Reload()
        {

            if (unityGraphOwner is IGraphAssetOwner graphAssetOwner && graphAssetOwner.GraphAsset != null)
            {
                LoadFromGraphAssetOwner(graphAssetOwner);
            }
            else if (graphAsset is IGraphOwner graphOwner)
            {
                LoadFromGraphOwner(graphOwner);
            }
            else if (graphAsset != null)
            {
                LoadFromGraphAsset(graphAsset);
            }
            else if (GraphProcessor is BaseGraphProcessor graphVM)
            {
                LoadFromGraphVM(graphVM);
            }
            else if (this.unityGraphAsset != null)
            {
                if (unityGraphAsset is IGraphAsset asset)
                    LoadFromGraphAsset(asset);
            }
        }

        // 从GraphOwner加载
        public void LoadFromGraphOwner(IGraphOwner graphOwner)
        {
            Load(graphOwner.Graph, graphOwner, graphOwner as IGraphAsset);
        }

        // 从GraphAssetOwner加载
        public void LoadFromGraphAssetOwner(IGraphAssetOwner graphAssetOwner)
        {
            Load(graphAssetOwner.Graph, graphAssetOwner, graphAssetOwner.GraphAsset);
        }

        // 从Graph资源加载
        public void LoadFromGraphAsset(IGraphAsset graphAsset)
        {
            // 先保存当前工作副本，再读取目标资产，避免重新加载时拿到旧快照。
            if (graphAsset == null || !CanLeaveGraph()) return;
            var graphData = graphAsset.LoadCloneOrCreate(out var message);
            if (graphData == null)
            {
                Debug.LogError(message);
                return;
            }

            if (!string.IsNullOrEmpty(message))
                Debug.LogWarning(message);

            var graph = ViewModelFactory.ProduceViewModel(graphData) as BaseGraphProcessor;
            if (graph == null)
            {
                Debug.LogError($"No graph processor is registered for graph type {graphData.GetType().Name}.");
                return;
            }

            LoadCore(graph, null, graphAsset, true);
        }

        // 直接加载GraphVM对象
        public void LoadFromGraphVM(BaseGraphProcessor graph)
        {
            Load(graph, null, null);
        }

        // 直接加载Graph对象
        public void LoadFromGraph(BaseGraph graph)
        {
            Load(ViewModelFactory.ProduceViewModel(graph) as BaseGraphProcessor, null, null);
        }

        public void SetHasUnsavedChanges(bool value)
        {
            if (hasUnsavedChanges == value) return;
            this.hasUnsavedChanges = value;
            RefreshBreadcrumbs();
        }

        public virtual void OpenSubgraph(IGraphAsset subgraphAsset)
        {
            if (subgraphAsset == null)
                return;

            // 每张子图保留独立窗口、命令栈、选择和视口。循环引用只切回原窗口。
            foreach (var open in Resources.FindObjectsOfTypeAll<BaseGraphWindow>())
            {
                if (ReferenceEquals(open.GraphAsset, subgraphAsset))
                {
                    open.Focus();
                    return;
                }
            }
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
            child.RefreshBreadcrumbs();
            child.Focus();
        }

        public virtual bool TryGoBackFromSubgraph()
        {
            if (!parentWindow) return false;
            parentWindow.Focus();
            return true;
        }

        #endregion

        #region Callbacks

        private Hash128 sourceVersion;
        private Hash128 AssetVersion()
        {
            return unityGraphAsset && EditorUtility.IsPersistent(unityGraphAsset)
                ? AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(unityGraphAsset))
                : default;
        }

        private bool CanLeaveGraph()
        {
            if (!hasUnsavedChanges || GraphProcessor == null) return true;
            var action = EditorUtility.DisplayDialogComplex("切换图", "当前图有未保存的修改。", "保存并继续", "取消", "放弃修改");
            if (action == 0)
            {
                if (GraphAsset == null) ShowNotification(new GUIContent("当前图没有关联资产，无法直接保存"));
                else Save();
            }
            return action == 2 || !hasUnsavedChanges;
        }

        private string SaveBlockReason()
        {
            if (GraphProcessor == null || GraphAsset == null) return "当前图没有可写的资产。";
            if (GraphProcessor.HasUnresolvedIssues) return "加载时发现无法还原的记录，已保护原资产。请修复原始记录后重新加载。";
            if (unityGraphAsset && UnityEditor.SerializationUtility.HasManagedReferencesWithMissingTypes(unityGraphAsset))
                return "资产中存在缺失类型，请先恢复脚本或类型映射。";
            if (sourceVersion != AssetVersion()) return "磁盘资产或其依赖已更新，请先核对外部修改。";
            if (unityGraphAsset && EditorUtility.IsPersistent(unityGraphAsset) && !AssetDatabase.IsOpenForEdit(unityGraphAsset))
                return "资产只读，请检查版本控制和写入权限。";
            if (GraphProcessor is IGraphProfile profile)
                foreach (var node in GraphProcessor.Nodes.Values)
                    if (profile.Registry.Find(node.ModelType) == null) return $"节点 {node.ID} 未在当前图注册，请检查资产类型。";
            var validation = GraphProcessor.ValidateModel();
            return validation.HasIssues ? validation.Messages[0] : null;
        }

        protected virtual void Save()
        {
            if (context?.Session.IsEditing == true) { ShowNotification(new GUIContent("请先结束当前编辑。")); return; }
            var reason = SaveBlockReason();
            if (reason != null)
            {
                EditorUtility.DisplayDialog("无法保存图", reason, "返回检查");
                return;
            }
            var snapshot = GraphProcessorEditorUtil.Clone(GraphProcessor.Model);
            if (snapshot.nodes.Count != GraphProcessor.Model.nodes.Count ||
                snapshot.connections.Count != GraphProcessor.Model.connections.Count ||
                GraphValidationUtil.Validate(snapshot).HasIssues)
            {
                EditorUtility.DisplayDialog("无法保存图", "序列化副本未通过校验，保留原资产。", "返回检查");
                return;
            }
            GraphAsset.SaveGraph(snapshot);
            if (unityGraphAsset)
            {
                EditorUtility.SetDirty(unityGraphAsset);
                AssetDatabase.SaveAssetIfDirty(unityGraphAsset);
                if (EditorUtility.IsPersistent(unityGraphAsset) && EditorUtility.IsDirty(unityGraphAsset))
                {
                    ShowNotification(new GUIContent("资产写入未完成，保留修改状态"));
                    return;
                }
            }
            sourceVersion = AssetVersion();
            context.Saved();
        }

        private void OnPlayModeStateChanged(PlayModeStateChange obj)
        {
            switch (obj)
            {
                case PlayModeStateChange.EnteredEditMode:
                    Reload();
                    break;
            }
        }

        #endregion

        #region Overrides

        protected virtual BaseGraphView NewGraphView()
        {
            return new DefaultGraphView();
        }

        protected virtual void OnKeyDownCallback(KeyDownEvent evt)
        {
            if (evt.commandKey || evt.ctrlKey)
            {
                switch (evt.keyCode)
                {
                    case KeyCode.Z:
                        NavigateHistory(evt.shiftKey);
                        evt.StopPropagation();
                        break;
                    case KeyCode.Y:
                        NavigateHistory(true);
                        evt.StopPropagation();
                        break;
                    case KeyCode.S:
                    {
                        Save();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.C:
                    {
                        GraphView?.CopySelectionToClipboard();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.X:
                    {
                        GraphView?.CutSelectionToClipboard();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.V:
                    {
                        GraphView?.PasteClipboard();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.D:
                    {
                        GraphView?.DuplicateSelection();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.Alpha1:
                    {
                        GraphView?.AlignSelectionLeft();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.Alpha2:
                    {
                        GraphView?.AlignSelectionRight();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.Alpha3:
                    {
                        GraphView?.AlignSelectionTop();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.Alpha4:
                    {
                        GraphView?.AlignSelectionBottom();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.Alpha5:
                    {
                        GraphView?.DistributeSelectionHorizontal();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.Alpha6:
                    {
                        GraphView?.DistributeSelectionVertical();
                        evt.StopImmediatePropagation();
                        break;
                    }
                }
            }
        }

        private GraphViewChange OnGraphViewChangedRefreshInspector(GraphViewChange changes)
        {
            RefreshInspectorPanel();
            return changes;
        }

        private void OnGraphMouseUpRefreshInspector(MouseUpEvent evt)
        {
            RefreshInspectorPanel();
        }

        private void BuildInspectorPanel()
        {
            BuildOverlayFrames();
            itemLibrarySearch = new TextField() { name = "ItemLibrarySearch", value = string.Empty };
            itemLibrarySearch.label = "搜索";
            itemLibrarySearch.RegisterValueChangedCallback(_ => RefreshItemLibraryPanel());
            itemLibraryBody.Add(itemLibrarySearch);

            itemLibraryList = new ListView();
            itemLibraryList.style.flexGrow = 1;
            itemLibraryList.virtualizationMethod = CollectionVirtualizationMethod.DynamicHeight;
            itemLibraryList.selectionType = SelectionType.Single;
            itemLibraryList.makeItem = () => new Label();
            itemLibraryList.bindItem = (element, index) =>
            {
                if (element is Label label && itemLibraryFiltered != null && index >= 0 && index < itemLibraryFiltered.Count)
                    label.text = itemLibraryFiltered[index].Path;
            };
            itemLibraryList.itemsChosen += _ =>
            {
                if (itemLibraryList.selectedIndex < 0 || itemLibraryFiltered == null || itemLibraryList.selectedIndex >= itemLibraryFiltered.Count)
                    return;
                GraphView?.CreateNodeFromLibraryEntry(itemLibraryFiltered[itemLibraryList.selectedIndex]);
                RefreshInspectorPanel();
            };
            itemLibraryBody.Add(itemLibraryList);

            blackboardFoldout = CreateOverlay("Blackboard", "黑板 · 会话变量", ToggleBlackboard);
            blackboardFoldout.style.marginTop = 8;

            blackboardKeyField = new TextField() { label = "变量" };
            blackboardValueField = new TextField() { label = "值" };

            var blackboardButtonsRow = new VisualElement();
            blackboardButtonsRow.style.flexDirection = FlexDirection.Row;
            blackboardButtonsRow.style.marginTop = 2;
            blackboardButtonsRow.style.marginBottom = 4;

            blackboardSetButton = new Button(OnSetBlackboardClicked) { text = "写入" };
            blackboardSetButton.style.width = 64;
            blackboardRemoveButton = new Button(OnRemoveBlackboardClicked) { text = "删除" };
            blackboardRemoveButton.style.width = 72;
            blackboardRemoveButton.style.marginLeft = 6;

            blackboardButtonsRow.Add(blackboardSetButton);
            blackboardButtonsRow.Add(blackboardRemoveButton);

            blackboardList = new ListView();
            blackboardList.style.flexGrow = 1;
            blackboardList.style.height = 120;
            blackboardList.virtualizationMethod = CollectionVirtualizationMethod.DynamicHeight;
            blackboardList.selectionType = SelectionType.Single;
            blackboardList.makeItem = () => new Label();
            blackboardList.bindItem = (element, index) =>
            {
                if (!(element is Label label) || index < 0 || index >= blackboardEntries.Count)
                    return;

                var pair = blackboardEntries[index];
                label.text = $"{pair.Key} = {pair.Value}";
            };
            blackboardList.selectionChanged += _ =>
            {
                var idx = blackboardList.selectedIndex;
                if (idx < 0 || idx >= blackboardEntries.Count)
                    return;
                blackboardKeyField.value = blackboardEntries[idx].Key;
                blackboardValueField.value = blackboardEntries[idx].Value?.ToString() ?? string.Empty;
            };

            blackboardFoldout.Add(blackboardKeyField);
            blackboardFoldout.Add(blackboardValueField);
            blackboardFoldout.Add(blackboardButtonsRow);
            blackboardFoldout.Add(blackboardList);
            blackboardFoldout.Add(new Label("仅当前会话有效，保存图不会写入变量。") { style = { whiteSpace = WhiteSpace.Normal } });
            RefreshBlackboardList();
            UpdatePanels();
        }

        private void RefreshInspectorPanel()
        {
            if (inspectorBody == null || GraphView == null || !GraphProcessorEditorSettings.InspectorActive.Value)
                return;

            DisposeProperties();
            inspectorBody.Clear();
            var selectedCount = GraphView.selection.Count;
            inspectorHint.text = selectedCount == 0 ? "图概览" : $"已选择 {selectedCount} 项";
            RefreshBreadcrumbs();
            if (selectedCount == 0)
            {
                var graphInfo = new Label($"节点  {GraphProcessor?.Model?.nodes?.Count ?? 0}\n连线  {GraphProcessor?.Model?.connections?.Count ?? 0}\n分组  {GraphProcessor?.Model?.groups?.Count ?? 0}\n便签  {GraphProcessor?.Model?.notes?.Count ?? 0}");
                graphInfo.text += $"\n背景区域  {GraphProcessor?.Model?.placemats?.Count ?? 0}";
                graphInfo.style.whiteSpace = WhiteSpace.Normal;
                graphInfo.style.color = new Color(0.82f, 0.86f, 0.95f, 0.95f);
                inspectorBody.Add(graphInfo);
                return;
            }

            if (selectedCount > 1) AddBatchFields();
            var subgraphAssets = CollectSelectedSubgraphAssets();
            if (subgraphAssets.Count > 0)
            {
                var sectionTitle = new Label("关联子图");
                sectionTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
                sectionTitle.style.marginTop = 6;
                sectionTitle.style.marginBottom = 4;
                inspectorBody.Add(sectionTitle);

                for (var i = 0; i < subgraphAssets.Count; i++)
                {
                    var subgraphAsset = subgraphAssets[i];
                    var btnOpenSubgraph = new Button(() => OpenSubgraph(subgraphAsset));
                    btnOpenSubgraph.text = $"打开 {(subgraphAsset as UnityObject)?.name ?? subgraphAsset.GraphType.Name}";
                    btnOpenSubgraph.style.marginBottom = 2;
                    inspectorBody.Add(btnOpenSubgraph);
                }
            }

            foreach (var item in GraphView.selection)
            {
                var title = new Label(item.GetType().Name);
                title.style.unityFontStyleAndWeight = FontStyle.Bold;
                title.style.marginTop = 6;
                inspectorBody.Add(title);
                if (item is BaseNodeView node)
                {
                    title.text = node.ViewModel.Title;
                    title.AddToClassList("gp-title");
                    var meta = new Label($"{node.ViewModel.ModelType.Name}   ·   #{node.ViewModel.ID}");
                    meta.AddToClassList("gp-meta");
                    inspectorBody.Add(meta);
                    if (selectedCount == 1) AddNodeProperties(node, inspectorBody);
                }
                else if (item is GroupView group)
                    inspectorBody.Add(new Label(group.ViewModel.GroupName));
                else if (item is StickyNoteView note)
                    inspectorBody.Add(new Label(note.ViewModel.Title));
                else if (item is PlacematView placemat)
                    inspectorBody.Add(new Label($"{placemat.ViewModel.Title} [{placemat.ViewModel.Size.x}x{placemat.ViewModel.Size.y}]"));
                else if (item is BaseConnectionView connection)
                    inspectorBody.Add(new Label($"{connection.ViewModel.FromNodeID}:{connection.ViewModel.FromPortName} -> {connection.ViewModel.ToNodeID}:{connection.ViewModel.ToPortName}"));
            }

        }

        private void OnSetBlackboardClicked()
        {
            if (GraphProcessor?.Blackboard == null)
                return;

            var key = blackboardKeyField?.value?.Trim();
            if (string.IsNullOrEmpty(key))
                return;

            var oldExists = GraphProcessor.Blackboard.TryGet(key, out object oldValue);
            object newValue = blackboardValueField?.value ?? string.Empty;
            if (oldExists && oldValue != null && !(oldValue is string))
            {
                var type = oldValue.GetType();
                if (!type.IsPrimitive || type == typeof(IntPtr) || type == typeof(UIntPtr))
                {
                    ShowNotification(new GUIContent("此类型仅支持查看"));
                    return;
                }
                try { newValue = Convert.ChangeType(newValue, type); }
                catch (Exception e) when (e is FormatException || e is OverflowException || e is InvalidCastException)
                {
                    ShowNotification(new GUIContent($"请输入有效的 {type.Name} 值"));
                    return;
                }
            }
            if (oldExists && Equals(oldValue, newValue))
                return;

            context?.Do(() =>
            {
                GraphProcessor.Blackboard.Set(key, newValue);
            }, () =>
            {
                if (oldExists)
                    GraphProcessor.Blackboard.Set(key, oldValue);
                else
                    GraphProcessor.Blackboard.Remove(key);
            });

            RefreshBlackboardList();
            RefreshInspectorPanel();
        }

        private void OnRemoveBlackboardClicked()
        {
            if (GraphProcessor?.Blackboard == null)
                return;

            var key = blackboardKeyField?.value?.Trim();
            if (string.IsNullOrEmpty(key))
                return;

            if (!GraphProcessor.Blackboard.TryGet(key, out object oldValue))
                return;

            context?.Do(() =>
            {
                GraphProcessor.Blackboard.Remove(key);
            }, () =>
            {
                GraphProcessor.Blackboard.Set(key, oldValue);
            });

            RefreshBlackboardList();
            RefreshInspectorPanel();
        }

        private void RefreshBlackboardList()
        {
            if (blackboardList == null)
                return;

            blackboardEntries.Clear();
            var blackboardRaw = GraphProcessor?.Blackboard?.Blackboard;
            if (blackboardRaw != null)
            {
                foreach (var pair in blackboardRaw.EnumerateValues())
                {
                    blackboardEntries.Add(new KeyValuePair<string, object>(pair.Key, pair.Value));
                }

                blackboardEntries.Sort((a, b) => string.Compare(a.Key, b.Key, StringComparison.Ordinal));
            }

            blackboardList.itemsSource = blackboardEntries;
            blackboardList.Rebuild();
        }

        private void BuildItemLibraryPanel()
        {
            itemLibraryEntries = GraphView?.CollectNodeMenuEntries() ?? new List<NodeMenuWindow.INodeEntry>();
            itemLibraryFiltered = new List<NodeMenuWindow.INodeEntry>(itemLibraryEntries);
            if (itemLibraryList != null)
            {
                itemLibraryList.itemsSource = itemLibraryFiltered;
                itemLibraryList.Rebuild();
            }
        }

        private void RefreshItemLibraryPanel()
        {
            if (itemLibraryBody == null)
                return;

            var showLibrary = GraphProcessorEditorSettings.ItemLibraryActive.Value && !showBlackboard;
            itemLibraryBody.style.display = showLibrary ? DisplayStyle.Flex : DisplayStyle.None;
            if (!showLibrary)
                return;

            if (itemLibraryEntries == null)
                BuildItemLibraryPanel();

            itemLibraryFiltered.Clear();
            var query = itemLibrarySearch?.value;
            if (string.IsNullOrWhiteSpace(query))
            {
                itemLibraryFiltered.AddRange(itemLibraryEntries);
            }
            else
            {
                query = query.Trim();
                for (var i = 0; i < itemLibraryEntries.Count; i++)
                {
                    var entry = itemLibraryEntries[i];
                    if (entry.Path?.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        entry.NodeType?.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                        itemLibraryFiltered.Add(entry);
                }
            }

            itemLibraryList.itemsSource = itemLibraryFiltered;
            itemLibraryList.Rebuild();

            RefreshBreadcrumbs();
        }

        private List<IGraphAsset> CollectSelectedSubgraphAssets()
        {
            var result = new List<IGraphAsset>(4);
            if (GraphView == null)
                return result;

            var set = new HashSet<IGraphAsset>();
            foreach (var item in GraphView.selection)
            {
                if (!(item is BaseNodeView nodeView))
                    continue;

                var model = nodeView.ViewModel?.Model;
                if (model == null)
                    continue;

                var modelType = model.GetType();
                var fields = modelType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (var i = 0; i < fields.Length; i++)
                {
                    var field = fields[i];
                    if (!typeof(UnityObject).IsAssignableFrom(field.FieldType))
                        continue;

                    var value = field.GetValue(model);
                    if (value is IGraphAsset graphAsset && set.Add(graphAsset))
                        result.Add(graphAsset);
                }
            }

            return result;
        }

        #endregion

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

        /// <summary> 从GraphOwner打开Graph </summary>
        public static BaseGraphWindow Open(IGraphOwner graphOwner)
        {
            var window = GetGraphWindow(graphOwner.Graph.ModelType);
            window.LoadFromGraphOwner(graphOwner);
            return window;
        }

        /// <summary> 从GraphAssetOwner打开Graph </summary>
        public static BaseGraphWindow Open(IGraphAssetOwner graphAssetOwner)
        {
            var window = GetGraphWindow(graphAssetOwner.Graph.ModelType);
            window.LoadFromGraphAssetOwner(graphAssetOwner);
            return window;
        }

        /// <summary> 从GraphAsset打开Graph </summary>
        public static BaseGraphWindow Open(IGraphAsset graphAsset)
        {
            var window = GetGraphWindow(graphAsset.GraphType);
            window.LoadFromGraphAsset(graphAsset);
            return window;
        }

        /// <summary> 打开Graph </summary>
        public static BaseGraphWindow Open(BaseGraphProcessor graph)
        {
            var window = GetGraphWindow(graph.ModelType);
            window.LoadFromGraphVM(graph);
            return window;
        }

        /// <summary> 打开Graph </summary>
        public static BaseGraphWindow Open(BaseGraph graph)
        {
            var window = GetGraphWindow(graph.GetType());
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
