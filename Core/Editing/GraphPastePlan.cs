using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    // 只在准备阶段解析依赖。提交时先导入缺失定义，节点与依赖使用同一条历史。
    public sealed class GraphPastePlan
    {
        private readonly Dictionary<string, GraphVariable> bindings = new Dictionary<string, GraphVariable>();
        private readonly List<GraphVariable> imports = new List<GraphVariable>();
        public IReadOnlyList<GraphVariable> Imports => imports;
        public void Remap(GraphNodeData copy)
        {
            if (copy is GraphVariableNode link) link.variableId = bindings[link.variableId].id;
        }

        public static GraphPastePlan Prepare(BaseGraphProcessor target, IEnumerable<GraphNodeData> nodes,
            IReadOnlyDictionary<string, GraphVariable> definitions)
        {
            var plan = new GraphPastePlan();
            var byName = new Dictionary<string, GraphVariable>(StringComparer.OrdinalIgnoreCase);
            var byId = new Dictionary<string, GraphVariable>();
            foreach (var variable in target.Model.variables)
            {
                if (variable == null || string.IsNullOrWhiteSpace(variable.name) || string.IsNullOrWhiteSpace(variable.id) ||
                    byName.ContainsKey(variable.name.Trim()) || byId.ContainsKey(variable.id))
                    throw new InvalidOperationException("目标图变量无效，请先修复黑板。");
                byName.Add(variable.name.Trim(), variable);
                byId.Add(variable.id, variable);
            }
            foreach (var model in nodes)
            {
                if (!GraphCapabilities.Accepts(target, model)) throw new InvalidOperationException("当前图不支持所选节点。");
                if (!(model is GraphVariableNode link)) continue;
                if (string.IsNullOrEmpty(link.variableId) || !definitions.TryGetValue(link.variableId, out var source))
                    throw new InvalidOperationException("缺少引用的变量定义。");
                if (!plan.bindings.TryGetValue(source.id, out var binding))
                {
                    // 稳定 ID 优先。跨文档同名、同类型的变量保留目标图自己的默认值。
                    if (!byId.TryGetValue(source.id, out binding) && !byName.TryGetValue(source.name.Trim(), out binding))
                    {
                        binding = source.Copy();
                        plan.imports.Add(binding);
                    }
                    plan.bindings.Add(source.id, binding);
                }
                if (binding.kind != link.kind || link.write && binding.readOnly)
                    throw new InvalidOperationException($"变量「{binding.name}」类型不兼容或禁止写入，粘贴已取消。");
            }
            return plan;
        }
    }
}
