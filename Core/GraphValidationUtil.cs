using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    public sealed class GraphValidationResult
    {
        private readonly List<string> m_Messages = new List<string>(16);

        public IReadOnlyList<string> Messages => m_Messages;
        public bool HasIssues => m_Messages.Count > 0;

        internal readonly Dictionary<string, (string node, string port)> Targets = new Dictionary<string, (string, string)>();
        public void Add(string message, long node, string port = null)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            Targets[message] = (GraphWorkflow.Id(node), port);
            Add(message);
        }

        public void Add(string message)
        {
            if (!string.IsNullOrWhiteSpace(message))
                m_Messages.Add(message);
        }
    }

    public static class GraphValidationUtil
    {
        internal static bool ValidScale(float value) => value > 0 && !float.IsInfinity(value);
        internal static bool ValidColor(InternalColor color)
        {
            static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
            return Finite(color.r) && Finite(color.g) && Finite(color.b) && Finite(color.a);
        }

        public static GraphValidationResult Validate(Graph graph)
        {
            var result = new GraphValidationResult();
            if (graph == null)
            {
                result.Add("[InvalidGraph] Graph is null.");
                return result;
            }

            if (graph.data == null) result.Add("[MissingGraph] 图业务数据缺失。");
            if (!ValidScale(graph.zoom))
            {
                result.Add("[InvalidGraph] 缩放比例必须是有限正数。");
            }

            CheckList(graph.nodes, result, "nodes");
            CheckList(graph.connections, result, "connections");
            CheckList(graph.groups, result, "groups");
            CheckList(graph.notes, result, "notes");
            CheckList(graph.variables, result, "variables");
            GraphVariables.Validate(graph, result);

            var nodeIds = ValidateNodes(graph, result);
            ValidateConnections(graph, nodeIds, result);
            ValidateGroups(graph, nodeIds, result);
            ValidateStickyNotes(graph, result);

            return result;
        }

        private static void CheckList<T>(List<T> list, GraphValidationResult result, string name)
        {
            if (list != null)
                return;

            result.Add($"[InvalidGraph] {name} was null.");
        }

        private static HashSet<long> ValidateNodes(Graph graph, GraphValidationResult result)
        {
            var nodeIds = new HashSet<long>(graph.nodes?.Count ?? 0);
            if (graph.nodes == null)
                return nodeIds;

            for (var i = 0; i < graph.nodes.Count; i++)
            {
                var node = graph.nodes[i];
                if (node == null)
                {
                    result.Add($"[MissingNode] Null node at index {i}.");
                    continue;
                }

                if (node.data == null) result.Add($"[MissingNode] #{node.id} 业务数据缺失。", node.id);
                if (!nodeIds.Add(node.id))
                {
                    result.Add($"[DuplicateNode] Node id={node.id} duplicated.");
                }
            }

            return nodeIds;
        }

        private static void ValidateConnections(Graph graph, HashSet<long> nodeIds, GraphValidationResult result)
        {
            if (graph.connections == null)
                return;

            var connectionIds = new HashSet<long>(graph.connections.Count);
            var connectionKeys = new HashSet<(long, string, long, string)>(graph.connections.Count);
            for (var i = 0; i < graph.connections.Count; i++)
            {
                var connection = graph.connections[i];
                if (connection == null)
                {
                    result.Add($"[MissingConnection] Null connection at index {i}.");
                    continue;
                }

                if (connection.id <= 0 || !connectionIds.Add(connection.id))
                    result.Add($"[InvalidConnectionId] 连线 ID 无效或重复，#{connection.id}。");
                if (connection.data == null && (!string.IsNullOrEmpty(connection.typeKey) || connection.schemaVersion != 0))
                    result.Add($"[MissingConnectionData] 连线 #{connection.id} 缺少业务数据。");
                if (string.IsNullOrEmpty(connection.fromPort) || string.IsNullOrEmpty(connection.toPort) ||
                    !nodeIds.Contains(connection.fromNode) || !nodeIds.Contains(connection.toNode))
                {
                    result.Add($"[MissingConnection] Missing endpoint for {connection.fromNode}:{connection.fromPort}->{connection.toNode}:{connection.toPort}.");
                    continue;
                }

                var key = (connection.fromNode, connection.fromPort, connection.toNode, connection.toPort);
                if (!connectionKeys.Add(key))
                {
                    result.Add($"[DuplicateConnection] Duplicate edge {key}.");
                }
            }
        }

        private static void ValidateGroups(Graph graph, HashSet<long> nodeIds, GraphValidationResult result)
        {
            if (graph.groups == null)
                return;

            var groupIds = new HashSet<long>();
            var groupedNodeIds = new HashSet<long>();
            for (var i = 0; i < graph.groups.Count; i++)
            {
                var group = graph.groups[i];
                if (group == null)
                {
                    result.Add($"[MissingGroup] Null group at index {i}.");
                    continue;
                }

                if (!ValidColor(group.backgroundColor)) result.Add($"[InvalidGroup] 分组 #{group.id} 颜色无效。");
                if (!groupIds.Add(group.id))
                {
                    result.Add($"[DuplicateGroup] Group id={group.id} duplicated.");
                    continue;
                }

                if (group.nodes == null)
                {
                    result.Add($"[InvalidGroup] Group id={group.id} nodes list was null.");
                    continue;
                }

                var localNodeIds = new HashSet<long>();
                for (var j = 0; j < group.nodes.Count; j++)
                {
                    var nodeId = group.nodes[j];
                    if (!nodeIds.Contains(nodeId))
                    {
                        result.Add($"[InvalidGroup] Group id={group.id} contains missing node {nodeId}.");
                        continue;
                    }

                    if (!localNodeIds.Add(nodeId))
                    {
                        result.Add($"[InvalidGroup] Group id={group.id} contains duplicated node {nodeId}.");
                        continue;
                    }

                    if (!groupedNodeIds.Add(nodeId))
                    {
                        result.Add($"[InvalidGroup] Node id={nodeId} belongs to multiple groups.");
                    }
                }
            }
        }

        private static void ValidateStickyNotes(Graph graph, GraphValidationResult result)
        {
            if (graph.notes == null)
                return;

            var ids = new HashSet<long>();
            for (var i = 0; i < graph.notes.Count; i++)
            {
                var note = graph.notes[i];
                if (note == null)
                {
                    result.Add($"[MissingNote] Null note at index {i}.");
                    continue;
                }

                if (!ids.Add(note.id))
                {
                    result.Add($"[DuplicateNote] Note id={note.id} duplicated.");
                }
            }
        }
    }
}
