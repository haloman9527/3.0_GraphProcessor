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
    internal sealed class GraphShortcutController : IDisposable
    {
        private readonly BaseGraphWindow window;

        private readonly Action<KeyDownEvent> fallback;
        private readonly VisualElement root;
        private bool disposed;
        private VisualElement panelRoot;

        internal GraphShortcutController(BaseGraphWindow window, Action<KeyDownEvent> fallback)
        {
            this.window = window;
            this.fallback = fallback;
            root = window.rootVisualElement;
            root.RegisterCallback<KeyDownEvent>(DispatchShortcut, TrickleDown.TrickleDown);
            root.RegisterCallback<AttachToPanelEvent>(Attach);
            root.RegisterCallback<DetachFromPanelEvent>(Detach);
            BindPanel(root.panel?.visualTree);
        }

        private void Attach(AttachToPanelEvent evt) => BindPanel(evt.destinationPanel.visualTree);
        private void Detach(DetachFromPanelEvent evt) => BindPanel(null);

        private void BindPanel(VisualElement tree)
        {
            if (tree == panelRoot) return;
            panelRoot?.UnregisterCallback<KeyDownEvent>(OnPanelKey, TrickleDown.TrickleDown);
            panelRoot = tree;
            panelRoot?.RegisterCallback<KeyDownEvent>(OnPanelKey, TrickleDown.TrickleDown);
        }

        // 输入框提交或点击空白后，按键会直接发给面板根，绕开窗口内容树。
        private void OnPanelKey(KeyDownEvent evt)
        {
            if (evt.target != panelRoot && !(evt.target is IMGUIContainer host && !root.Contains(host) && EditorWindow.focusedWindow == window)) return;
            if (EditorWindow.focusedWindow != null && EditorWindow.focusedWindow != window) return;
            if (root.focusController?.focusedElement is VisualElement focus && focus != panelRoot &&
                focus != evt.target && focus != root && !root.Contains(focus)) return;
            HandleDocumentShortcut(evt);
        }

        public void Dispose()
        {
            disposed = true;
            BindPanel(null);
            root.UnregisterCallback<AttachToPanelEvent>(Attach);
            root.UnregisterCallback<DetachFromPanelEvent>(Detach);
            root.UnregisterCallback<KeyDownEvent>(DispatchShortcut, TrickleDown.TrickleDown);
        }

        // 文档快捷键在窗口捕获阶段处理，先于节点库、输入框和 IMGUI 的局部快捷键。
        private bool HandleDocumentShortcut(KeyDownEvent evt)
        {
            if (window.Context == null || !(evt.ctrlKey || evt.commandKey) || evt.altKey) return false;
            var key = evt.keyCode;
            if (key != KeyCode.S && key != KeyCode.Z && key != KeyCode.Y) return false;
            bool saveAs = key == KeyCode.S && evt.shiftKey;
            bool redo = key == KeyCode.Y || evt.shiftKey;
            evt.StopImmediatePropagation();
            var document = window.Context;
            void Run()
            {
                if (disposed || window.Context != document) return;
                if (saveAs) window.SaveAs();
                else if (key == KeyCode.S) window.SaveChanges();
                else window.NavigateHistory(redo);
            }

            // 延迟输入框在失焦时提交。等本次事件派发完再读取模型，避免保存上一个值。
            var focus = window.rootVisualElement.focusController?.focusedElement as VisualElement;
            for (var current = focus; current != null && current != window.rootVisualElement; current = current.parent)
            {
                if (!(current is IMGUIContainer) && !current.ClassListContains("unity-base-text-field")) continue;
                if (root.Contains(focus))
                {
                    root.focusable = true;
                    root.tabIndex = -1;
                    root.Focus();
                }
                window.rootVisualElement.schedule.Execute(Run);
                return true;
            }
            Run();
            return true;
        }

        private void DispatchShortcut(KeyDownEvent evt)
        {
            if (HandleDocumentShortcut(evt)) return;
            if (window.Context == null) return;
            if (window.Library.HandleLibraryShortcut(evt)) return;
            if (window.Panels.HelpVisible)
            {
                if (evt.keyCode == KeyCode.Escape || evt.keyCode == KeyCode.Return) window.Panels.CloseGraphHelp();
                evt.StopImmediatePropagation();
                return;
            }
            if (evt.target is IMGUIContainer) return;
            if (window.Preview.IsOpen && evt.keyCode == KeyCode.Escape)
            {
                window.Preview.ClosePreview();
                evt.StopImmediatePropagation();
                return;
            }
            if (evt.keyCode == KeyCode.Escape && evt.target is VisualElement grip && grip.ClassListContains("gp-scrub")) return;
            if (evt.keyCode == KeyCode.Escape && (window.Panels.Focused || window.Panels.OutlineVisible))
            {
                if (window.Panels.Focused) window.Panels.ToggleFocus(); else window.Panels.ToggleOutline(false);
                evt.StopImmediatePropagation();
                return;
            }
            for (var field = evt.target as VisualElement; field != null; field = field.parent)
                if (field is IMGUIContainer || field.ClassListContains("unity-base-text-field") || field.ClassListContains("gp-scrub")) return;
            if (evt.keyCode == KeyCode.Tab && !evt.shiftKey) { window.Panels.ToggleFocus(); evt.StopImmediatePropagation(); return; }
            if (evt.keyCode == KeyCode.F && !evt.ctrlKey && !evt.commandKey) { window.Panels.FitBlueprint(); evt.StopImmediatePropagation(); return; }
            if (evt.keyCode == KeyCode.Space && !evt.ctrlKey && !evt.commandKey && !evt.altKey)
            {
                window.GraphView.OpenNodeMenu();
                evt.StopImmediatePropagation();
                return;
            }
            if (evt.keyCode == KeyCode.F && (evt.ctrlKey || evt.commandKey))
            {
                window.Panels.FindNode();
                evt.StopImmediatePropagation();
                return;
            }
            if ((evt.ctrlKey || evt.commandKey) && evt.keyCode == KeyCode.D)
            {
                window.GraphView.DuplicateSelection();
                evt.StopImmediatePropagation();
                return;
            }
            fallback(evt);
        }

        internal static void HandleSelection(BaseGraphView view, KeyDownEvent evt)
        {
            if (evt.commandKey || evt.ctrlKey)
            {
                switch (evt.keyCode)
                {
                    case KeyCode.C:
                    {
                        view?.CopySelectionToClipboard();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.X:
                    {
                        view?.CutSelectionToClipboard();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.V:
                    {
                        view?.PasteClipboard();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.D:
                    {
                        view?.DuplicateSelection();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.Alpha1:
                    {
                        view?.AlignSelectionLeft();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.Alpha2:
                    {
                        view?.AlignSelectionRight();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.Alpha3:
                    {
                        view?.AlignSelectionTop();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.Alpha4:
                    {
                        view?.AlignSelectionBottom();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.Alpha5:
                    {
                        view?.DistributeSelectionHorizontal();
                        evt.StopImmediatePropagation();
                        break;
                    }
                    case KeyCode.Alpha6:
                    {
                        view?.DistributeSelectionVertical();
                        evt.StopImmediatePropagation();
                        break;
                    }
                }
            }
        }
    }
}
#endif
