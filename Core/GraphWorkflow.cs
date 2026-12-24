using System;
using System.Collections.Generic;
using System.Globalization;

namespace Atom.GraphProcessor
{
    // 节点 ID 一律输出十进制字符串，避免 JavaScript 舍入 64 位整数。
    [Serializable]
    public sealed class GraphIssue
    {
        public string code;
        public string message;
        public string node;
        public string port;
    }

    [Serializable]
    public sealed class GraphPortInfo
    {
        public string name;
        public string direction;
        public string type;
        public string capacity;
        public string valueMode, parameter;
        public bool execution;
        public bool active, wildcard, dynamicPort, instancePort, hideLabel;
        public string displayName, description;
        public int connections;
    }

    [Serializable]
    public sealed class GraphNodeInfo
    {
        public string id;
        public string type;
        public string title;
        public int x, y;
        public Dictionary<string,object> parameters;
        public List<GraphPortInfo> ports = new List<GraphPortInfo>();
    }

    [Serializable]
    public sealed class GraphLinkInfo
    {
        public string id;
        public string from;
        public string fromPort;
        public string to;
        public string toPort;
    }

    [Serializable]
    public sealed class GraphReport
    {
        public string graphType;
        // 报告只在进程内保留快照，差异结果按字段输出变化。
        internal Dictionary<(string scope, string id), Dictionary<string, object>> business;
        internal GraphFieldComparison compareField;
        internal void Capture(string scope, string id, object model, GraphNodeRegistry.Definition definition = null)
        {
            if (model == null) return;
            Dictionary<string,object> fields = null;
            foreach (var field in GraphRuntimeUtil.BusinessFields(model.GetType()))
            {
                var name = field.Name;
                if (name.StartsWith("<", StringComparison.Ordinal) && name.EndsWith(">k__BackingField", StringComparison.Ordinal))
                    name = name.Substring(1, name.IndexOf('>') - 1);
                if (definition?.EditableMembers.Contains(name) == true) continue;
                fields ??= new Dictionary<string,object>();
                if (fields.ContainsKey(name)) name = field.DeclaringType.FullName + "." + name;
                fields.Add(name, GraphRuntimeUtil.CloneValue(field.GetValue(model)));
            }
            if (fields != null) (business ??= new Dictionary<(string, string), Dictionary<string,object>>())[(scope, id)] = fields;
        }
        public int nodeCount;
        public int connectionCount;
        public int activeConnectionCount;
        public List<GraphIssue> issues = new List<GraphIssue>();
        // 警告单独记录，不影响 IsValid 和首条错误的位置。
        public List<GraphIssue> warnings = new List<GraphIssue>();
        public void Warn(string code, string message, string node = null, string port = null) =>
            warnings.Add(new GraphIssue { code = code, message = message, node = node, port = port });
        public List<GraphNodeInfo> nodes;
        public List<GraphVariable> variables;
        public List<GraphDocumentV3.Frame> groups;
        public List<GraphDocumentV3.Note> notes;
        public List<GraphLinkInfo> connections;
        public bool IsValid => issues.Count == 0;

        public void Error(string code, string message, string node = null, string port = null)
        {
            issues.Add(new GraphIssue { code = code, message = message, node = node, port = port });
        }
    }

    // 业务规则只在结构检查通过后运行。
    public delegate void GraphValidator(BaseGraphProcessor graph, GraphReport report);

    public static class GraphWorkflow
    {
        public static GraphReport Validate(this BaseGraphProcessor graph, bool includeTopology = false)
        {
            var report = Inspect(graph, includeTopology);
            if (report.IsValid && GraphCapabilities.Get<GraphValidator>(graph) is GraphValidator validator)
            {
                var findings = new GraphReport();
                validator(graph.ValidationCopy(), findings);
                report.issues.AddRange(findings.issues);
                report.warnings.AddRange(findings.warnings);
            }
            return report;
        }

        public static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

        public static GraphNodeInfo Describe(BaseNodeProcessor node)
        {
            var result = new GraphNodeInfo { id = Id(node.ID), type = node.ModelType.FullName, title = node.Title };
            result.x = node.Record.position.x;
            result.y = node.Record.position.y;
            var entry = node.Definition ?? node.Owner?.NodeDefinitions?.Find(node.ModelType);
            if (entry != null)
            {
                result.type = entry.Key;
                result.parameters = new Dictionary<string,object>();
                foreach (var p in entry.Parameters.Values) result.parameters.Add(p.Name, GraphRuntimeUtil.CloneValue(p.Read(node.Model)));
            }
            GraphCapabilities.Rule(node.Owner, node.Model)?.Describe?.Invoke(node.Model, result);
            foreach (var port in node.Ports.Values)
            {
                result.ports.Add(new GraphPortInfo
                {
                    name = port.Name,
                    instancePort = port.Origin == PortOrigin.Instance,
                    displayName = port.DisplayName, hideLabel = port.HideLabel, description = port.Description,
                    type = port.IsPlaceholder ? port.TypeKey : port.PortType.FullName,
                    direction = port.Direction.IsInput() ? "input" : "output",
                    capacity = port.Capacity == BasePort.Capacity.Single ? "single" : "multi",
                    valueMode = port.ValueMode.ToString(),
                    parameter = port.ParameterName,
                    execution = port.IsExecution,
                    active = port.IsActive, wildcard = port.IsWildcard, dynamicPort = port.IsDynamicPort,
                    connections = port.Connections.Count
                });
            }
            if (node.Record.ports?.Count > 0)
            {
                var order = new Dictionary<string, int>();
                foreach (var port in node.Record.ports)
                    if (port?.id != null) order[port.id] = order.Count;
                result.ports.Sort((a, b) => a.dynamicPort && b.dynamicPort && order.TryGetValue(a.name, out int x) && order.TryGetValue(b.name, out int y)
                    ? x.CompareTo(y) : a.dynamicPort != b.dynamicPort ? a.dynamicPort.CompareTo(b.dynamicPort) : string.CompareOrdinal(a.name, b.name));
            }
            else result.ports.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return result;
        }

        // 只读分析现有处理器。加载时可能修整数据，资产调用方应先创建工作副本。
        public static GraphReport Inspect(BaseGraphProcessor graph, bool includeTopology = true)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            var report = new GraphReport
            {
                graphType = graph.ModelType.FullName,
                nodeCount = graph.Nodes.Count,
                connectionCount = graph.Model.connections.Count,
                activeConnectionCount = 0
            };
            foreach (var edge in graph.Connections) if (edge.IsActive) report.activeConnectionCount++;
            var seen = new HashSet<string>();
            void Record(string message, string node = null, string port = null)
            {
                if (!seen.Add(message)) return;
                var end = message.IndexOf(']');
                var code = message.StartsWith("[", StringComparison.Ordinal) && end > 1
                    ? message.Substring(1, end - 1) : "InvalidGraph";
                report.Error(code, message, node, port);
            }
            if (graph.HasUnresolvedIssues)
                foreach (var message in graph.Diagnostics)
                {
                    graph.DiagnosticTargets.TryGetValue(message, out var target);
                    Record(message, target.node, target.port);
                }
            var validation = graph.ValidateModel();
            foreach (var message in validation.Messages)
            {
                validation.Targets.TryGetValue(message, out var target);
                Record(message, target.node, target.port);
            }
            foreach (var node in graph.Nodes.Values)
            {
                if (node.Definition?.Conditional != true) continue;
                foreach (var port in node.Ports.Values)
                    if (port.IsConditional && port.Condition == ConditionState.Error)
                        report.Error("ConditionError", port.ConditionError ?? "端口条件求值失败", Id(node.ID), port.Name);
            }
            if (!includeTopology) return report;

            if (graph.Model.variables.Count != 0)
                report.variables = graph.Model.variables.ConvertAll(v => v?.Copy());
            if (graph.Model.groups.Count > 0)
            {
                report.groups = new List<GraphDocumentV3.Frame>();
                foreach (var group in graph.Model.groups)
                    if (group != null) report.groups.Add(new GraphDocumentV3.Frame {
                        id = Id(group.id), name = group.groupName, color = group.backgroundColor,
                        manualSize = group.manualSize, position = group.position, size = group.size,
                        nodes = group.nodes?.ConvertAll(Id) ?? new List<string>() });
            }
            if (graph.Model.notes.Count > 0)
            {
                report.notes = new List<GraphDocumentV3.Note>();
                foreach (var note in graph.Model.notes)
                    if (note != null) report.notes.Add(new GraphDocumentV3.Note {
                        id = Id(note.id), title = note.title, content = note.content, position = note.position, size = note.size });
            }
            report.nodes = new List<GraphNodeInfo>(graph.Nodes.Count);
            var ids = new List<long>(graph.Nodes.Keys);
            ids.Sort();
            report.compareField = GraphCapabilities.Get<GraphFieldComparison>(graph);
            report.Capture("graph", null, graph.Model.data);
            foreach (var id in ids)
            {
                var node = graph.Nodes[id];
                var info = Describe(node);
                report.nodes.Add(info);
                if (!(node.Model is GraphVariableNode) && !(node.Model is PortConversionNode))
                    report.Capture("node", info.id, node.Model, node.Definition ?? graph.NodeDefinitions?.Find(node.ModelType));
            }
            report.connections = new List<GraphLinkInfo>();
            // 连线顺序在部分业务图中有语义，保留原序。
            foreach (var edge in graph.Model.connections)
            {
                if (edge == null) continue;
                if (edge.data != null) report.Capture("connection", Id(edge.id), edge.data);
                report.connections.Add(new GraphLinkInfo
                {
                    id = Id(edge.id), from = Id(edge.fromNode), fromPort = edge.fromPort,
                    to = Id(edge.toNode), toPort = edge.toPort
                });
            }
            return report;
        }
    }
}
