#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    internal sealed partial class GraphPanelController : IDisposable
    {
        private readonly BaseGraphWindow window;
        internal GraphPanelController(BaseGraphWindow window) => this.window = window;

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
        internal bool LeftOutline => outlineActive && outlineSide < 0;
        internal bool LibraryVisible => GraphProcessorEditorSettings.ItemLibraryActive.Value && !showBlackboard && !LeftOutline && leftExtra == null;
        internal bool OutlineVisible => outline?.style.display.value == DisplayStyle.Flex;
        internal bool BlackboardVisible => showBlackboard && leftExtra == null;
        internal bool Focused => focused;
        internal void UpdateZoom(int zoom) { if (zoomText != null) zoomText.text = $"{zoom}%"; }

        private bool showBlackboard;

        private const string WorkspaceWidth = "Atom.GraphProcessor.Workspace.Width";
        private VisualElement workspace;
        private Button variablesTab, libraryTab, inspectorTab, outlineTab;
        private VisualElement leftTabs, rightTabs, inspectorPage;
        private const string InspectorWidth = "Atom.GraphProcessor.Inspector.Width";
        private const string OutlineDock = "Atom.GraphProcessor.Outline.Dock";

        private VisualElement helpLayer, snapHint;
        private int outlineSide;
        private bool outlineActive;
        private IVisualElementScheduledItem pendingFit;

        private Button zoomText, backButton;
        private VisualElement outline, outlineList, canvasTools;
        private TextField findField;
        private bool focused;

        internal void BuildInspectorPanel()
        {
            GraphProcessorEditorSettings.InspectorActive.OnValueChanged += OnInspectorActiveChanged;
            GraphProcessorEditorSettings.ItemLibraryActive.OnValueChanged += OnItemLibraryActiveChanged;
            BuildOverlayFrames();
            BuildWorkspace();
            UpdatePanels();
        }

        private void BuildOverlayFrames()
        {
            inspectorView = new VisualElement { name = "InspectorView" };
            window.GraphViewContainer.parent.Add(inspectorView);
            rightTabs = BuildTabStrip(inspectorView, true, () =>
            {
                rightExtra = null;
                if (outlineSide > 0) outlineActive = false;
                GraphProcessorEditorSettings.InspectorActive.Value = false;
                UpdatePanels();
            });
            inspectorTab = PanelTab("InspectorTab", "panel", "检查器", ShowInspectorPage);
            rightTabs.Insert(0, inspectorTab);
            inspectorPage = new VisualElement { name = "InspectorPage" };
            inspectorView.Add(inspectorPage);
            AddSidebarGrip(inspectorView, true);
            inspectorHint = new Label { name = "InspectorHint" };
            inspectorPage.Add(inspectorHint);
            inspectorBody = new ScrollView { name = "InspectorBody", horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            inspectorBody.contentContainer.style.paddingLeft = 15;
            inspectorBody.contentContainer.style.paddingRight = 15;
            inspectorPage.Add(inspectorBody);
        }

        internal void ToggleInspector()
        {
            if (rightExtra != null || outlineActive && outlineSide > 0) { ShowInspectorPage(); return; }
            var setting = GraphProcessorEditorSettings.InspectorActive;
            setting.Value = !setting.Value;
        }

        internal void ToggleLibrary()
        {
            bool open = !LibraryVisible;
            SelectBaseTab(-1);
            var setting = GraphProcessorEditorSettings.ItemLibraryActive;
            if (open && setting.Value) window.Library.FocusSearch();
            else setting.Value = open;
        }

        internal void ToggleBlackboard()
        {
            if (!GraphCapabilities.AllowsVariables(window.GraphProcessor)) return;
            if ((leftExtra != null || LeftOutline) && showBlackboard) { SelectBaseTab(-1); return; }
            SelectBaseTab(-1);
            showBlackboard = !showBlackboard;
            if (!showBlackboard) window.Variables.ClearVariableSelection(true);
            if (showBlackboard) GraphProcessorEditorSettings.ItemLibraryActive.Value = false;
            window.Variables.RefreshBlackboardList();
            UpdatePanels();
        }

        private void OnInspectorActiveChanged(bool active)
        {
            UpdatePanels();
            if (active) window.RefreshInspectorPanel();
            else
            {
                window.Inspector.Dispose();
                inspectorBody?.Clear();
            }
            ReframeAfterLayout();
        }

        private void OnItemLibraryActiveChanged(bool active)
        {
            if (active) { SelectBaseTab(-1); showBlackboard = false; window.Variables.ClearVariableSelection(true); }
            UpdatePanels();
            window.Library.RefreshItemLibraryPanel();
            if (active) window.Library.FocusSearch();
        }

        private void UpdatePanels()
        {
            if (blackboardFoldout == null) return;
            var library = GraphProcessorEditorSettings.ItemLibraryActive.Value && !showBlackboard;
            UpdateWorkspace(library);
        }

        private static Button PanelTab(string id, string icon, string title, Action select)
        {
            var tab = new Button(select) { name = id, tooltip = title };
            tab.AddToClassList("gp-page-tab");
            tab.Add(BlueprintArt.Glyph(icon, 15, "#91c9ff"));
            tab.Add(new Label(title) { pickingMode = PickingMode.Ignore });
            return tab;
        }

        private VisualElement BuildTabStrip(VisualElement host, bool right, Action collapse)
        {
            host.AddToClassList("gp-sidebar");
            var tabs = new VisualElement { name = right ? "InspectorTabs" : "WorkspaceTabs" };
            tabs.AddToClassList("gp-tabs");
            host.Add(tabs);
            var close = new Button(collapse) { name = right ? "CloseInspector" : "CloseWorkspace", tooltip = "收起侧栏" };
            close.AddToClassList("gp-collapse");
            close.Add(BlueprintArt.Glyph("close"));
            tabs.Add(close);
            host.RegisterCallback<GeometryChangedEvent>(e => host.EnableInClassList("gp-tight", e.newRect.width < 245));
            return tabs;
        }

        private void AddSidebarGrip(VisualElement host, bool right)
        {
            var key = right ? InspectorWidth : WorkspaceWidth;
            var min = right ? 264 : 224;
            if (EditorPrefs.HasKey(key)) host.style.width = Mathf.Clamp(EditorPrefs.GetFloat(key), min, 440);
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
                    EditorPrefs.DeleteKey(key);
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
                if (host.style.width.keyword == StyleKeyword.Undefined) EditorPrefs.SetFloat(key, host.style.width.value.value);
            });
        }

        private void BuildWorkspace()
        {
            workspace = new VisualElement { name = "GraphWorkspace" };
            window.GraphViewContainer.parent.Insert(0, workspace);
            leftTabs = BuildTabStrip(workspace, false, () =>
            {
                leftExtra = null;
                if (outlineSide < 0) outlineActive = false;
                if (showBlackboard) ToggleBlackboard();
                else GraphProcessorEditorSettings.ItemLibraryActive.Value = false;
                UpdatePanels();
            });
            variablesTab = PanelTab("VariablesTab", "number", "黑板", () =>
            {
                if (!showBlackboard) ToggleBlackboard();
                else SelectBaseTab(-1);
            });
            libraryTab = PanelTab("LibraryTab", "graph", "节点库", () =>
            {
                SelectBaseTab(-1);
                GraphProcessorEditorSettings.ItemLibraryActive.Value = true;
            });
            if (GraphCapabilities.AllowsVariables(window.GraphProcessor)) leftTabs.Insert(0, variablesTab);
            else showBlackboard = false;
            leftTabs.Insert(variablesTab.parent == null ? 0 : 1, libraryTab);
            itemLibraryBody = new VisualElement { name = "ItemLibraryBody" };
            workspace.Add(itemLibraryBody);
            blackboardFoldout = new VisualElement { name = "Blackboard" };
            workspace.Add(blackboardFoldout);
            AddSidebarGrip(workspace, false);
            if (variablesTab.parent == null) return;
            window.Variables.Build();
        }

        internal void SelectBaseTab(int side)
        {
            ClearExtra(side);
            if (outlineSide == side) outlineActive = false;
            UpdatePanels();
        }

        internal void ShowInspectorPage()
        {
            SelectBaseTab(1);
            if (!GraphProcessorEditorSettings.InspectorActive.Value) GraphProcessorEditorSettings.InspectorActive.Value = true;
            else window.RefreshInspectorPanel();
        }

        private void UpdateWorkspace(bool library)
        {
            if (workspace == null) return;
            bool left = leftExtra != null || LeftOutline;
            bool right = rightExtra != null || outlineActive && outlineSide > 0;
            foreach (var page in extraPages)
                page.Show(!focused && (page == leftExtra || page == rightExtra));
            bool inspect = GraphProcessorEditorSettings.InspectorActive.Value;
            void Show(VisualElement el, bool visible) => el.style.display = !focused && visible ? DisplayStyle.Flex : DisplayStyle.None;
            Show(workspace, left || library || showBlackboard);
            Show(inspectorView, right || inspect);
            Show(blackboardFoldout, !left && showBlackboard);
            Show(itemLibraryBody, !left && library);
            if (focused || left || !library) window.Library?.HideLibraryPreview();
            Show(inspectorPage, !right && inspect);
            variablesTab.EnableInClassList("current", !left && showBlackboard);
            libraryTab.EnableInClassList("current", !left && library);
            inspectorTab.EnableInClassList("current", !right && inspect);
            window.Toolbar.SetWorkspaceActive(!focused && !left && library, !focused && !left && showBlackboard);
            window.Toolbar.SetInspectorActive(!focused && !right && inspect);
            if (outline == null) return;
            Show(outline, outlineActive);
            window.Toolbar.SetOutlineActive(!focused && outlineActive);
            outlineTab.EnableInClassList("current", outlineActive);
        }


        public void Dispose()
        {
            GraphProcessorEditorSettings.InspectorActive.OnValueChanged -= OnInspectorActiveChanged;
            GraphProcessorEditorSettings.ItemLibraryActive.OnValueChanged -= OnItemLibraryActiveChanged;
            ClearBlueprint();
            workspace?.RemoveFromHierarchy();
            inspectorView?.RemoveFromHierarchy();
        }
    }
}
#endif
