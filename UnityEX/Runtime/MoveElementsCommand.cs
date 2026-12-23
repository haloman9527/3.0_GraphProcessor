using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace Atom.GraphProcessor
{
    // Unity 画布从 Rect 提交混合选区。其他前端可以直接使用 GraphEdit.Move。
    public class MoveElementsCommand : GraphCommand
    {
        internal override bool RecordsChanges => true;
        public override BaseGraphProcessor Target { get; }
        private readonly GraphEditCommand nodes;
        private Dictionary<IGraphElementProcessor_Scope, Rect> oldPos;
        private Dictionary<IGraphElementProcessor_Scope, Rect> newPos;

        public MoveElementsCommand(Dictionary<IGraphElementProcessor_Scope, Rect> newPos)
        {
            this.newPos = new Dictionary<IGraphElementProcessor_Scope, Rect>();
            var edits = new List<GraphEdit>();
            foreach (var pair in newPos)
            {
                Target ??= pair.Key switch
                {
                    BaseNodeProcessor n => n.Owner,
                    GroupProcessor g => g.Owner,
                    StickyNoteProcessor s => s.Owner,
                    _ => null
                };
                if (!GraphCommandResults.Active(Target, pair.Key)) throw new ArgumentException("移动项不属于同一张图。");
                if (!(pair.Key is BaseNodeProcessor node)) { this.newPos.Add(pair.Key, pair.Value); continue; }
                edits.Add(GraphEdit.Move(node, pair.Value.position.ToInternalVector2Int()));
            }
            if (edits.Count > 0) nodes = new GraphEditCommand(Target, edits);
        }

        public override string Description { get; }

        internal override CommandResult ExecuteCore()
        {
            if (newPos.Keys.Any(item => !GraphCommandResults.Active(Target, item))) return GraphCommandResults.Failure("移动项已失效。");
            if (nodes != null)
            {
                var result = nodes.ExecuteCore();
                if (result.IsFailure) return result;
            }
            if (oldPos == null)
                oldPos = new Dictionary<IGraphElementProcessor_Scope, Rect>();
            else
                oldPos.Clear();

            foreach (var pair in newPos)
            {
                switch (pair.Key)
                {
                    case StickyNoteProcessor note:
                    {
                        var rect = new Rect(note.Position.ToVector2(), note.Size.ToVector2());
                        oldPos[pair.Key] = rect;
                        note.Position = pair.Value.position.ToInternalVector2Int();
                        note.Size = pair.Value.size.ToInternalVector2Int();
                        break;
                    }
                    default:
                    {
                        var rect = new Rect(pair.Key.Position.ToVector2(), Vector2.zero);
                        oldPos[pair.Key] = rect;
                        pair.Key.Position = pair.Value.position.ToInternalVector2Int();
                        break;
                    }
                }
            }

            return CommandResult.Success();
        }

        internal override CommandResult UndoCore()
        {
            foreach (var pair in oldPos)
            {
                switch (pair.Key)
                {
                    case StickyNoteProcessor note:
                    {
                        note.Position = pair.Value.position.ToInternalVector2Int();
                        note.Size = pair.Value.size.ToInternalVector2Int();
                        break;
                    }
                    default:
                    {
                        pair.Key.Position = pair.Value.position.ToInternalVector2Int();
                        break;
                    }
                }
            }

            return nodes?.UndoCore() ?? CommandResult.Success();
        }
    }
}
