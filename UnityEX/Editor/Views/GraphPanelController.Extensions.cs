#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    internal sealed partial class GraphPanelController : IGraphPanelHost
    {
        private readonly List<ExtraPage> extraPages = new List<ExtraPage>();
        private ExtraPage leftExtra, rightExtra;

        private void ClearExtra(int side)
        {
            if (side < 0) leftExtra = null;
            if (side > 0) rightExtra = null;
        }

        internal sealed class ExtraPage
        {
            internal Button Tab;
            internal readonly ScrollView Body = new ScrollView { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            internal Action Draw;
            internal bool Active;
            internal void Show(bool visible)
            {
                Active = visible;
                Tab.EnableInClassList("current", visible);
                Body.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                if (visible) Draw();
            }
        }

        public ExtraPage AddPage(string id, string title, string icon, bool right, Action<VisualElement> draw)
        {
            var page = new ExtraPage();
            var tabs = right ? rightTabs : leftTabs;
            var host = right ? inspectorView : workspace;
            long revision = -1;
            page.Draw = () =>
            {
                if (!page.Active || revision == window.EditDocument.Revision) return;
                revision = window.EditDocument.Revision;
                page.Body.Clear();
                draw(page.Body);
            };
            page.Tab = PanelTab("ExtensionTab-" + id, icon, title, () => OpenPage(page, right));
            page.Body.name = "ExtensionPage-" + id;
            page.Body.AddToClassList("gp-extension-page");
            page.Show(false);
            extraPages.Add(page);
            tabs.Insert(tabs.childCount - 1, page.Tab);
            host.Insert(host.childCount - 1, page.Body);
            return page;
        }

        public void OpenPage(ExtraPage page, bool right)
        {
            if (window.Panels != this) return;
            if (focused) ToggleFocus();
            if (outlineSide == (right ? 1 : -1)) outlineActive = false;
            if (right) rightExtra = page;
            else leftExtra = page;
            UpdatePanels();
        }
    }
}
#endif
