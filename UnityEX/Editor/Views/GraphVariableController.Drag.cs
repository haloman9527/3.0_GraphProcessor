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
    internal sealed partial class GraphVariableController
    {
        private const string DragVariableKey = "Atom.GraphProcessor.Variable";

        private void BindVariableDrag(VisualElement handle, GraphVariable item)
        {
            Vector2? start = null;
            handle.RegisterCallback<MouseDownEvent>(e =>
            {
                if (e.button != 0 || e.clickCount != 1) return;
                start = e.mousePosition;
                handle.CaptureMouse();
                handle.parent.Focus();
            });
            handle.RegisterCallback<MouseUpEvent>(_ => { start = null; handle.ReleaseMouse(); });
            handle.RegisterCallback<MouseCaptureOutEvent>(_ => start = null);
            handle.RegisterCallback<MouseMoveEvent>(e =>
            {
                if (start == null || (e.pressedButtons & 1) == 0 || Vector2.Distance(start.Value, e.mousePosition) < 5) return;
                handle.ReleaseMouse();
                start = null;
                DragAndDrop.PrepareStartDrag();
                DragAndDrop.SetGenericData(DragVariableKey, (window.Context.Session, item.id));
                DragAndDrop.StartDrag(item.name);
                e.StopPropagation();
            });
        }

        private GraphVariable DraggedVariable() => DragAndDrop.GetGenericData(DragVariableKey) is ValueTuple<GraphEditSession, string> payload &&
            payload.Item1 == window.Context.Session ? FindVariable(payload.Item2) : null;

        private static PortProcessor VariableTarget(IEventHandler target) =>
            (target as BasePortView ?? (target as VisualElement)?.GetFirstAncestorOfType<BasePortView>())?.ViewModel;

        internal static bool CanDropVariable(GraphVariable item, PortProcessor port, bool alt) => port == null
            ? !alt || !item.readOnly
            : !port.IsExecution && port.IsActive && VariableMatches(item, port) &&
              (port.Capacity != BasePort.Capacity.Single || port.Connections.Count == 0) &&
              (port.Direction.IsInput() || !item.readOnly);

        private static bool VariableMatches(GraphVariable item, PortProcessor port)
        {
            if (port.IsWildcard) return port.PortType == typeof(object) || port.PortType == item.ValueType;
            var registry = PortConverterRegistry.For(port.Owner?.Owner);
            return port.Direction.IsInput() ? registry.Resolve(item.ValueType, port.PortType).CanConnect
                : registry.Resolve(port.PortType, item.ValueType).CanConnect;
        }

        private void DragVariable(DragUpdatedEvent e)
        {
            var item = DraggedVariable();
            if (item == null) return;
            DragAndDrop.visualMode = CanDropVariable(item, VariableTarget(e.target), e.altKey) ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
            e.StopImmediatePropagation();
        }

        private void DropVariable(DragPerformEvent e)
        {
            var item = DraggedVariable();
            if (item == null) return;
            e.StopImmediatePropagation();
            var port = VariableTarget(e.target);
            if (!CanDropVariable(item, port, e.altKey)) return;
            DragAndDrop.AcceptDrag();
            var point = e.mousePosition;
            if (port != null || e.altKey || e.ctrlKey || e.commandKey || item.readOnly)
            {
                PlaceVariable(item, port != null ? !port.Direction.IsInput() : e.altKey, point, port);
                return;
            }
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Get · 读取变量"), false, () => PlaceVariable(item, false, point));
            menu.AddItem(new GUIContent("Set · 写入变量"), false, () => PlaceVariable(item, true, point));
            menu.ShowAsContext();
        }

        private InternalVector2Int BesidePort(PortProcessor port)
        {
            var node = port.Owner;
            var view = window.GraphView.GetNodeView(node.ID);
            var width = view != null && view.layout.width > 0 ? Mathf.CeilToInt(view.layout.width) : 225;
            return new InternalVector2Int(node.Position.x + (port.Direction.IsInput() ? -300 : width + 75), node.Position.y);
        }

        private void PlaceVariable(GraphVariable item, bool write, Vector2 point, PortProcessor port = null)
        {
            var active = FindVariable(item.id);
            if (active == null) return;
            var position = port == null ? window.GraphView.contentViewContainer.WorldToLocal(point).ToInternalVector2Int() : BesidePort(port);
            CreateVariableAt(active, write, position, port);
        }

        internal bool CreateVariableAt(GraphVariable active, bool write, InternalVector2Int position, PortProcessor port)
        {
            return TryVariableEdit(() =>
            {
                var node = GraphVariables.Create(window.Context.Session, active, write, position, port);
                var view = window.GraphView.GetNodeView(node.ID);
                if (view == null) return;
                window.GraphView.ClearSelection();
                window.GraphView.AddToSelection(view);
                window.RefreshInspectorPanel();
            });
        }

        internal static bool CanPromote(PortProcessor port) => port != null && GraphCapabilities.AllowsVariables(port.Owner?.Owner) && port.ValueMode == PortValueMode.InputDefault &&
            port.Direction.IsInput() && port.Connections.Count == 0 && port.BoundParameter != null && GraphVariables.KindOf(port.PortType).HasValue;

        internal void PromoteVariable(PortProcessor port)
        {
            if (!CanPromote(port) || port.Owner?.Owner != window.GraphProcessor) return;
            TryVariableEdit(() =>
            {
                var item = DraftVariable(GraphVariables.KindOf(port.PortType).Value, port.DisplayName ?? port.Name);
                item.Value = port.BoundParameter.Read(port.Owner.Model);
                GraphVariables.Create(window.Context.Session, item, false, BesidePort(port), port);
                RevealVariable(item);
                SelectVariable(item.id);
            });
        }
    }
}
#endif
