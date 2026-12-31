#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    internal sealed partial class GraphPanelController : IDisposable
    {
        private readonly GraphEditorElement window;
        private readonly GraphWindowLayout layout;

        internal GraphPanelController(GraphEditorElement window, GraphWindowLayout layout)
        {
            this.window = window;
            this.layout = layout;
        }

        private VisualElement inspectorView;
        private VisualElement inspectorBody;
        private VisualElement itemLibraryBody;
        private Label inspectorHint;
        private VisualElement blackboardFoldout;

        internal VisualElement LibraryBody => itemLibraryBody;
        internal VisualElement BlackboardBody => blackboardFoldout;
        internal VisualElement InspectorBody => inspectorBody;
        internal Label InspectorHint => inspectorHint;
        internal bool HelpVisible => helpLayer != null;
        internal bool InspectorVisible => IsCurrent(inspectorTab);
        internal bool OutlineOpen => IsOpen(outlineTab);
        internal bool OutlineVisible => IsCurrent(outlineTab);
        internal bool BlackboardVisible => IsCurrent(variablesTab);
        internal bool InspectorOpen => IsOpen(inspectorTab);
        internal bool LibraryOpen => IsOpen(libraryTab);
        internal bool BlackboardOpen => IsOpen(variablesTab);
        internal void UpdateZoom(int zoom) { if (zoomText != null) zoomText.text = $"{zoom}%"; }

        private Button leftCurrent, rightCurrent;
        private readonly Dictionary<Button, VisualElement> pages = new();
        private readonly Dictionary<string, Button> tabs = new();

        private bool IsOpen(Button tab) => tab != null && layout.IsOpen(tab.name);
        private bool IsCurrent(Button tab) => tab != null && (tab == leftCurrent || tab == rightCurrent ||
            tab == outlineTab && outlineSide == 0 && IsOpen(tab));

        internal void RestoreLayout() => UpdatePanels();

        private void Select(Button tab)
        {
            layout.Select(tab.name);
            UpdatePanels();
        }

        private void Toggle(Button tab)
        {
            if (tab == null) return;
            if (IsOpen(tab)) Close(tab);
            else
            {
                layout.SetOpen(tab.name, true);
                UpdatePanels();
            }
        }

        private void Close(Button tab)
        {
            if (!IsOpen(tab)) return;
            layout.SetOpen(tab.name, false);
            UpdatePanels();
        }

        private VisualElement workspace;
        private Button variablesTab, libraryTab, inspectorTab, outlineTab;
        private VisualElement leftTabs, rightTabs, inspectorPage;

        private VisualElement helpLayer;
        private Label snapHint;
        private int outlineSide;
        private IVisualElementScheduledItem pendingFit;

        private Button zoomText;
        private VisualElement outline, outlineList, canvasTools;
        private TextField findField;

        internal void BuildInspectorPanel()
        {
            workspace = new VisualElement { name = "GraphWorkspace" };
            window.GraphViewContainer.parent.Insert(0, workspace);
            leftTabs = BuildTabStrip(workspace, false);
            AddSidebarGrip(workspace, false);
            inspectorView = new VisualElement { name = "InspectorView" };
            window.GraphViewContainer.parent.Add(inspectorView);
            rightTabs = BuildTabStrip(inspectorView, true);
            AddSidebarGrip(inspectorView, true);
            snapHint = new Label { name = "PanelSnap", pickingMode = PickingMode.Ignore };
            snapHint.style.display = DisplayStyle.None;
            window.GraphViewContainer.Add(snapHint);

            if (!window.IsProjection && !window.IsReadOnlyProjection) BuildWorkspace();
            if (window.Inspector == null) return;
            inspectorTab = PanelTab("InspectorTab", "panel", "检查器", ShowInspectorPage);
            inspectorPage = new VisualElement { name = "InspectorPage" };
            RegisterPage(inspectorTab, inspectorPage, true);
            BuildInspectorBody();
            // 允许开关和滚动，禁止改动只读检查器里的业务控件。
            if (window.IsReadOnlyProjection) inspectorBody.contentContainer.SetEnabled(false);
        }

        private void BuildInspectorBody()
        {
            inspectorHint = new Label { name = "InspectorHint" };
            inspectorPage.Add(inspectorHint);
            inspectorBody = new ScrollView { name = "InspectorBody", horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            inspectorBody.contentContainer.style.paddingLeft = 15;
            inspectorBody.contentContainer.style.paddingRight = 15;
            inspectorPage.Add(inspectorBody);
        }

        internal void ToggleInspector() => Toggle(inspectorTab);
        internal void ToggleLibrary() => Toggle(libraryTab);
        internal void ToggleOutlineTab() => Toggle(outlineTab);

        internal void ShowInspectorPage()
        {
            if (window.Inspector == null) return;
            if (InspectorVisible) window.RefreshInspectorPanel();
            else Select(inspectorTab);
        }

        private void ShowLibrary()
        {
            Select(libraryTab);
            window.Library.FocusSearch();
        }

        internal void ToggleBlackboard()
        {
            if (variablesTab?.parent != null) Toggle(variablesTab);
        }

        internal void ShowBlackboard() { if (window.HasBlackboard) Select(variablesTab); }

        private void RegisterPage(Button tab, VisualElement body, bool right)
        {
            tabs.Add(tab.name, tab);
            pages.Add(tab, body);
            tab.style.display = DisplayStyle.None;
            tab.tooltip += " · 拖动可停靠，右键可停靠或关闭";
            BindDocking(tab, false);
            PlacePage(tab, body, layout.IsRight(tab.name, right, window.GraphProcessor.GetType()) ? 1 : -1);
        }

        private void PlacePage(Button tab, VisualElement body, int side)
        {
            var strip = side < 0 ? leftTabs : rightTabs;
            var host = side < 0 ? workspace : inspectorView;
            strip.Insert(strip.childCount - 1, tab);
            host.Insert(host.childCount - 1, body);
        }

        private void DockPage(Button tab, int side)
        {
            if (tab == outlineTab) { DockOutline(side); return; }
            if (side == 0 || !pages.TryGetValue(tab, out var body)) return;
            if (tab.parent != (side < 0 ? leftTabs : rightTabs))
            {
                PlacePage(tab, body, side);
                layout.SetDock(tab.name, side > 0);
            }
            Select(tab);
        }

        private static Button PanelTab(string id, string icon, string title, Action select)
        {
            var tab = new Button(select) { name = id, tooltip = title };
            tab.AddToClassList("gp-page-tab");
            tab.Add(BlueprintArt.Glyph(icon, 15, "#91c9ff"));
            tab.Add(new Label(title) { pickingMode = PickingMode.Ignore });
            return tab;
        }

        private void CloseRegion(VisualElement strip)
        {
            // 只提交本窗口在该侧打开的标签，保留其他窗口新增的偏好。
            var open = new HashSet<string>();
            foreach (var tab in tabs.Values)
                if (tab.parent == strip && IsOpen(tab)) open.Add(tab.name);
            if (open.Count == 0) return;
            layout.CloseTabs(open);
            UpdatePanels();
        }

        private VisualElement BuildTabStrip(VisualElement host, bool right)
        {
            host.AddToClassList("gp-sidebar");
            var tabs = new VisualElement { name = right ? "InspectorTabs" : "WorkspaceTabs" };
            tabs.AddToClassList("gp-tabs");
            host.Add(tabs);
            var close = new Button(() => CloseRegion(tabs))
            {
                name = right ? "CloseInspector" : "CloseWorkspace",
                tooltip = "关闭此区域的所有标签"
            };
            close.AddToClassList("gp-collapse");
            close.Add(BlueprintArt.Glyph("close"));
            tabs.Add(close);
            host.RegisterCallback<GeometryChangedEvent>(e => UpdateTabWidth(tabs));
            tabs.RegisterCallback<GeometryChangedEvent>(_ => UpdateTabWidth(tabs));
            return tabs;
        }

        private void AddSidebarGrip(VisualElement host, bool right)
        {
            var width = layout.Width(right);
            var min = right ? 264 : 224;
            if (width > 0) host.style.width = Mathf.Clamp(width, min, 440);
            var grip = new VisualElement { name = right ? "InspectorGrip" : "WorkspaceGrip", tooltip = "拖动调整宽度，双击恢复默认宽度" };
            grip.AddToClassList("gp-sidebar-grip");
            host.Add(grip);
            float start = 0, initial = 0;
            grip.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                e.StopPropagation();
                if (e.clickCount == 2)
                {
                    host.style.width = StyleKeyword.Null;
                    layout.SetWidth(right, 0);
                    return;
                }
                start = e.position.x;
                initial = host.layout.width;
                grip.CapturePointer(e.pointerId);
            });
            grip.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (grip.HasPointerCapture(e.pointerId))
                    host.style.width = Mathf.Clamp(initial + (e.position.x - start) * (right ? -1 : 1), min, 440);
            });
            grip.RegisterCallback<PointerUpEvent>(e =>
            {
                if (!grip.HasPointerCapture(e.pointerId)) return;
                grip.ReleasePointer(e.pointerId);
                if (host.style.width.keyword == StyleKeyword.Undefined) layout.SetWidth(right, host.style.width.value.value);
            });
        }

        private static void UpdateTabWidth(VisualElement strip)
        {
            float width = strip.layout.width;
            if (!(width > 0)) return;
            var count = 0;
            foreach (var tab in strip.Children())
                if (tab.ClassListContains("gp-page-tab") && tab.style.display.value != DisplayStyle.None) count++;
            // 为图标、间距和对称留白各预留空间，宽度不足时整栏只显示标题。
            strip.parent.EnableInClassList("gp-tight", width < Mathf.Max(245, 40 + count * 86));
        }

        private void BuildWorkspace()
        {
            if (window.HasBlackboard)
            {
                variablesTab = PanelTab("VariablesTab", "number", "黑板", ShowBlackboard);
                blackboardFoldout = new VisualElement { name = "Blackboard" };
                RegisterPage(variablesTab, blackboardFoldout, false);
                window.Variables.Build();
            }
            if (window.Library == null) return;
            libraryTab = PanelTab("LibraryTab", "graph", "节点库", ShowLibrary);
            itemLibraryBody = new VisualElement { name = "ItemLibraryBody" };
            RegisterPage(libraryTab, itemLibraryBody, false);
        }

        private void UpdatePanels()
        {
            // 两侧各自显示首个打开的标签。浮动大纲独立于两侧的选择。
            leftCurrent = rightCurrent = null;
            foreach (var id in layout.OpenTabs)
            {
                if (string.IsNullOrEmpty(id) || !tabs.TryGetValue(id, out var tab)) continue;
                if (tab.parent == leftTabs) leftCurrent ??= tab;
                if (tab.parent == rightTabs) rightCurrent ??= tab;
            }
            void Show(VisualElement el, bool show) => el.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            Show(workspace, leftCurrent != null);
            Show(inspectorView, rightCurrent != null);
            bool refreshVariables = BlackboardVisible && !variablesTab.ClassListContains("current");
            bool refreshInspector = InspectorVisible && !inspectorTab.ClassListContains("current");
            bool refreshOutline = OutlineVisible && !outlineTab.ClassListContains("current");
            foreach (var pair in pages)
            {
                bool show = IsCurrent(pair.Key);
                pair.Key.EnableInClassList("current", show);
                Show(pair.Key, IsOpen(pair.Key));
                Show(pair.Value, show);
            }
            if (outline != null)
            {
                Show(outline, OutlineVisible);
                Show(outlineTab, IsOpen(outlineTab) && outlineSide != 0);
                outlineTab.EnableInClassList("current", OutlineVisible);
            }
            UpdateTabWidth(leftTabs);
            UpdateTabWidth(rightTabs);
            foreach (var page in extraPages) page.Show(IsOpen(page.Tab), IsCurrent(page.Tab));
            if (refreshVariables) window.Variables.RefreshBlackboardList();
            if (refreshInspector) window.RefreshInspectorPanel();
            if (refreshOutline)
            {
                if (outlineSide == 0) outline.BringToFront();
                RefreshOutline();
            }
            if (!IsCurrent(libraryTab)) window.Library?.HideLibraryPreview();
            window.Toolbar.SetWorkspaceActive(LibraryOpen, BlackboardOpen);
            window.Toolbar.SetInspectorActive(InspectorOpen);
            window.Toolbar.SetOutlineActive(IsOpen(outlineTab));
        }

        public void Dispose()
        {
            ClearBlueprint();
            workspace?.RemoveFromHierarchy();
            inspectorView?.RemoveFromHierarchy();
        }
    }
}
#endif
