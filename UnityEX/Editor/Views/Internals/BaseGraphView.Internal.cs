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
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    public partial class BaseGraphView : GraphView
    {
        #region Fields

        private BaseGraphProcessor viewModel;
        private GraphViewContext context;
        private IVisualElementScheduledItem initialization;
        private bool initialized;
        private readonly GraphMiniMapController miniMap;

        #endregion

        #region Properties

        public BaseGraphProcessor ViewModel => viewModel;

        public GraphViewContext Context => context;

        public IGraphAsset GraphAsset => Context.Editor.GraphAsset;

        public Dictionary<long, BaseNodeView> NodeViews { get; } = new Dictionary<long, BaseNodeView>();

        public Dictionary<long, StickyNoteView> NoteViews { get; } = new Dictionary<long, StickyNoteView>();

        public Dictionary<long, GroupView> GroupViews { get; } = new Dictionary<long, GroupView>();

        public Dictionary<BaseConnectionProcessor, BaseConnectionView> ConnectionViews { get; } = new Dictionary<BaseConnectionProcessor, BaseConnectionView>();

        public bool MiniMapActive { get => miniMap.Active; set => miniMap.Active = value; }

        #region 不建议使用自带复制粘贴功能，建议自己实现

        protected sealed override bool canCopySelection => false;
        protected sealed override bool canCutSelection => false;
        protected sealed override bool canDuplicateSelection => false;
        protected sealed override bool canPaste => false;

        #endregion

        #endregion

        public BaseGraphView()
        {
            styleSheets.Add(GraphProcessorEditorStyles.DefaultStyles.BaseGraphViewStyle);

            Insert(0, new GridBackground());

            this.AddManipulator(new ContentZoomer() { minScale = 0.05f, maxScale = 4f });
            this.AddManipulator(new ContentDragger());
            this.RegisterCallback<MouseDownEvent>(BeginShiftClick, TrickleDown.TrickleDown);
            this.RegisterCallback<MouseMoveEvent>(TrackShiftClick, TrickleDown.TrickleDown);
            this.RegisterCallback<MouseUpEvent>(EndShiftClick, TrickleDown.TrickleDown);
            this.RegisterCallback<MouseCaptureOutEvent>(_ => shiftClickNode = null);
            this.RegisterCallback<PointerCancelEvent>(_ => shiftClickNode = null);
            this.RegisterCallback<KeyDownEvent>(evt => { if (evt.keyCode == KeyCode.Escape) shiftClickNode = null; }, TrickleDown.TrickleDown);


            this.StretchToParentSize();

            // 拖拽过程中实时网格吸附，避免“松手后跳一下”
            this.RegisterCallback<MouseMoveEvent>(OnMouseMoveRealtimeSnap);
            this.RegisterCallback<MouseUpEvent>(OnMouseUpRealtimeSnap);
            this.RegisterCallback<MouseCaptureOutEvent>(OnMouseCaptureOutRealtimeSnap);
            miniMap = new GraphMiniMapController(this);
            layoutController = new GraphSelectionLayoutController(this);
            // 键盘事件不提供可靠的鼠标坐标，记录面板坐标以免重复应用画布缩放和平移。
            RegisterCallback<PointerMoveEvent>(evt => menuPointer = evt.position, TrickleDown.TrickleDown);
            RegisterCallback<PointerDownEvent>(evt => menuPointer = evt.position, TrickleDown.TrickleDown);
            RegisterCallback<PointerEnterEvent>(evt => { if (evt.target == this) menuPointer = evt.position; });
            RegisterCallback<PointerLeaveEvent>(evt => { if (evt.target == this) menuPointer = null; });
            RegisterCallback<DetachFromPanelEvent>(_ => menuPointer = null);
            this.RegisterCallback<ClickEvent>(OnCanvasClick);
        }


        private void OnCanvasClick(ClickEvent evt)
        {
            if (!Context.Editor.CanCreateNode || evt.button != 0 || evt.clickCount != 2 || evt.target != this && evt.target != contentViewContainer)
                return;

            OpenNodeMenuAt(evt.position);
            evt.StopPropagation();
        }

        private Rect SnapRectPosition(Rect rect)
        {
            var pos = rect.position.ToInternalVector2Int();
            var snapped = GraphSelectionLayoutController.SnapPosition(pos);
            if (snapped == pos)
                return rect;

            rect.position = snapped.ToVector2();
            return rect;
        }

        private void ApplyRealtimeSnapForSelection()
        {
            if (!GraphProcessorEditorSettings.GridSnapActive.Value)
                return;

            foreach (var selectable in selection)
            {
                switch (selectable)
                {
                    case BaseNodeView nodeView when nodeView.Movable:
                    {
                        var rect = nodeView.GetPosition();
                        var snapped = SnapRectPosition(rect);
                        if (snapped.position != rect.position)
                            nodeView.SetPosition(snapped);
                        break;
                    }
                    case GroupView groupView:
                    {
                        var rect = groupView.GetPosition();
                        var snapped = SnapRectPosition(rect);
                        if (snapped.position != rect.position)
                            groupView.SetPosition(snapped);
                        break;
                    }
                    case StickyNoteView stickyNoteView:
                    {
                        var rect = stickyNoteView.GetPosition();
                        var snapped = SnapRectPosition(rect);
                        if (snapped.position != rect.position)
                            stickyNoteView.SetPosition(snapped);
                        break;
                    }
                }
            }
        }

        #region Initialize

        public void SetUp(BaseGraphProcessor graph, GraphViewContext context)
        {
            this.viewModel = graph;
            this.context = context;
        }

        public void Init()
        {
            if (!Context.Session.IsReadOnly) this.AddManipulator(new SelectionDragger());
            else RegisterCallback<ContextualMenuPopulateEvent>(e => e.StopImmediatePropagation(), TrickleDown.TrickleDown);
            this.AddManipulator(new RectangleSelector());
            initialized = true;
            var stages = InitCoroutine();
            // 独立创建的未挂载视图没有面板调度器，立即完成装配。
            if (Context.Editor.panel == null) { while (stages.MoveNext()) { } }
            else
            {
                void Step()
                {
                    if (initialized && stages.MoveNext()) initialization = schedule.Execute(Step);
                }
                Step();
            }

            IEnumerator InitCoroutine()
            {
                UpdateInspector();

                var pan = ViewModel.Pan.ToVector2();
                float zoom = ViewModel.Zoom;
                var key = ViewportKey();
                if (key != null)
                {
                    var saved = UnityEditor.SessionState.GetVector3(key, new Vector3(pan.x, pan.y, zoom));
                    pan = new Vector2(saved.x, saved.y);
                    zoom = saved.z;
                }
                viewTransform.position = pan;
                viewTransform.scale = new Vector3(zoom, zoom, 1);

                if (Context.Editor.CanCreateNode) nodeCreationRequest = NodeCreationRequest;
                graphViewChanged = OnGraphViewChangedCallback;
                viewTransformChanged = OnViewTransformChanged;

                // 各阶段共用一个协程，关闭文档时一并停止分批创建的视图。
                foreach (var stage in new[] { GenerateNodeViews(), GenerateConnectionViews(), GenerateGroupViews(), GenerateNoteViews() })
                    while (stage.MoveNext()) yield return stage.Current;

                ViewModel.PropertyChanged += OnViewModelChanged;

                ViewModel.GraphEvents.Subscribe<AddNodeEventArgs>(OnNodeAdded);
                ViewModel.GraphEvents.Subscribe<RemoveNodeEventArgs>(OnNodeRemoved);

                ViewModel.GraphEvents.Subscribe<AddConnectionEventArgs>(OnConnected);
                ViewModel.GraphEvents.Subscribe<RemoveConnectionEventArgs>(OnDisconnected);

                ViewModel.GraphEvents.Subscribe<AddGroupEventArgs>(OnGroupAdded);
                ViewModel.GraphEvents.Subscribe<RemoveGroupEventArgs>(OnGroupRemoved);
                ViewModel.GraphEvents.Subscribe<AddNodesToGroupEventArgs>(OnGroupAddNodes);
                ViewModel.GraphEvents.Subscribe<RemoveNodesFromGroupEventArgs>(OnGroupRemoveNodes);

                ViewModel.GraphEvents.Subscribe<AddNoteEventArgs>(OnNoteAdded);
                ViewModel.GraphEvents.Subscribe<RemoveNoteEventArgs>(OnNoteRemoved);

                // 视口外的内容由 GraphView 裁剪，保留节点完整布局以便首次显示和缩放定位。
                OnCreated();
                schedule.Execute(() => Context.Editor.BlueprintReady(this));
            }
        }

        internal void Uninit()
        {
            if (!initialized) return;
            initialized = false;
            initialization?.Pause();
            initialization = null;
            ClearPortCompatibilityPreview();
            if (menuProvider != null)
                UnityEngine.Object.DestroyImmediate(menuProvider);
            menuProvider = null;
            nodeCreationRequest = null;
            graphViewChanged -= OnGraphViewChangedCallback;
            viewTransformChanged -= OnViewTransformChanged;
            this.Query<GraphElement>().ForEach(element =>
            {
                if (element is IGraphElementView bindableView)
                {
                    bindableView.UnInit();
                }
            });

            ViewModel.PropertyChanged -= OnViewModelChanged;
            ViewModel.GraphEvents.Unsubscribe<AddNodeEventArgs>(OnNodeAdded);
            ViewModel.GraphEvents.Unsubscribe<RemoveNodeEventArgs>(OnNodeRemoved);

            ViewModel.GraphEvents.Unsubscribe<AddConnectionEventArgs>(OnConnected);
            ViewModel.GraphEvents.Unsubscribe<RemoveConnectionEventArgs>(OnDisconnected);

            ViewModel.GraphEvents.Unsubscribe<AddGroupEventArgs>(OnGroupAdded);
            ViewModel.GraphEvents.Unsubscribe<RemoveGroupEventArgs>(OnGroupRemoved);
            ViewModel.GraphEvents.Unsubscribe<AddNodesToGroupEventArgs>(OnGroupAddNodes);
            ViewModel.GraphEvents.Unsubscribe<RemoveNodesFromGroupEventArgs>(OnGroupRemoveNodes);

            ViewModel.GraphEvents.Unsubscribe<AddNoteEventArgs>(OnNoteAdded);
            ViewModel.GraphEvents.Unsubscribe<RemoveNoteEventArgs>(OnNoteRemoved);

            OnDestroyed();
        }

        /// <summary> 生成所有NodeView </summary>
        private IEnumerator GenerateNodeViews()
        {
            for (int index = 0; index < ViewModel.Model.nodes.Count; index++)
            {
                var node = ViewModel.Model.nodes[index];
                if (node == null || !ViewModel.Nodes.TryGetValue(node.id, out var nodeProcessor) || nodeProcessor.Index != index) continue;
                AddNodeView(nodeProcessor);
                if (index > 0 && index % 10 == 0)
                    yield return null;
            }
        }

        /// <summary> 连接节点 </summary>
        private IEnumerator GenerateConnectionViews()
        {
            foreach (var edge in ViewModel.QuarantinedConnections)
                ConnectView(NodeViews[edge.FromNodeID], NodeViews[edge.ToNodeID], edge);
            for (var index = 0; index < ViewModel.Connections.Count; index++)
            {
                var connection = ViewModel.Connections[index];
                if (connection == null) continue;
                if (!NodeViews.TryGetValue(connection.FromNodeID, out var fromNodeView)) throw new InvalidOperationException($"找不到From节点View: {connection.FromNodeID}");
                if (!NodeViews.TryGetValue(connection.ToNodeID, out var toNodeView)) throw new InvalidOperationException($"找不到To节点View: {connection.ToNodeID}");
                ConnectView(fromNodeView, toNodeView, connection);
                if (index > 0 && index % 10 == 0)
                    yield return null;
            }
        }

        /// <summary> 生成所有GroupView </summary>
        private IEnumerator GenerateGroupViews()
        {
            int step = 0;

            foreach (var group in ViewModel.Groups.GroupMap.Values)
            {
                if (group == null) continue;
                AddGroupView(group);
                step++;
                if (step % 10 == 0)
                    yield return null;
            }
        }

        private IEnumerator GenerateNoteViews()
        {
            int index = 0;
            foreach (var noteProcessor in ViewModel.Notes.Values)
            {
                AddNoteView(noteProcessor);
                index++;
                if (index > 0 && index % 10 == 0)
                    yield return null;
            }
        }

        #endregion

        #region API

        public BaseNodeView GetNodeView(long id)
        {
            return NodeViews.GetValueOrDefault(id);
        }

        public GroupView GetGroupView(long id)
        {
            return GroupViews.GetValueOrDefault(id);
        }

        public BaseNodeView AddNodeView(BaseNodeProcessor nodeProcessor)
        {
            var nodeView = NewNodeView(nodeProcessor);
            nodeView.layer = 4;
            this.AddElement(nodeView);
            this.NodeViews[nodeProcessor.ID] = nodeView;
            nodeView.AddToClassList(nodeProcessor.ModelType.Name);
            nodeView.SetUp(nodeProcessor, this);
            nodeView.Init();
            if (Context.Session.IsReadOnly)
            {
                nodeView.capabilities = Capabilities.Selectable;
                foreach (var port in nodeView.PortViews.Values) port.SetEnabled(false);
                foreach (var child in nodeView.hierarchy.Children()) GraphNodePreview.MakeReadOnly(child);
                nodeView.Query<Button>().ForEach(button => button.SetEnabled(false));
            }
            return nodeView;
        }

        public void RemoveNodeView(BaseNodeView nodeView)
        {
            nodeView.UnInit();
            this.RemoveElement(nodeView);
            this.NodeViews.Remove(nodeView.ViewModel.ID);
        }

        public GroupView AddGroupView(GroupProcessor group)
        {
            var groupView = NewGroupView(group);
            groupView.layer = 1;
            this.AddElement(groupView);
            this.GroupViews[group.ID] = groupView;
            groupView.SetUp(group, this);
            groupView.Init();
            if (Context.Session.IsReadOnly) LockDecoration(groupView);
            return groupView;
        }

        public void RemoveGroupView(GroupView groupView)
        {
            groupView.UnInit();
            // 避免 LINQ ToArray() GC 分配，直接转换为列表
            var contained = new List<GraphElement>(groupView.containedElements);
            groupView.RemoveElementsWithoutNotification(contained);
            this.RemoveElement(groupView);
            this.GroupViews.Remove(groupView.ViewModel.ID);
        }

        public BaseConnectionView ConnectView(BaseNodeView from, BaseNodeView to, BaseConnectionProcessor connection)
        {
            var connectionView = connection.IsQuarantined ? new BaseConnectionView() : NewConnectionView(connection);
            connectionView.layer = 3;
            connectionView.SetUp(connection, this);
            if (connection.IsQuarantined)
            {
                connectionView.AddToClassList("gp-quarantined");
                connectionView.capabilities = 0;
                connectionView.pickingMode = PickingMode.Ignore;
                connectionView.edgeControl.pickingMode = PickingMode.Ignore;
                connectionView.tooltip = "端口缺失或类型不匹配，请右键端口修复";
            }
            else connectionView.Init();
            connectionView.userData = connection;
            connectionView.output = from.PortViews[connection.FromPortName];
            connectionView.input = to.PortViews[connection.ToPortName];
            if (!connection.IsQuarantined)
            {
                from.PortViews[connection.FromPortName].Connect(connectionView);
                to.PortViews[connection.ToPortName].Connect(connectionView);
            }
            if (Context.Session.IsReadOnly) connectionView.capabilities = Capabilities.Selectable;
            AddElement(connectionView);
            ConnectionViews[connection] = connectionView;
            return connectionView;
        }

        public void DisconnectView(BaseConnectionView connectionView)
        {
            BasePortView inputPortView = connectionView.input as BasePortView;
            BaseNodeView inputNodeView = inputPortView.node as BaseNodeView;
            if (!connectionView.ViewModel.IsQuarantined) inputPortView.Disconnect(connectionView);

            BasePortView outputPortView = connectionView.output as BasePortView;
            BaseNodeView outputNodeView = outputPortView.node as BaseNodeView;
            if (!connectionView.ViewModel.IsQuarantined) outputPortView.Disconnect(connectionView);

            inputNodeView.RefreshPorts();
            outputNodeView.RefreshPorts();

            if (!connectionView.ViewModel.IsQuarantined) connectionView.UnInit();
            RemoveElement(connectionView);
            ConnectionViews.Remove(connectionView.ViewModel);
        }


        private static void LockDecoration(GraphElement element)
        {
            element.capabilities = Capabilities.Selectable;
            foreach (var child in element.hierarchy.Children()) GraphNodePreview.MakeReadOnly(child);
        }

        private void AddNoteView(StickyNoteProcessor note)
        {
            var noteView = new StickyNoteView();
            noteView.layer = 2;
            noteView.SetUp(note, this);
            noteView.Init();
            if (Context.Session.IsReadOnly) LockDecoration(noteView);
            NoteViews[note.ID] = noteView;
            AddElement(noteView);
        }

        private void RemoveNoteView(StickyNoteProcessor note)
        {
            var noteView = NoteViews[note.ID];
            noteView.UnInit();
            RemoveElement(noteView);
            NoteViews.Remove(noteView.ViewModel.ID);
        }

        /// <summary> 获取鼠标在GraphView中的坐标，如果鼠标不在GraphView内，则返回当前GraphView显示的中心点 </summary>
        public Vector2 GetMousePosition()
        {
            if (Event.current != null && worldBound.Contains(Event.current.mousePosition))
                return contentViewContainer.WorldToLocal(Event.current.mousePosition);
            return contentViewContainer.WorldToLocal(worldBound.center);
        }

        public sealed override void AddToSelection(ISelectable selectable)
        {
            base.AddToSelection(selectable);
            UpdateInspector();
        }

        public void AddToSelection(IEnumerable<ISelectable> selectables)
        {
            foreach (var selectable in selectables)
            {
                base.AddToSelection(selectable);
            }

            UpdateInspector();
        }

        public sealed override void RemoveFromSelection(ISelectable selectable)
        {
            base.RemoveFromSelection(selectable);
            UpdateInspector();
        }

        public void RemoveFromSelection(IEnumerable<ISelectable> selectables)
        {
            foreach (var selectable in selectables)
            {
                base.RemoveFromSelection(selectable);
            }

            UpdateInspector();
        }

        public sealed override void ClearSelection()
        {
            base.ClearSelection();
            UpdateInspector();
        }

        // 标记Dirty
        public void SetDirty()
        {
            this.Context?.Dirty();
        }

        #endregion

        #region Callbacks

        private void OnViewModelChanged(object sender, PropertyChangedEventArgs e)
        {
            var graph = sender as BaseGraphProcessor;
            switch (e.PropertyName)
            {
                case nameof(Graph.pan):
                {
                    viewTransform.position = graph.Pan.ToVector2();
                    break;
                }
                case nameof(Graph.zoom):
                {
                    viewTransform.scale = new Vector3(graph.Zoom, graph.Zoom, 1);
                    break;
                }
            }
        }

        private void OnNodeAdded(AddNodeEventArgs args)
        {
            AddNodeView(args.Node);
            SetDirty();
        }

        private void OnNodeRemoved(RemoveNodeEventArgs args)
        {
            RemoveNodeView(NodeViews[args.Node.ID]);
            SetDirty();
        }

        private void OnNoteAdded(AddNoteEventArgs args)
        {
            AddNoteView(args.Note);
            SetDirty();
        }

        private void OnNoteRemoved(RemoveNoteEventArgs args)
        {
            RemoveNoteView(args.Note);
            SetDirty();
        }

        private void OnGroupAdded(AddGroupEventArgs args)
        {
            AddGroupView(args.Group);
            SetDirty();
        }

        private void OnGroupRemoved(RemoveGroupEventArgs args)
        {
            RemoveGroupView(GroupViews[args.Group.ID]);
            SetDirty();
        }

        private void OnGroupAddNodes(AddNodesToGroupEventArgs args)
        {
            var groupView = GetGroupView(args.Group.ID);
            if (groupView == null) return;
            groupView.OnNodesAdded(args.Node);
        }

        private void OnGroupRemoveNodes(RemoveNodesFromGroupEventArgs args)
        {
            var groupView = GetGroupView(args.Group.ID);
            if (groupView == null) return;
            groupView.OnNodesRemoved(args.Node);
        }

        private void OnConnected(AddConnectionEventArgs args)
        {
            var from = NodeViews[args.Connection.FromNodeID];
            var to = NodeViews[args.Connection.ToNodeID];
            ConnectView(from, to, args.Connection);
            SetDirty();
        }

        private void OnDisconnected(RemoveConnectionEventArgs args)
        {
            // 直接通过字典 O(1) 查找，避免全量遍历 edges
            if (ConnectionViews.TryGetValue(args.Connection, out var connectionView))
            {
                DisconnectView(connectionView);
            }
            SetDirty();
        }

        private NodeMenuWindow menuProvider;

        private NodeMenuWindow PrepareMenu(string title)
        {
            if (menuProvider == null)
            {
                menuProvider = ScriptableObject.CreateInstance<NodeMenuWindow>();
                menuProvider.hideFlags = HideFlags.HideAndDontSave;
            }
            menuProvider.Initialize(title, this);
            BuildNodeMenu(menuProvider);
            return menuProvider;
        }

        private Vector2? menuPointer;

        public void OpenNodeMenu()
        {
            var point = menuPointer;
            OpenNodeMenuAt(point.HasValue && worldBound.Contains(point.Value) ? point.Value : worldBound.center);
        }

        private void OpenNodeMenuAt(Vector2 panelPosition)
        {
            if (!Context.Editor.CanCreateNode) return;
            if (Context.Editor.IsProjection) Context.Editor.CreateProjectionNode();
            else Context.Editor.OpenLibrarySearch(panelPosition);
        }

        private void NodeCreationRequest(NodeCreationContext c)
        {
            var window = Context.Editor;
            OpenNodeMenuAt(UnityEngine.GUIUtility.ScreenToGUIPoint(c.screenMousePosition));
        }

        /// <summary> GraphView发生改变时调用 </summary>
        private GraphViewChange OnGraphViewChangedCallback(GraphViewChange changes)
        {
            if (Context.Session.IsReadOnly)
            {
                changes.elementsToRemove?.Clear();
                changes.edgesToCreate?.Clear();
                changes.movedElements?.Clear();
                return changes;
            }
            if (changes.movedElements != null)
            {
                // 当节点移动之后，与之连接的接口重新排序
                var newPos = new Dictionary<IGraphElementProcessor_Scope, Rect>();
                var portsHashset = new HashSet<PortProcessor>();

                changes.movedElements.RemoveAll(element =>
                {
                    switch (element)
                    {
                        case StickyNoteView stickyNoteView:
                        {
                            newPos[stickyNoteView.ViewModel] = SnapRectPosition(stickyNoteView.GetPosition());
                            return true;
                        }
                        case BaseNodeView nodeView:
                        {
                            if (nodeView.Movable)
                            {
                                newPos[nodeView.ViewModel] = SnapRectPosition(nodeView.GetPosition());
                                // 记录需要重新排序的接口
                                foreach (var port in nodeView.ViewModel.Ports.Values)
                                {
                                    foreach (var connection in port.Connections)
                                    {
                                        if (port.Direction.IsInput())
                                            portsHashset.Add(connection.FromNode.Ports[connection.FromPortName]);
                                        else
                                            portsHashset.Add(connection.ToNode.Ports[connection.ToPortName]);
                                    }
                                }
                            }

                            return true;
                        }
                        case GroupView groupView:
                        {
                            newPos[groupView.ViewModel] = SnapRectPosition(groupView.GetPosition());
                            foreach (var nodeId in groupView.ViewModel.Nodes)
                            {
                                var node = ViewModel.Nodes[nodeId];
                                var nodeView = NodeViews[nodeId];
                                if (nodeView.Movable)
                                {
                                    newPos[node] = SnapRectPosition(nodeView.GetPosition());
                                }
                            }

                            return true;
                        }
                    }

                    return false;
                });

                if (newPos.Count > 0)
                {
                    // 排序
                    foreach (var port in portsHashset)
                    {
                        port.Trim();
                    }

                    this.Context.Do(new MoveElementsCommand(newPos));
                }
            }

            if (changes.elementsToRemove != null)
            {
                // 避免 LINQ Where/Select/ToArray 产生 GC，改用预分配 List
                var graphElementsList = new List<IGraphElementProcessor>(changes.elementsToRemove.Count);
                foreach (var item in changes.elementsToRemove)
                {
                    if (item is IGraphElementView gev)
                        graphElementsList.Add(gev.V);
                }
                changes.elementsToRemove.RemoveAll(item => item is IGraphElementView);
                if (graphElementsList.Count > 0)
                    this.Context.Do(new RemoveElementsCommand(ViewModel, graphElementsList.ToArray()));
            }

            UpdateInspector();
            return changes;
        }

        // 视口属于本机编辑会话，公共资产仅提供初始值。
        private string ViewportKey()
        {
            var asset = Context?.Editor?.UnityGraphAsset;
            if (!asset || !UnityEditor.AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string guid, out long localId)) return null;
            return "Atom.Graph.View." + guid + "." + localId;
        }

        private void OnViewTransformChanged(GraphView view)
        {
            var key = ViewportKey();
            var pan = viewTransform.position;
            if (key != null) UnityEditor.SessionState.SetVector3(key, new Vector3(pan.x, pan.y, viewTransform.scale.x));
        }

        private void OnMouseMoveRealtimeSnap(MouseMoveEvent evt)
        {
            if ((evt.pressedButtons & 1) == 0)
                return;

            if (!Context.Session.IsReadOnly) ApplyRealtimeSnapForSelection();
        }

        private void OnMouseUpRealtimeSnap(MouseUpEvent evt)
        {
            if (evt.button != 0)
                return;

            ApplyRealtimeSnapForSelection();
        }

        private void OnMouseCaptureOutRealtimeSnap(MouseCaptureOutEvent evt)
        {
            ApplyRealtimeSnapForSelection();
        }

        #endregion
    }
}
#endif
