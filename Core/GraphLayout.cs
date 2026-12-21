using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    public static class GraphLayout
    {
        // 用显式栈求强连通分量，环内节点同层，缩点后的有向图按最长路径分层。
        public static GraphEdit[] Arrange(BaseGraphProcessor graph, IEnumerable<long> selection = null)
        {
            var ids = (selection ?? graph.Nodes.Keys).Distinct().OrderBy(id => id).ToArray();
            if (ids.Length == 0) return Array.Empty<GraphEdit>();
            var next = ids.ToDictionary(id => id, id => new List<long>());
            var prev = ids.ToDictionary(id => id, id => new List<long>());
            foreach (var edge in graph.Connections)
            {
                if (!next.ContainsKey(edge.FromNodeID) || !next.ContainsKey(edge.ToNodeID)) continue;
                next[edge.FromNodeID].Add(edge.ToNodeID);
                prev[edge.ToNodeID].Add(edge.FromNodeID);
            }
            var finish = new Stack<long>();
            var seen = new HashSet<long>();
            var dfs = new Stack<(long id, bool done)>();
            foreach (var root in ids)
            {
                dfs.Push((root, false));
                while (dfs.Count > 0)
                {
                    var (id, done) = dfs.Pop();
                    if (done) { finish.Push(id); continue; }
                    if (!seen.Add(id)) continue;
                    dfs.Push((id, true));
                    foreach (var child in next[id]) dfs.Push((child, false));
                }
            }
            var components = new Dictionary<long,int>();
            var stack = new Stack<long>();
            int count = 0;
            foreach (var root in finish)
            {
                if (components.ContainsKey(root)) continue;
                stack.Push(root);
                while (stack.Count > 0)
                {
                    var id = stack.Pop();
                    if (components.ContainsKey(id)) continue;
                    components.Add(id, count);
                    foreach (var parent in prev[id]) stack.Push(parent);
                }
                count++;
            }
            var level = new int[count];
            foreach (var group in ids.GroupBy(id => components[id]).OrderBy(g => g.Key))
                foreach (var id in group)
                    foreach (var child in next[id])
                        if (components[child] != group.Key) level[components[child]] = Math.Max(level[components[child]], level[group.Key] + 1);

            var x = ids.Min(id => graph.Nodes[id].Position.x);
            var y = ids.Min(id => graph.Nodes[id].Position.y);
            var rows = new int[count];
            var moves = new List<GraphEdit>();
            foreach (var id in ids)
            {
                int column = level[components[id]];
                var pos = new InternalVector2Int(checked(x + column * 300), checked(y + rows[column]++ * 180));
                if (pos != graph.Nodes[id].Position) moves.Add(GraphEdit.Move(graph.Nodes[id], pos));
            }
            return moves.ToArray();
        }
    }
}
