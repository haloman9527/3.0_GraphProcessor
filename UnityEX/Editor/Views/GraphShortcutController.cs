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
        private readonly GraphEditorElement window;

        private readonly Action<KeyDownEvent> fallback;
        private readonly VisualElement root;
        private bool disposed;
        private VisualElement panelRoot;

        internal GraphShortcutController(GraphEditorElement window, Action<KeyDownEvent> fallback)
        {
            this.window = window;
            this.fallback = fallback;
            root = window;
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
            if (!(evt.target is VisualElement target)) return;
            // 面板根收到按键时，先按焦点找到唯一所属图，避免宿主或同窗其他图代为撤销。
            if (target == panelRoot || target is IMGUIContainer && target.parent == panelRoot)
            {
                var focused = root.focusController?.focusedElement as VisualElement;
                var owner = focused as GraphEditorElement ?? focused?.GetFirstAncestorOfType<GraphEditorElement>();
                if (owner != null)
                {
                    if (owner == window) HandleDocumentShortcut(evt);
                    return;
                }
            }
            if (!window.Standalone) return;
            // 独立窗口还接收宿主自己的输入框事件。其他嵌入图由各自的根处理。
            if (target is GraphEditorElement || target.GetFirstAncestorOfType<GraphEditorElement>() != null) return;
            if (root.parent != null && (target == root.parent || root.parent.Contains(target)))
            {
                HandleDocumentShortcut(evt);
                return;
            }
            if (target != panelRoot && !(target is IMGUIContainer && EditorWindow.focusedWindow?.rootVisualElement.panel == root.panel)) return;
            // 面板根本身即为派发目标时，以该面板为准。IMGUI 的跨窗口检查已在上方完成。
            if (root.focusController?.focusedElement is VisualElement focus && focus != panelRoot &&
                focus != target && focus != root && !root.Contains(focus)) return;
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
            if (window.IsReadOnlyProjection) return false;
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
            var focus = window.focusController?.focusedElement as VisualElement;
            for (var current = focus; current != null && current != window; current = current.parent)
            {
                if (!(current is IMGUIContainer) && !current.ClassListContains("unity-base-text-field")) continue;
                if (root.Contains(focus))
                {
                    root.focusable = true;
                    root.tabIndex = -1;
                    root.Focus();
                }
                window.schedule.Execute(Run);
                return true;
            }
            Run();
            return true;
        }

        private void DispatchShortcut(KeyDownEvent evt)
        {
            if (evt.target is VisualElement target)
            {
                var owner = target as GraphEditorElement ?? target.GetFirstAncestorOfType<GraphEditorElement>();
                if (owner != window) return;
            }
            if (window.IsReadOnlyProjection)
            {
                if (evt.actionKey || evt.keyCode == KeyCode.Delete || evt.keyCode == KeyCode.Backspace ||
                    evt.keyCode == KeyCode.Space) evt.StopImmediatePropagation();
                return;
            }
            if (HandleDocumentShortcut(evt)) return;
            if (window.Context == null) return;
            if (window.Library?.HandleLibraryShortcut(evt) == true) return;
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
            if (evt.keyCode == KeyCode.Escape && window.Panels.OutlineVisible)
            {
                window.Panels.ToggleOutline(false);
                evt.StopImmediatePropagation();
                return;
            }
            for (var field = evt.target as VisualElement; field != null; field = field.parent)
                if (field is IMGUIContainer || field.ClassListContains("unity-base-text-field") || field.ClassListContains("gp-scrub")) return;
            if (evt.keyCode == KeyCode.F && !evt.ctrlKey && !evt.commandKey) { window.Panels.FitBlueprint(); evt.StopImmediatePropagation(); return; }
            if (window.CanCreateNode && evt.keyCode == KeyCode.Space && !evt.ctrlKey && !evt.commandKey && !evt.altKey)
            {
                window.GraphView.OpenNodeMenu();
                evt.StopImmediatePropagation();
                return;
            }
            if (window.HasOutline && evt.keyCode == KeyCode.F && (evt.ctrlKey || evt.commandKey))
            {
                window.Panels.FindNode();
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
