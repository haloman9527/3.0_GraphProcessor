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
        public readonly VisualElement titleInputPortContainer;
        public readonly VisualElement titleOutputPortContainer;
        public readonly VisualElement horizontalDivider;
        public readonly VisualElement verticalDivider;

        private List<IconBadge> badges = new List<IconBadge>();
        private Dictionary<string, BasePortView> portViews = new Dictionary<string, BasePortView>();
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

        public SerializedProperty BindingProperty { get; private set; }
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

            outputContainer.style.alignItems = Align.FlexEnd;

            titleInputPortContainer = new VisualElement { name = "title-input" };
            titleContainer.Add(titleInputPortContainer);
            titleInputPortContainer.SendToBack();

            titleOutputPortContainer = new VisualElement { name = "title-output" };
            titleContainer.Add(titleOutputPortContainer);
            titleOutputPortContainer.BringToFront();

            controls.RegisterCallback<BaseVisualElement.ChildChangedEvent>(OnChildChanged);
            this.RegisterCallback<PointerDownEvent>(OnPointerDown);
        }

        #region Initialize

        public void SetUp(BaseNodeProcessor node, BaseGraphView graphView)
        {
            Owner = graphView;
            ViewModel = node;
        }
        
        public void Init()
        {
            // 初始化
            base.SetPosition(new Rect(ViewModel.Position.ToVector2(), GetPosition().size));
            this.title = ViewModel.Title;
            this.tooltip = ViewModel.Tooltip;

            AddToClassList("gp-node");
            RefreshTitleColor();
            InstallBlueprintHeader();

            OnIndexChanged(-1, ViewModel.Index);
            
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
                portView.Init();
            }

            RefreshPorts();
            RefreshPortContainer();
            RefreshControls();
            RefreshContentsHorizontalDivider();
            
            ViewModel.PropertyChanged += OnViewModelChanged;
            ViewModel.onPortAdded += OnPortAdded;
            ViewModel.onPortRemoved += OnPortRemoved;
            ViewModel.onIndexChanged += OnIndexChanged;
            
            this.DoInit();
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
            ViewModel.onIndexChanged -= OnIndexChanged;
            this.DoUnInit();
        }

        #endregion

        #region Callbacks

        private void OnChildChanged(BaseVisualElement.ChildChangedEvent evt)
        {
            RefreshControls();
            RefreshContentsHorizontalDivider();
        }

        private void OnPointerDown(PointerDownEvent evt)
        {
            if (evt.shiftKey)
            {
                // 复用字段级集合，避免每次 Shift+Click 分配 HashSet/Queue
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
                evt.StopPropagation();
            }
        }

        private void OnIndexChanged(int oldIndex, int newIndex)
        {
            if (this.Owner.Context.graphWindow.UnityGraphAssetSO != null)
            {
                this.Owner.Context.graphWindow.UnityGraphAssetSO.Update();
                this.BindingProperty = this.Owner.Context.graphWindow.UnityGraphAssetSO.FindProperty($"data.nodes.Array.data[{newIndex}]");
            }
        }

        private void OnPortAdded(PortProcessor port)
        {
            AddPortView(port);
            portViews[port.Name].Init();
            RefreshPorts();
            RefreshContentsHorizontalDivider();
            RefreshPortContainer();
        }

        private void OnPortRemoved(PortProcessor port)
        {
            RemovePortView(port);
            RefreshPorts();
            RefreshContentsHorizontalDivider();
            RefreshPortContainer();
        }

        private void RefreshTitleColor()
        {
            var color = ViewModel.TitleColor.ToColor();
            if (color.a == 0) color = new Color(.24f, .50f, .78f);
            titleContainer.style.backgroundColor = Color.Lerp(new Color(.09f, .12f, .16f), color, .52f);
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
            if (ViewModel is IBlueprintHeader header)
            {
                var badge = new Label(header.Category) { pickingMode = PickingMode.Ignore };
                badge.AddToClassList("gp-category");
                titleContainer.Insert(titleContainer.IndexOf(nodeLabel) + 1, badge);
                nodeIcon.image = EditorGUIUtility.IconContent(header.IconName).image;
                nodeIcon.style.display = DisplayStyle.Flex;
            }
        }

        private void OnViewModelChanged(object sender, PropertyChangedEventArgs e)
        {
            var node = sender as BaseNodeProcessor;
            switch (e.PropertyName)
            {
                case nameof(BaseNode.position):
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
            RefreshPorts();
            RefreshPortContainer();
            RefreshControls();
            RefreshContentsHorizontalDivider();
        }

        private void AddPortView(PortProcessor port)
        {
            var portView = NewPortView(port);
            if (port.Name == ConstValues.FLOW_IN_PORT_NAME)
            {
                titleInputPortContainer.Add(portView);
            }
            else if (port.Name == ConstValues.FLOW_OUT_PORT_NAME)
            {
                titleOutputPortContainer.Add(portView);
            }
            else
            {
                switch (port.Direction)
                {
                    case BasePort.Direction.Left:
                    {
                        inputContainer.Add(portView);
                        break;
                    }
                    case BasePort.Direction.Top:
                    {
                        topPortContainer.Add(portView);
                        break;
                    }
                    case BasePort.Direction.Right:
                    {
                        outputContainer.Add(portView);
                        break;
                    }
                    case BasePort.Direction.Bottom:
                    {
                        bottomPortContainer.Add(portView);
                        break;
                    }
                }
            }
            portView.SetUp(port, Owner);
            portViews[port.Name] = portView;
        }

        private void RemovePortView(PortProcessor port)
        {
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

        private void RefreshPortContainer()
        {
            if (topPortContainer.childCount > 0)
                topPortContainer.RemoveFromClassList("hidden");
            else
                topPortContainer.AddToClassList("hidden");

            if (bottomPortContainer.childCount > 0)
                bottomPortContainer.RemoveFromClassList("hidden");
            else
                bottomPortContainer.AddToClassList("hidden");

            if (titleInputPortContainer.childCount > 0)
                titleInputPortContainer.RemoveFromClassList("hidden");
            else
                titleInputPortContainer.AddToClassList("hidden");

            if (titleOutputPortContainer.childCount > 0)
                titleOutputPortContainer.RemoveFromClassList("hidden");
            else
                titleOutputPortContainer.AddToClassList("hidden");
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
