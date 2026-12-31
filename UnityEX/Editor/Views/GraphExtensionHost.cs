#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Entry = Atom.GraphProcessor.Editors.GraphEditorExtensions.Entry;

namespace Atom.GraphProcessor.Editors
{
    internal sealed class GraphExtensionHost : IDisposable
    {
        private readonly GraphEditorElement window;
        private readonly IGraphPanelHost panels;
        private readonly GraphEditDocument document;
        private readonly List<(Entry entry, Button button, GraphPanelController.ExtraPage page)> items = new();
        private bool disposed;
        private bool Current => !disposed && !window.IsDisposed && window.EditDocument == document && !document.IsClosed;
        private bool Ready => Current && !document.Session.IsEditing && !document.Session.IsApplying && !document.Session.IsFaulted;

        internal GraphExtensionHost(GraphEditorElement window, IGraphPanelHost panels)
        {
            this.window = window;
            this.panels = panels;
            document = window.EditDocument;
            foreach (var entry in GraphEditorExtensions.For(document.Graph))
            {
                var page = entry.Draw == null ? null : panels.AddPage(entry.Id, entry.Title, entry.Icon, entry.Right, body =>
                {
                    if (!Current || entry.Removed) return;
                    try { entry.Draw(window, body); }
                    catch (Exception ex)
                    {
                        body.Clear();
                        body.Add(new Label(ex.GetBaseException().Message) { enableRichText = false });
                    }
                });
                Button button = null;
                if (entry.Toolbar && window.HasToolbar)
                {
                    button = BlueprintArt.ActionButton("Extension-" + entry.Id, entry.Icon, entry.Title,
                        () => Invoke(entry, page), 41 + 13 * entry.Title.Length);
                    button.AddToClassList("gp-extension-action");
                    if (page != null) page.Toggle = button;
                    window.ToolbarLeft.Add(button);
                }
                items.Add((entry, button, page));
            }
            Refresh();
        }

        private bool Enabled(Entry entry)
        {
            if (!Current || entry.Removed) return false;
            try { return entry.Draw != null || Ready && (entry.Enabled?.Invoke(window) ?? true); }
            catch (Exception) { return false; }
        }

        private void Run(Action action)
        {
            if (!Current) return;
            try { action(); }
            catch (Exception ex) { if (Current) window.ShowNotification(new GUIContent(ex.GetBaseException().Message)); }
        }

        private void Invoke(Entry entry, GraphPanelController.ExtraPage page)
        {
            if (!Enabled(entry)) return;
            Run(() =>
            {
                if (page != null) panels.TogglePage(page);
                else entry.Execute(window);
            });
            Refresh();
        }

        internal void Refresh()
        {
            if (!Current) return;
            foreach (var (entry, button, page) in items)
            {
                if (Ready && page?.Active == true) page.Draw();
                if (button == null) continue;
                button.SetEnabled(Enabled(entry));
            }
        }

        internal void AppendMenu(GenericMenu menu)
        {
            void Item(string label, bool enabled, bool active, Action action)
            {
                var title = new GUIContent(label);
                if (enabled) menu.AddItem(title, active, () => Run(action));
                else menu.AddDisabledItem(title);
            }
            foreach (var (entry, _, page) in items)
                Item("扩展/" + entry.Title, Enabled(entry), page?.Open == true, () => Invoke(entry, page));
            var formats = document.Graph?.NodeDefinitions?.Formats;
            if (formats == null) return;
            foreach (var format in formats.Entries)
            {
                if (format.CanImport) Item("导入/" + format.Title + "…", Ready, false, () => Exchange(format, true));
                if (format.CanExport) Item("导出/" + format.Title + "…", Ready, false, () => Exchange(format, false));
            }
        }

        private void Exchange(GraphExchangeFormats.Format format, bool import)
        {
            if (!Ready) return;
            var path = import ? EditorUtility.OpenFilePanel("导入" + format.Title, "", format.Extension)
                : EditorUtility.SaveFilePanel("导出" + format.Title, "", format.Title, format.Extension);
            if (!Ready || string.IsNullOrEmpty(path)) return;
            if (!string.Equals(Path.GetExtension(path), "." + format.Extension, StringComparison.OrdinalIgnoreCase))
                throw new FormatException("请选择 ." + format.Extension + " 文件。");
            var utf8 = new UTF8Encoding(false, true);
            if (import) window.PreviewImport(format.Id, File.ReadAllText(path, utf8));
            else File.WriteAllText(path, GraphExchangeFormats.Export(document.Graph, format.Id), utf8);
        }

        public void Dispose()
        {
            disposed = true;
            items.Clear();
        }
    }
}
#endif
