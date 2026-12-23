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
using System.ComponentModel;
using UnityEditor.Experimental.GraphView;
using UnityEngine.UIElements;
using UnityEngine;

namespace Atom.GraphProcessor.Editors
{
    public abstract partial class BasePortView : Port
    {
        public Image Icon { get; }
        public VisualElement CapIconBG { get; }
        public VisualElement CapIcon { get; }
        public Label PortLabel { get; }
        public VisualElement Connector { get; }
        public VisualElement ConnectorCap { get; }
        public BaseGraphView GraphView { get; private set; }
        public PortProcessor ViewModel { get; private set; }
        public Dictionary<BaseConnectionProcessor, BaseConnectionView> ConnectionViews { get; private set; }

        protected BasePortView(Orientation orientation, Direction direction, Capacity capacity, Type type, IEdgeConnectorListener connectorListener) : base(orientation, direction, capacity, type)
        {
            styleSheets.Add(GraphProcessorEditorStyles.DefaultStyles.BasePortViewStyle);

            visualClass = "port-" + portType.Name;
            this.AddToClassList("capacity-" + capacity.ToString());

            PortLabel = this.Q("type") as Label;
            Connector = this.Q("connector");
            ConnectorCap = Connector.Q("connectorCap");

            Icon = new Image();
            Icon.AddToClassList("port-icon");
            Insert(1, Icon);

            CapIconBG = new VisualElement();
            CapIconBG.name = "cap-icon-bg";
            CapIconBG.pickingMode = PickingMode.Ignore;
            Connector.Add(CapIconBG);

            CapIcon = new VisualElement();
            CapIcon.name = "cap-icon";
            CapIcon.pickingMode = PickingMode.Ignore;
            Connector.Add(CapIcon);

            PortLabel.pickingMode = PickingMode.Position;
            Connector.pickingMode = PickingMode.Position;
            AddToClassList(orientation == Orientation.Horizontal ? "gp-horizontal" : "vertical");
            AddToClassList(direction == Direction.Input ? "gp-in" : "gp-out");

            m_EdgeConnector = new EdgeConnector<BaseConnectionView>(connectorListener);
            ConnectionViews = new Dictionary<BaseConnectionProcessor, BaseConnectionView>();
            this.AddManipulator(m_EdgeConnector);
        }

        #region Initialize

        public void SetUp(PortProcessor port, BaseGraphView graphView)
        {
            ViewModel = port;
            GraphView = graphView;
        }

        public void Init() => Init(false);

        internal void Init(bool preview)
        {
            this.portName = ViewModel.Name;
            PortLabel.text = ViewModel.DisplayName ?? ViewModel.Name;
            RefreshPortDescription();

            if (ViewModel.IsPlaceholder)
            {
                this.RemoveManipulator(m_EdgeConnector);
                AddToClassList("gp-missing-port");
                PortLabel.style.color = BlueprintArt.ColorOf("#ff827a");
                PortLabel.text = "⚠ " + PortLabel.text;
            }
            RefreshLabelVisibility();

            if (!preview)
            {
                RegisterCallback<MouseDownEvent>(OnMouseDown);
                RegisterCallback<MouseUpEvent>(OnMouseUp);
                RegisterCallback<MouseCaptureOutEvent>(OnMouseCaptureOut);
                ViewModel.PropertyChanged += OnViewModelChanged;
                ViewModel.OnConnectionChanged += RefreshDefault;
                RegisterCallback<MouseDownEvent>(OnAltClick, TrickleDown.TrickleDown);
            }
            InitConnector();
            InitValueControls(preview);
            if (ViewModel.IsDynamicPort)
            {
                var remove = new Button(preview ? null : () => GraphView.Context.Do(new GraphEditCommand(GraphView.ViewModel,
                    new[] { GraphEdit.RemoveDynamicPort(ViewModel) }))) { name = "RemoveDynamicPort-" + ViewModel.Name, text = "−", tooltip = "移除此端口及连线，可撤销" };
                remove.AddToClassList("gp-dynamic-port-remove");
                Add(remove);
            }
            RefreshDynamic();
            if (!preview && !ViewModel.IsPlaceholder) DoInit();
        }

        public void UnInit()
        {
            this.UnregisterCallback<MouseDownEvent>(OnMouseDown);
            this.UnregisterCallback<MouseUpEvent>(OnMouseUp);
            this.UnregisterCallback<MouseCaptureOutEvent>(OnMouseCaptureOut);

            ViewModel.PropertyChanged -= OnViewModelChanged;
            UnregisterCallback<CustomStyleResolvedEvent>(OnPortStyleResolved);
            UnregisterCallback<GeometryChangedEvent>(AlignConnector);
            Connector.UnregisterCallback<GeometryChangedEvent>(AlignConnector);
            if (node is BaseNodeView view) view.nodeBorder.UnregisterCallback<GeometryChangedEvent>(AlignConnector);
            ViewModel.OnConnectionChanged -= RefreshDefault;
            if (readDefault != null) GraphView.Context.Unwatch(watchedNode, RefreshValue);
            UnregisterCallback<MouseDownEvent>(OnAltClick, TrickleDown.TrickleDown);
            if (!ViewModel.IsPlaceholder) this.DoUnInit();
        }

        #endregion

        #region Callback

        private VisualElement defaultField;
        private Button sourceButton;
        private Label sourceLabel;
        private Action readDefault;
        private long watchedNode;

        private void RefreshLabelVisibility()
        {
            // 异常端口始终保留警告文字，便于定位和修复。
            PortLabel.EnableInClassList("hidden", ViewModel.HideLabel && !ViewModel.IsPlaceholder);
        }

        private void InitConnector()
        {
            if (ViewModel.IsExecution)
            {
                AddToClassList("gp-exec");
                CapIcon.AddToClassList("gp-exec-arrow");
            }
            RegisterCallback<CustomStyleResolvedEvent>(OnPortStyleResolved);
            RegisterCallback<GeometryChangedEvent>(AlignConnector);
            Connector.RegisterCallback<GeometryChangedEvent>(AlignConnector);
            if (node is BaseNodeView view) view.nodeBorder.RegisterCallback<GeometryChangedEvent>(AlignConnector);
        }

        private void OnPortStyleResolved(CustomStyleResolvedEvent evt)
        {
            if (!ViewModel.IsExecution && PortConverterRegistry.For(GraphView?.ViewModel).Style(ViewModel.PortType)?.Tint is InternalColor color)
                portColor = color.ToColor();
            RefreshConnector();
        }

        private void InitValueControls(bool preview)
        {
            var port = ViewModel;
            if (port.ValueMode == PortValueMode.OutputComputed)
            {
                var result = new Label { name = "Preview-" + port.Name };
                result.AddToClassList("gp-result");
                Add(result);
                if (preview) result.text = "—";
                else
                {
                    readDefault = () => GraphView.Context.Preview(port, result);
                    GraphView.Context.Watch(watchedNode = port.Owner.ID, RefreshValue);
                    readDefault();
                }
            }
            if (port.ParameterName != null)
            {
                var node = port.Owner;
                var p = preview ? GraphView.Context.ResolveDefinition(node)?.Find(port.ParameterName) : port.BoundParameter;
                if (p == null || p.ValueType != port.PortType)
                {
                    if (!preview) throw new ArgumentException($"{node.Title}.{port.Name} 默认值绑定无效。");
                    var warning = new Label(p == null ? "未绑定" : "类型不符") { name = "InvalidDefault" };
                    warning.style.color = BlueprintArt.ColorOf("#ffc76b");
                    Add(warning);
                    RefreshDefault();
                    return;
                }
                defaultField = PortFieldFactory.BuildField(GraphView.Context, node, p, port, true, out readDefault, null, preview);
                if (defaultField is Atom.UIElements.IScrubbableVectorField vector)
                {
                    defaultField.style.width = 72 * vector.Components.Count;
                }
                Add(defaultField);
                if (!preview) GraphView.Context.Watch(watchedNode = port.Owner.ID, RefreshValue);
            }
            if (!preview && port.ValueMode == PortValueMode.InputDefault)
            {
                sourceButton = new Button { tooltip = "单击定位来源，双击选中" };
                GraphView.Context.graphWindow.SelectionTools.BindNodeLink(sourceButton,
                    () => port.Connections.Count == 0 ? (long?)null : port.Connections[0].FromNodeID);
                sourceButton.AddToClassList("gp-source");
                sourceButton.Add(BlueprintArt.Glyph("path", 13, "#a1e5bd"));
                sourceLabel = new Label { pickingMode = PickingMode.Ignore };
                sourceButton.Add(sourceLabel);
                sourceButton.RegisterCallback<MouseDownEvent>(e => e.StopPropagation());
                Add(sourceButton);
            }
            RefreshDefault();
        }

        private void AlignConnector(GeometryChangedEvent evt)
        {
            if (!(node is BaseNodeView owner)) return;
            bool horizontal = orientation == Orientation.Horizontal;
            int axis = horizontal ? 0 : 1;
            float extent = owner.nodeBorder.layout.size[axis];
            if (!(extent > 0) || !(Connector.layout.size[axis] > 0)) return;
            // 只沿连线方向移动真实端口，保留另一轴的布局顺序和间距。
            var center = Connector.ChangeCoordinatesTo(owner.nodeBorder, Connector.contentRect.center);
            float delta = (direction == Direction.Input ? 0 : extent) - center[axis];
            if (float.IsNaN(delta) || Mathf.Abs(delta) <= .51f) return;
            var offset = horizontal ? style.left : style.top;
            float adjusted = (offset.keyword == StyleKeyword.Undefined ? offset.value.value : 0f) + delta;
            if (horizontal) style.left = adjusted;
            else style.top = adjusted;
        }

        private void OnAltClick(MouseDownEvent evt)
        {
            if (!evt.altKey || evt.button != 0 || direction != Direction.Input || ViewModel.Connections.Count != 1) return;
            evt.StopImmediatePropagation();
            GraphView.Context.Disconnect(ViewModel.Connections[0]);
        }

        private void RefreshValue(GraphChangeSet change)
        {
            if (ViewModel.ValueMode == PortValueMode.OutputComputed || ViewModel.Owner.Definition?.HasInputConditions == true || change.HasDirectChange(ViewModel.Owner.ID))
                readDefault?.Invoke();
        }

        private void RefreshDynamic()
        {
            var port = ViewModel;
            if (port.IsConditional)
            {
                var display = port.Condition != ConditionState.Inactive || port.Connections.Count != 0 ? DisplayStyle.Flex : DisplayStyle.None;
                if (style.display.value != display)
                {
                    style.display = display;
                    if (node is BaseNodeView view) view.RefreshPortRows();
                }
                style.opacity = port.IsActive ? 1f : .55f;
            }
            if (port.IsConditional || port.IsWildcard)
            {
                var label = port.DisplayName ?? port.Name;
                if (port.IsWildcard) label += " · " + (port.PortType == typeof(object) ? "通配" : port.PortType.Name);
                var state = port.Condition;
                PortLabel.text = label + (state == ConditionState.Error ? "（条件错误）" : state == ConditionState.Runtime ? "（运行时）" : state == ConditionState.Inactive ? "（停用）" : "");
                PortLabel.EnableInClassList("gp-error", state == ConditionState.Error);
                PortLabel.tooltip = port.ConditionError ?? label;
            }
        }

        private void RefreshConnector()
        {
            if (ViewModel.IsPlaceholder) portColor = BlueprintArt.ColorOf("#ff655f");
            bool used = ViewModel.Connections.Count != 0;
            EnableInClassList("gp-connected", used);
            CapIconBG.style.borderLeftColor = CapIconBG.style.borderRightColor = portColor;
            CapIconBG.style.borderTopColor = CapIconBG.style.borderBottomColor = portColor;
            CapIconBG.style.backgroundColor = used ? portColor : new Color(.14f, .16f, .18f);
            Connector.MarkDirtyRepaint();
        }

        private void RefreshDefault()
        {
            RefreshDynamic();
            RefreshConnector();
            if (sourceButton == null) return;
            bool used = ViewModel.Connections.Count != 0;
            defaultField.style.display = used ? DisplayStyle.None : DisplayStyle.Flex;
            sourceButton.style.display = used ? DisplayStyle.Flex : DisplayStyle.None;
            sourceLabel.text = used ? ViewModel.Connections[0].FromPort.Owner.Title : string.Empty;
            readDefault();
        }

        internal void ShowCompatibility(bool allowed, PortTypeCompatibility match)
        {
            EnableInClassList("port-compatible", allowed);
            EnableInClassList("gp-rejected", !allowed);
            EnableInClassList("gp-convert", allowed && match.Kind == PortConversionKind.Explicit);
            if (!allowed) tooltip = match.Reason ?? "端口不兼容或当前图禁止此连接。";
            else if (match.Kind == PortConversionKind.Implicit) tooltip = "自动转换 · " + match.Converter.Label + " " + match.Reason;
            else if (match.Kind == PortConversionKind.Explicit) tooltip = "松开后选择转换方式";
        }

        internal void ClearCompatibility()
        {
            RemoveFromClassList("port-compatible");
            RemoveFromClassList("gp-rejected");
            RemoveFromClassList("gp-convert");
            RefreshPortDescription();
        }

        private void RefreshPortDescription()
        {
            var directionText = ViewModel.Direction.IsInput() ? "输入" : "输出";
            var capacityText = ViewModel.Capacity == BasePort.Capacity.Single ? "单连接" : "多连接";
            var appearance = ViewModel.IsExecution ? null : PortConverterRegistry.For(GraphView?.ViewModel).Style(ViewModel.PortType);
            var typeName = ViewModel.IsPlaceholder ? ViewModel.TypeKey : appearance?.Name ?? ViewModel.PortType.Name;
            visualClass = "port-" + ViewModel.PortType.Name;
            if (appearance?.Tint is InternalColor color) portColor = color.ToColor();
            Icon.style.display = string.IsNullOrEmpty(appearance?.Glyph) ? DisplayStyle.None : DisplayStyle.Flex;
            if (!string.IsNullOrEmpty(appearance?.Glyph)) BlueprintArt.Icon(Icon, appearance.Glyph, 14);
            var kind = ViewModel.IsExecution ? "执行" : "数据 · " + typeName;
            tooltip = $"{ViewModel.Name} · {directionText} · {kind} · {capacityText}";
            if (!string.IsNullOrEmpty(ViewModel.Description)) tooltip += "\n" + ViewModel.Description;
            if (ViewModel.IsPlaceholder) tooltip += ViewModel.Status == PortStatus.Orphaned
                ? "\n端口声明已移除，右键修复" : "\n节点声明缺失，恢复脚本后重新加载";
            PortLabel.tooltip = tooltip;
        }

        private void OnViewModelChanged(object sender, PropertyChangedEventArgs e)
        {
            var port = sender as PortProcessor;
            switch (e.PropertyName)
            {
                case nameof(PortProcessor.DisplayName):
                    PortLabel.text = port.DisplayName ?? port.Name;
                    RefreshDynamic();
                    RefreshPortDescription();
                    break;
                case nameof(PortProcessor.IsActive):
                    RefreshDynamic();
                    break;
                case nameof(BasePort.portType):
                {
                    this.portType = port.PortType;
                    RefreshDynamic();
                    RefreshPortDescription();
                    RefreshConnector();
                    break;
                }
                case "m_HideLabel":
                case "hideLabel":
                {
                    RefreshLabelVisibility();
                    break;
                }
            }
        }

        private void OnMouseDown(MouseDownEvent evt)
        {
            if (evt.button != 0 || ViewModel.IsPlaceholder)
                return;
            GraphView?.ShowPortCompatibilityPreview(this);
        }

        private void OnMouseUp(MouseUpEvent evt)
        {
            if (evt.button != 0)
                return;
            GraphView?.ClearPortCompatibilityPreview();
        }

        private void OnMouseCaptureOut(MouseCaptureOutEvent evt)
        {
            GraphView?.ClearPortCompatibilityPreview();
        }

        #endregion

        public void Connect(BaseConnectionView connection)
        {
            base.Connect(connection);
            if (connection is BaseConnectionView connectionView)
            {
                ConnectionViews[connectionView.ViewModel] = connectionView;
            }
        }

        public void Disconnect(BaseConnectionView connection)
        {
            base.Disconnect(connection);
            if (connection is BaseConnectionView connectionView)
            {
                ConnectionViews.Remove(connectionView.ViewModel);
            }
        }

        #region 不建议使用

        /// <summary>
        /// 不建议使用
        /// </summary>
        /// <param name="edge"></param>
        public sealed override void Connect(Edge edge)
        {
            base.Connect(edge);
        }

        /// <summary>
        /// 不建议使用
        /// </summary>
        /// <param name="edge"></param>
        public sealed override void Disconnect(Edge edge)
        {
            base.Disconnect(edge);
        }

        #endregion
    }
}
#endif
