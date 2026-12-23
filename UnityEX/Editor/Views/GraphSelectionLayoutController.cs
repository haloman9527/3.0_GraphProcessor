#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Atom.GraphProcessor.Editors
{
    // 画布快捷键与菜单共用选区规则。一次排版只写入一条历史记录。
    internal sealed class GraphSelectionLayoutController
    {
        private readonly BaseGraphView view;
        internal GraphSelectionLayoutController(BaseGraphView view) => this.view = view;

        internal bool HasSelection(int count)
        {
            foreach (var item in view.selection)
                if (item is IGraphElementView element && element.V is IGraphElementProcessor_Scope && --count == 0) return true;
            return false;
        }

        private List<IGraphElementProcessor_Scope> Selected()
        {
            var scopes = new List<IGraphElementProcessor_Scope>(view.selection.Count);
            foreach (var item in view.selection)
                if (item is IGraphElementView element && element.V is IGraphElementProcessor_Scope scope) scopes.Add(scope);
            return scopes;
        }

        internal void Align(bool horizontal, bool maximum) => Arrange(horizontal, maximum, false);
        internal void Distribute(bool horizontal) => Arrange(horizontal, false, true);

        private void Arrange(bool horizontal, bool maximum, bool distribute)
        {
            var scopes = Selected();
            if (scopes.Count < (distribute ? 3 : 2)) return;
            int Coordinate(IGraphElementProcessor_Scope scope) => horizontal ? scope.Position.x : scope.Position.y;
            var first = Coordinate(scopes[0]);
            var last = first;
            foreach (var scope in scopes)
            {
                first = Mathf.Min(first, Coordinate(scope));
                last = Mathf.Max(last, Coordinate(scope));
            }
            if (distribute)
            {
                if (first == last) return;
                scopes.Sort((a, b) => Coordinate(a).CompareTo(Coordinate(b)));
            }
            var step = (last - (float)first) / (scopes.Count - 1);
            var moves = new Dictionary<IGraphElementProcessor_Scope, Rect>(scopes.Count);
            int margin = distribute ? 1 : 0;
            for (int index = margin; index < scopes.Count - margin; index++)
            {
                var position = scopes[index].Position;
                int value = distribute ? Mathf.RoundToInt(first + index * step) : maximum ? last : first;
                if (horizontal) position.x = value;
                else position.y = value;
                AddMoveIfChanged(moves, scopes[index], position);
            }
            if (moves.Count != 0) view.Context.Do(new MoveElementsCommand(moves));
        }

        private static void AddMoveIfChanged(Dictionary<IGraphElementProcessor_Scope, Rect> dict, IGraphElementProcessor_Scope scope, InternalVector2Int newPosition)
        {
            newPosition = SnapPosition(newPosition);
            if (scope.Position == newPosition)
                return;

            if (scope is StickyNoteProcessor note)
            {
                dict[scope] = new Rect(newPosition.ToVector2(), note.Size.ToVector2());
                return;
            }

            dict[scope] = new Rect(newPosition.ToVector2(), Vector2.zero);
        }

        internal static InternalVector2Int SnapPosition(InternalVector2Int position)
        {
            if (!GraphProcessorEditorSettings.GridSnapActive.Value)
                return position;

            var snap = GraphProcessorEditorSettings.GridSnapSize.Value;
            if (snap <= 1)
                return position;

            var x = Mathf.RoundToInt(position.x / (float)snap) * snap;
            var y = Mathf.RoundToInt(position.y / (float)snap) * snap;
            return new InternalVector2Int(x, y);
        }
    }
}
#endif
