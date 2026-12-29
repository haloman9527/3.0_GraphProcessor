#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    internal sealed partial class GraphPanelController : IGraphPanelHost
    {
        private readonly List<ExtraPage> extraPages = new List<ExtraPage>();
        internal sealed class ExtraPage
        {
            internal Button Tab, Toggle;
            internal readonly ScrollView Body = new ScrollView { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            internal Action Draw;
            internal bool Open, Active;
            internal void Show(bool open, bool visible)
            {
                Open = open;
                Active = visible;
                Toggle?.EnableInClassList("gp-active", open);
                if (visible) Draw();
            }
        }

        public ExtraPage AddPage(string id, string title, string icon, bool right, Action<VisualElement> draw)
        {
            var page = new ExtraPage();
            long revision = -1;
            page.Draw = () =>
            {
                if (!page.Active || revision == window.EditDocument.Revision) return;
                revision = window.EditDocument.Revision;
                page.Body.Clear();
                draw(page.Body);
            };
            page.Tab = PanelTab("ExtensionTab-" + id, icon, title, () => OpenPage(page));
            page.Body.name = "ExtensionPage-" + id;
            page.Body.AddToClassList("gp-extension-page");
            page.Body.style.display = DisplayStyle.None;
            extraPages.Add(page);
            RegisterPage(page.Tab, page.Body, right);
            return page;
        }

        public void TogglePage(ExtraPage page)
        {
            if (window.Panels != this) return;
            if (window.IsProjection && !page.Active) OpenPage(page);
            else Toggle(page.Tab);
        }

        private void OpenPage(ExtraPage page)
        {
            if (window.Panels != this) return;
            Select(page.Tab);
        }
    }
}
#endif
