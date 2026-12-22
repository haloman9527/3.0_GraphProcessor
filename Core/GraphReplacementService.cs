using System;
using System.Collections.Generic;
using System.Linq;

namespace Atom.GraphProcessor
{
    public enum ReplacementCompatibility { Full, Partial, None }

    public sealed class GraphReplacementPlan
    {
        public BaseNodeProcessor Source { get; internal set; }
        public BaseNodeProcessor Sample { get; internal set; }
        public string TypeKey { get; internal set; }
        public IReadOnlyDictionary<string, string> Ports { get; internal set; }
        public IReadOnlyDictionary<string, string> Parameters { get; internal set; }
        public IReadOnlyDictionary<string, string[]> PortChoices { get; internal set; }
        public IReadOnlyDictionary<string, string[]> ParameterChoices { get; internal set; }
        public int LinkCount { get; internal set; }
        public int KeptLinks { get; internal set; }
        public ReplacementCompatibility Compatibility { get; internal set; }
        public bool HasLoss => KeptLinks != LinkCount || Parameters.Values.Any(v => v == null);

        // 编辑只携带名称映射。预览副本与正式执行分别构造目标，避免把悬浮窗中的对象加入图。
        public GraphEdit BuildEdit(bool confirmLoss = false)
        {
            if (HasLoss && !confirmLoss) throw new InvalidOperationException("请先确认断开的连线和未迁移的参数。");
            return new GraphEdit { op = "replace", type = TypeKey, id = GraphWorkflow.Id(Source.ID), sourceNode = Source,
                replacementPorts = Ports.ToDictionary(p => p.Key, p => p.Value),
                replacementParameters = Parameters.ToDictionary(p => p.Key, p => p.Value), confirmLoss = confirmLoss };
        }
    }

    public static class GraphReplacementService
    {
        public static GraphReplacementPlan Analyze(BaseNodeProcessor source, string typeKey,
            IReadOnlyDictionary<string, string> ports = null, IReadOnlyDictionary<string, string> parameters = null)
            => Analyze(source, (source?.Owner as IGraphProfile)?.Registry, typeKey, ports, parameters);

        internal static GraphReplacementPlan Analyze(BaseNodeProcessor source, GraphNodeRegistry registry, string typeKey,
            IReadOnlyDictionary<string, string> ports, IReadOnlyDictionary<string, string> parameters)
        {
            var graph = source?.Owner;
            if (graph == null || !graph.Nodes.TryGetValue(source.ID, out var active) || active != source)
                throw new ArgumentException("待替换节点已失效。");
            var original = registry?.Find(source.ModelType) ?? throw new ArgumentException("原节点未注册。");
            var entry = registry.Find(typeKey) ?? throw new ArgumentException("目标节点未注册。");
            if (entry.ModelType == source.ModelType || entry.ModelType == typeof(GraphVariableNode))
                throw new ArgumentException("请选择不同的普通节点类型。");
            var model = entry.Create();
            model.id = source.ID;
            model.position = source.Position;
            var fields = original.Parameters.Values.ToDictionary(p => p.Name,
                p => entry.Parameters.Values.Where(d => d.ValueType == p.ValueType).Select(d => d.Name).ToArray());
            var values = Match(fields, parameters, name => entry.Find(name)?.Name, null, false);
            foreach (var pair in values)
                if (pair.Value != null)
                    entry.Parameters[pair.Value].Set(model, GraphRuntimeUtil.CloneValue(original.Parameters[pair.Key].Read(source.Model)));
            // 先迁移参数，再按目标节点实际启用的端口计算候选。
            var sample = graph.CreateProcessor(model);
            var connected = source.Ports.Values.Where(p => p.Connections.Count != 0).ToArray();
            var options = connected.ToDictionary(p => p.Name, p => sample.Ports.Values.Where(d => Compatible(p, d)).Select(d => d.Name).ToArray());
            var mapped = Match(options, ports, name => entry.ResolvePort(name), name =>
            {
                var label = source.Ports[name].DisplayName ?? name;
                var matches = options[name].Where(k => (sample.Ports[k].DisplayName ?? k) == label).ToArray();
                return matches.Length == 1 ? matches[0] : null;
            }, true);
            var links = connected.SelectMany(p => p.Connections).Distinct().ToArray();
            int kept = links.Count(e => (e.FromNode != source || mapped[e.FromPortName] != null) &&
                                        (e.ToNode != source || mapped[e.ToPortName] != null));
            bool full = kept == links.Length && values.Values.All(v => v != null);
            bool none = links.Length != 0 && options.Values.All(a => a.Length == 0);
            return new GraphReplacementPlan { Source = source, Sample = sample, TypeKey = entry.Key,
                Ports = mapped, Parameters = values, PortChoices = options, ParameterChoices = fields,
                LinkCount = links.Length, KeptLinks = kept, Compatibility = full ? ReplacementCompatibility.Full :
                    none ? ReplacementCompatibility.None : ReplacementCompatibility.Partial };
        }

        private static bool Compatible(PortProcessor old, PortProcessor candidate)
        {
            if (old.Direction.IsInput() != candidate.Direction.IsInput() || old.IsExecution != candidate.IsExecution ||
                !candidate.IsActive || candidate.Capacity == BasePort.Capacity.Single && old.Connections.Count > 1) return false;
            return old.Connections.All(link => candidate.Direction.IsInput()
                ? BaseGraphProcessor.ArePortsCompatible(link.FromPort, candidate)
                : BaseGraphProcessor.ArePortsCompatible(candidate, link.ToPort));
        }

        // 全局分轮匹配，避免一个弱匹配抢走另一个端口的精确目标。
        private static Dictionary<string, string> Match(Dictionary<string, string[]> choices,
            IReadOnlyDictionary<string, string> manual, Func<string, string> alias, Func<string, string> label, bool infer)
        {
            var result = new Dictionary<string, string>();
            var used = new HashSet<string>();
            if (manual != null)
                foreach (var pair in manual)
                {
                    if (!choices.TryGetValue(pair.Key, out var allowed) || pair.Value != null && !allowed.Contains(pair.Value))
                        throw new ArgumentException($"映射已失效或不兼容：{pair.Key} → {pair.Value}");
                    if (pair.Value != null && !used.Add(pair.Value)) throw new ArgumentException($"目标 {pair.Value} 已被占用。");
                    result.Add(pair.Key, pair.Value);
                }
            void Pass(Func<string,string> select)
            {
                var hits = choices.Keys.Where(k => !result.ContainsKey(k)).Select(k => (key: k, dest: select(k)))
                    .Where(x => x.dest != null && !used.Contains(x.dest) && choices[x.key].Contains(x.dest))
                    .GroupBy(x => x.dest).Where(group => group.Count() == 1).Select(group => group.First()).ToArray();
                foreach (var hit in hits) { used.Add(hit.dest); result.Add(hit.key, hit.dest); }
            }
            Pass(name => name);
            if (label != null) Pass(label);
            Pass(alias);
            if (infer) Pass(name =>
            {
                var free = choices[name].Where(v => !used.Contains(v)).Take(2).ToArray();
                return free.Length == 1 ? free[0] : null;
            });
            foreach (var name in choices.Keys) if (!result.ContainsKey(name)) result.Add(name, null);
            return result;
        }
    }
}
