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
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;
using NodeView = UnityEditor.Experimental.GraphView.Node;

namespace Atom.GraphProcessor.Editors
{
    public abstract partial class BaseNodeView : NodeView, IGraphElementView<BaseNodeProcessor>
    {
        #region 字段

        public readonly Label nodeLabel;
        public readonly Image nodeIcon;
        public readonly VisualElement controls;
        public readonly VisualElement nodeBorder;
        public readonly VisualElement topPortContainer;
        public readonly VisualElement bottomPortContainer;
        public readonly VisualElement horizontalDivider;
        public readonly VisualElement verticalDivider;

        private List<IconBadge> badges = new List<IconBadge>();
        private Dictionary<string, BasePortView> portViews = new Dictionary<string, BasePortView>();
        private VisualElement flowLine;
        private BasePortView offsetDataPort;
        // Shift+Click BFS 遍历复用集合，避免每次 new 造成 GC 压力
        private readonly HashSet<BaseNodeView> m_BfsVisited = new HashSet<BaseNodeView>();
        private readonly Queue<BaseNodeView> m_BfsQueue = new Queue<BaseNodeView>();

        #endregion

        #region 属性

        public bool Selectable
        {
            get => (capabilities & Capabilities.Selectable) == Capabilities.Selectable;
            set => capabilities = value ? (capabilities | Capabilities.Selectable) : (capabilities & ~Capabilities.Selectable);
        }

        public bool Deletable
        {
            get => (capabilities & Capabilities.Deletable) == Capabilities.Deletable;
            set => capabilities = value ? (capabilities | Capabilities.Deletable) : (capabilities & ~Capabilities.Deletable);
        }

        public bool Movable
        {
            get => (capabilities & Capabilities.Movable) == Capabilities.Movable;
            set => capabilities = value ? (capabilities | Capabilities.Movable) : (capabilities & ~Capabilities.Movable);
        }

        public Label NodeLabel => nodeLabel;

        public Image NodeIcon => nodeIcon;

        public BaseGraphView Owner { get; private set; }
        public BaseNodeProcessor ViewModel { get; protected set; }

        public IGraphElementProcessor V => ViewModel;

        public IReadOnlyDictionary<string, BasePortView> PortViews => portViews;

        #endregion

        public BaseNodeView()
        {
            styleSheets.Add(GraphProcessorEditorStyles.DefaultStyles.BaseNodeViewStyle);

            // 默认 GraphView 的中间容器会裁剪边框以外的半个端口。
            mainContainer.style.overflow = Overflow.Visible;
            var contents = mainContainer.Q("contents");

            nodeBorder = this.Q(name: "node-border");
            nodeLabel = titleContainer.Q<Label>("title-label");
            horizontalDivider = this.Q(name: "divider", className: "horizontal");
            verticalDivider = topContainer.Q(name: "divider", className: "vertical");

            nodeIcon = new Image() { name = "title-icon" };
            titleContainer.Insert(0, nodeIcon);

            controls = new BaseVisualElement() { name = "controls" };
            contents.Add(controls);

            topPortContainer = new VisualElement { name = "top-input" };
            nodeBorder.Insert(0, topPortContainer);

            bottomPortContainer = new VisualElement { name = "bottom-input" };
            nodeBorder.Add(bottomPortContainer);

            controls.RegisterCallback<BaseVisualElement.ChildChangedEvent>(OnChildChanged);
        }

        #region Initialize

        public void SetUp(BaseNodeProcessor node, BaseGraphView graphView)
        {
            Owner = graphView;
            ViewModel = node;
        }
        
        public void Init()
        {
            base.SetPosition(new Rect(ViewModel.Position.ToVector2(), GetPosition().size));
            if (ViewModel.IsReadOnly) Movable = Deletable = false;
            BuildVisuals(false);
            ViewModel.PropertyChanged += OnViewModelChanged;
            ViewModel.onPortAdded += OnPortAdded;
            ViewModel.onPortRemoved += OnPortRemoved;
            DoInit();
        }

        // 目录样本只复用节点外观，不执行业务视图初始化，也不订阅图的变更。
        internal void BuildPreview(BaseNodeProcessor sample, BaseGraphView graph)
        {
            SetUp(sample, graph);
            BuildVisuals(true);
        }

        private void BuildVisuals(bool preview)
        {
            this.title = ViewModel.Title;
            this.tooltip = ViewModel.Tooltip;

            AddToClassList("gp-node");
            RefreshTitleColor();
            InstallBlueprintHeader();
            RefreshPortWarning();
            BlueprintCurve.AddTo(controls, ViewModel, Owner.Context, preview);
            if (ViewModel is SubGraphProcessor call)
            {
                if (!preview) titleContainer.RegisterCallback<PointerDownEvent>(evt =>
                {
                    if (evt.button != 0 || evt.clickCount != 2 || !call.Call.Asset || !(call.Call.Asset is ISubGraphAsset asset)) return;
                    evt.StopImmediatePropagation();
                    Owner.Context.graphWindow.OpenSubgraph(asset);
                }, TrickleDown.TrickleDown);
            }
            if (ViewModel.Definition != null)
                foreach (var template in ViewModel.Definition.Ports.Where(t => t.Repeatable))
                {
                    var add = new Button(preview ? null : () => Owner.Context.Do(new GraphEditCommand(Owner.ViewModel,
                        new[] { GraphEdit.AddDynamicPort(ViewModel, template.Id) })))
                    { name = "AddDynamicPort-" + template.Id, text = "＋ 添加" + template.Label + (template.Direction.IsInput() ? "输入" : "输出") };
                    add.AddToClassList("gp-dynamic-port-add");
                    nodeBorder.Add(add);
                }

            foreach (var port in ViewModel.InPorts)
            {
                AddPortView(port);
            }

            foreach (var port in ViewModel.OutPorts)
            {
                AddPortView(port);
            }

            foreach (var portView in portViews.Values)
            {
                portView.Init(preview);
            }

            RefreshPorts();
            RefreshPortContainer();
            RefreshControls();
            RefreshContentsHorizontalDivider();
        }

        public void UnInit()
        {
            foreach (var portView in portViews.Values)
            {
                portView.UnInit();
            }
            
            ViewModel.PropertyChanged -= OnViewModelChanged;
            ViewModel.onPortAdded -= OnPortAdded;
            ViewModel.onPortRemoved -= OnPortRemoved;
            this.DoUnInit();
        }

        #endregion

        #region Callbacks

        private void OnChildChanged(BaseVisualElement.ChildChangedEvent evt)
        {
            RefreshControls();
            RefreshContentsHorizontalDivider();
        }

        internal void SelectDownstream()
        {
            m_BfsVisited.Clear();
            m_BfsQueue.Clear();
            m_BfsQueue.Enqueue(this);
            while (m_BfsQueue.Count > 0)
            {
                var n = m_BfsQueue.Dequeue();
                if (!m_BfsVisited.Add(n))
                    continue;

                foreach (var p in n.ViewModel.OutPorts)
                {
                    foreach (var c in p.Connections)
                    {
                        if (Owner.NodeViews.TryGetValue(c.ToNodeID, out var nv))
                            m_BfsQueue.Enqueue(nv);
                    }
                }
            }

            // 直接遍历过滤，不用 LINQ
            var selectables = new List<BaseNodeView>(m_BfsVisited.Count);
            foreach (var n in m_BfsVisited)
            {
                if (n.Selectable)
                    selectables.Add(n);
            }
            Owner.AddToSelection(selectables);
        }

        private void OnPortAdded(PortProcessor port)
        {
            AddPortView(port);
            portViews[port.Name].Init();
            RefreshPortWarning();
            RefreshPorts();
            RefreshContentsHorizontalDivider();
            RefreshPortContainer();
        }

        private void OnPortRemoved(PortProcessor port)
        {
            RemovePortView(port);
            RefreshPortWarning();
            RefreshPorts();
            RefreshContentsHorizontalDivider();
            RefreshPortContainer();
        }

        private void RefreshTitleColor()
        {
            var color = ViewModel.TitleColor.ToColor();
            if (color.a == 0) color = new Color(.24f, .50f, .78f);
            titleContainer.style.backgroundColor = ViewModel.Header != null ? color : Color.Lerp(new Color(.09f, .12f, .16f), color, .52f);
            nodeLabel.style.color = Color.white;
        }

        private void InstallBlueprintHeader()
        {
            var shade = new VisualElement { pickingMode = PickingMode.Ignore };
            shade.StretchToParentSize();
            shade.generateVisualContent += ctx =>
            {
                var rect = shade.contentRect;
                if (rect.width <= 0 || rect.height <= 0) return;
                var mesh = ctx.Allocate(4, 6);
                var light = new Color32(255, 255, 255, 10);
                var dark = new Color32(10, 16, 26, 115);
                if (ViewModel.Header != null)
                {
                    light = new Color32(22, 25, 34, 115);
                    dark = new Color32(24, 29, 38, 204);
                }
                void Corner(float x, float y, Color32 tint) => mesh.SetNextVertex(new Vertex
                    { position = new Vector3(x, y, Vertex.nearZ), tint = tint });
                Corner(0, 0, light);
                Corner(rect.width, 0, dark);
                Corner(rect.width, rect.height, dark);
                Corner(0, rect.height, light);
                mesh.SetNextIndex(0); mesh.SetNextIndex(1); mesh.SetNextIndex(2);
                mesh.SetNextIndex(2); mesh.SetNextIndex(3); mesh.SetNextIndex(0);
            };
            titleContainer.Insert(0, shade);
            if (ViewModel.Header is IBlueprintHeader header)
            {
                var badge = new Label(header.Category) { pickingMode = PickingMode.Ignore };
                badge.AddToClassList("gp-category");
                titleContainer.Insert(titleContainer.IndexOf(nodeLabel) + 1, badge);
                BlueprintArt.Icon(nodeIcon, header.IconName, 19, "#dce9ff");
                AddToClassList("bp-card");
                foreach (var layer in new[] { "bp-shadow", "bp-halo", "bp-outline" })
                {
                    var rim = new VisualElement { pickingMode = PickingMode.Ignore };
                    rim.AddToClassList(layer);
                    nodeBorder.parent.Insert(nodeBorder.parent.IndexOf(nodeBorder), rim);
                }
                var body = new VisualElement { pickingMode = PickingMode.Ignore };
                body.AddToClassList("bp-body");
                body.generateVisualContent += ctx =>
                {
                    var size = body.contentRect.size;
                    if (size.x <= 0 || size.y <= 0) return;
                    var mesh = ctx.Allocate(4, 6);
                    void VertexAt(float x, float y, Color32 color) => mesh.SetNextVertex(new Vertex
                        { position = new Vector3(x, y, Vertex.nearZ), tint = color });
                    VertexAt(0, 0, new Color32(50, 55, 63, 255));
                    VertexAt(size.x, 0, new Color32(43, 47, 54, 255));
                    VertexAt(size.x, size.y, new Color32(37, 41, 47, 255));
                    VertexAt(0, size.y, new Color32(44, 49, 56, 255));
                    mesh.SetNextIndex(0); mesh.SetNextIndex(1); mesh.SetNextIndex(2);
                    mesh.SetNextIndex(2); mesh.SetNextIndex(3); mesh.SetNextIndex(0);
                };
                mainContainer.Q("contents").Insert(0, body);
                nodeIcon.style.display = DisplayStyle.Flex;
            }
        }

        private void OnViewModelChanged(object sender, PropertyChangedEventArgs e)
        {
            var node = sender as BaseNodeProcessor;
            switch (e.PropertyName)
            {
                case nameof(GraphNode.position):
                {
                    base.SetPosition(new Rect(node.Position.ToVector2(), GetPosition().size));
                    Owner.SetDirty();
                    break;
                }
                case ConstValues.NODE_TITLE_NAME:
                {
                    base.title = node.Title;
                    break;
                }
                case ConstValues.NODE_TITLE_COLOR_NAME:
                {
                    RefreshTitleColor();
                    break;
                }
                case ConstValues.NODE_TOOLTIP_NAME:
                {
                    this.tooltip = node.Tooltip;
                    break;
                }
            }
        }

        #endregion
        
        protected void PortChanged()
        {
            RefreshPortWarning();
            RefreshPorts();
            RefreshPortContainer();
            RefreshControls();
            RefreshContentsHorizontalDivider();
        }

        private void RefreshPortWarning()
        {
            var badge = titleContainer.Q<Label>("PortWarning");
            int count = ViewModel.Ports.Values.Count(p => p.IsPlaceholder);
            if (count == 0) { badge?.RemoveFromHierarchy(); return; }
            if (badge == null)
            {
                badge = new Label { name = "PortWarning", tooltip = "存在无法绑定的端口" };
                badge.style.color = BlueprintArt.ColorOf("#ff827a");
                titleContainer.Add(badge);
            }
            badge.text = "⚠ " + count;
        }

        private void AddPortView(PortProcessor port)
        {
            var portView = NewPortView(port);
            // 端口名称是资产里的连接标识。布局只看方向和用途，不再把特定名称送到标题栏。
            var container = port.Direction switch
            {
                BasePort.Direction.Left => inputContainer,
                BasePort.Direction.Right => outputContainer,
                BasePort.Direction.Top => topPortContainer,
                BasePort.Direction.Bottom => bottomPortContainer,
                _ => throw new System.ArgumentOutOfRangeException(nameof(port))
            };
            // 执行端口优先，同类端口按处理器顺序恢复，包括撤销时重新插入的孤立端口。
            var ordered = port.Direction.IsInput() ? ViewModel.InPorts : ViewModel.OutPorts;
            var next = container.Children().OfType<BasePortView>().FirstOrDefault(existing =>
                existing.ViewModel.IsExecution != port.IsExecution && port.IsExecution);
            if (ordered.Count > 0 && ordered[ordered.Count - 1] != port)
            {
                for (int i = ordered.Count - 1; i >= 0 && ordered[i] != port; i--)
                    if (ordered[i].Direction == port.Direction && ordered[i].IsExecution == port.IsExecution &&
                        portViews.TryGetValue(ordered[i].Name, out var following)) next = following;
            }
            if (next == null) container.Add(portView);
            else container.Insert(container.IndexOf(next), portView);
            portView.SetUp(port, Owner);
            if (port.IsExecution && (container == inputContainer || container == outputContainer))
                portView.RegisterCallback<GeometryChangedEvent>(OnExecutionGeometryChanged);
            portViews[port.Name] = portView;
        }

        private void RemovePortView(PortProcessor port)
        {
            portViews[port.Name].UnregisterCallback<GeometryChangedEvent>(OnExecutionGeometryChanged);
            portViews[port.Name].UnInit();
            portViews[port.Name].RemoveFromHierarchy();
            portViews.Remove(port.Name);
        }

        private void RefreshContentsHorizontalDivider()
        {
            // Bug 修复：原来直接用 CheckDrawControls() 判断，但 CheckDrawControls 可能被子类重写
            // 导致 controls 实际隐藏（hidden class 存在）时分割线仍然显示；
            // 改为检查 controls 是否真正可见（通过 CheckDrawControls 且不带 hidden class）
            var controlsVisible = CheckDrawControls() && !controls.ClassListContains("hidden");
            if (inputContainer.childCount > 0 || outputContainer.childCount > 0 || controlsVisible)
                horizontalDivider.RemoveFromClassList("hidden");
            else
                horizontalDivider.AddToClassList("hidden");

            if (inputContainer.childCount > 0 || outputContainer.childCount > 0)
                verticalDivider.RemoveFromClassList("hidden");
            else
                verticalDivider.AddToClassList("hidden");
        }

        private void OnExecutionGeometryChanged(GeometryChangedEvent evt)
        {
            if (evt.oldRect.yMax != evt.newRect.yMax) RefreshPortRows();
        }

        // 保留 GraphView 的原生端口父级，只给较短列的首个数据口补齐执行区高度。
        internal void RefreshPortRows()
        {
            var left = Measure(inputContainer);
            var right = Measure(outputContainer);
            inputContainer.EnableInClassList("gp-paired", left.visible && right.visible);
            var offset = left.height < right.height ? left.data : left.height > right.height ? right.data : null;
            if (offsetDataPort != offset && offsetDataPort != null) offsetDataPort.style.marginTop = StyleKeyword.Null;
            offsetDataPort = offset;
            if (offset != null) offset.style.marginTop = Mathf.Abs(left.height - right.height);

            var bottom = Mathf.Max(left.bottom, right.bottom);
            if (bottom > 0 && (left.data != null || right.data != null))
            {
                if (flowLine == null)
                {
                    flowLine = new VisualElement { pickingMode = PickingMode.Ignore };
                    flowLine.AddToClassList("bp-flow-line");
                    topContainer.Add(flowLine);
                }
                flowLine.style.top = bottom;
                flowLine.style.display = DisplayStyle.Flex;
            }
            else if (flowLine != null) flowLine.style.display = DisplayStyle.None;

            static (bool visible, float bottom, float height, BasePortView data) Measure(VisualElement column)
            {
                bool visible = false;
                float bottom = 0, height = 0;
                for (int i = 0; i < column.childCount; i++)
                {
                    if (!(column[i] is BasePortView port) || port.style.display.value == DisplayStyle.None) continue;
                    visible = true;
                    if (!port.ViewModel.IsExecution) return (true, bottom, height, port);
                    if (!(port.layout.height > 0)) continue;
                    bottom = port.layout.yMax;
                    height = bottom + port.resolvedStyle.marginBottom;
                }
                return (visible, bottom, height, null);
            }
        }

        private void RefreshPortContainer()
        {
            RefreshPortRows();
            if (topPortContainer.childCount > 0)
                topPortContainer.RemoveFromClassList("hidden");
            else
                topPortContainer.AddToClassList("hidden");

            if (bottomPortContainer.childCount > 0)
                bottomPortContainer.RemoveFromClassList("hidden");
            else
                bottomPortContainer.AddToClassList("hidden");
        }

        private void RefreshControls()
        {
            if (CheckDrawControls())
                controls.RemoveFromClassList("hidden");
            else
                controls.AddToClassList("hidden");
        }
    }
}
#endif
