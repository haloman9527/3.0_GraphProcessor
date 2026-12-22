using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class NodeKeywordsAttribute : Attribute
    {
        public string[] Keywords { get; }
        public NodeKeywordsAttribute(params string[] keywords) { Keywords = keywords; }
    }

    // 每个图类型自行提供可见条目。端口样本仅用于读取声明与兼容性检查，永不加入实际图。
    public sealed class NodeDescriptor
    {
        public Type Type { get; }
        public string Id { get; }
        public string Path { get; }
        public string Title { get; }
        public string Category { get; }
        public string Tooltip { get; }
        public string Icon { get; }
        public IReadOnlyList<PortProcessor> Ports { get; }
        private readonly string[] keywords;

        public NodeDescriptor(Type type, string path, BaseNodeProcessor sample = null, params string[] aliases)
        {
            Type = type ?? throw new ArgumentNullException(nameof(type));
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException(nameof(path));
            var info = GraphProcessorUtil.GetNodeStaticInfo(type);
            var display = sample?.Definition?.Presentation;
            var header = sample?.Header;
            Path = path;
            Id = type.Assembly.GetName().Name + "/" + type.FullName + "/" + path;
            int split = path.LastIndexOf('/');
            Title = display?.Path == path ? display.Title : info?.Path == path ? info.Title : path.Substring(split + 1);
            Category = display?.Path == path ? display.Category : split >= 0 ? path.Substring(0, split) : header?.Category ?? "其他";
            Tooltip = display?.Tooltip ?? info?.Tooltip ?? "";
            Icon = header?.IconName ?? "graph";
            Ports = sample == null ? Array.Empty<PortProcessor>() : sample.Ports.Values.ToArray();
            var terms = new List<string> { Title, path, Category, type.Name, Tooltip };
            if (Attribute.GetCustomAttribute(type, typeof(NodeKeywordsAttribute)) is NodeKeywordsAttribute extra)
                terms.AddRange(extra.Keywords);
            if (display != null) terms.AddRange(display.Keywords);
            if (aliases != null) terms.AddRange(aliases);
            foreach (var port in Ports)
            {
                terms.Add(port.DisplayName ?? port.Name);
                terms.Add(PortLabel(port));
            }
            keywords = terms.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public static string PortLabel(PortProcessor port) => port.IsExecution ? "执行" :
            port.PortType == typeof(float) ? "Float" : port.PortType == typeof(int) ? "Int" :
            port.PortType == typeof(bool) ? "Bool" : port.PortType == typeof(object) ? "Any" : port.PortType.Name;

        public IEnumerable<PortProcessor> CompatiblePorts(PortProcessor source)
        {
            if (source == null) yield break;
            foreach (var port in Ports)
                if (source.Direction.IsInput() ? BaseGraphProcessor.ArePortsCompatible(port, source) :
                    BaseGraphProcessor.ArePortsCompatible(source, port)) yield return port;
        }

        internal int Match(string[] tokens)
        {
            int score = 0;
            foreach (string token in tokens)
            {
                int best = 0;
                foreach (string term in keywords)
                {
                    int index = term.IndexOf(token, StringComparison.OrdinalIgnoreCase);
                    int points = index < 0 ? 0 : term.Length == token.Length ? 90 : index == 0 ? 60 : 35;
                    if (points == 0 && token.Length >= 2 && token.Length < term.Length)
                    {
                        int offset = 0;
                        foreach (char c in term)
                            if (char.ToUpperInvariant(c) == char.ToUpperInvariant(token[offset]) && ++offset == token.Length)
                            { points = 10; break; }
                    }
                    if (points > 0) best = Math.Max(best, points + (term == Title ? 15 : 0));
                }
                if (best == 0) return -1;
                score += best;
            }
            return score;
        }
    }

    public sealed class NodeCatalog
    {
        public IReadOnlyList<NodeDescriptor> Entries { get; }
        public NodeCatalog(IEnumerable<NodeDescriptor> entries) => Entries = entries.ToArray();

        public IEnumerable<NodeDescriptor> Search(string text, PortProcessor source = null,
            ISet<string> favorites = null, IList<string> recent = null)
        {
            var tokens = (text ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            return Entries.Where(n => source == null || n.CompatiblePorts(source).Any())
                .Select(n => (node: n, score: n.Match(tokens), usage: recent?.IndexOf(n.Id) ?? -1))
                .Where(hit => hit.score >= 0).OrderByDescending(hit => hit.score)
                .ThenByDescending(hit => favorites?.Contains(hit.node.Id) == true)
                .ThenBy(hit => hit.usage < 0 ? int.MaxValue : hit.usage)
                .ThenBy(hit => hit.node.Path, StringComparer.Ordinal).Select(hit => hit.node);
        }
    }
}
