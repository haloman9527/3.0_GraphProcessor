using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    internal sealed class EvaluationVariables
    {
        private readonly Dictionary<(BaseGraphProcessor, string), object> variables = new Dictionary<(BaseGraphProcessor, string), object>();
        private Dictionary<(BaseGraphProcessor, string), object> original;
        internal bool InTransaction => original != null;
        internal void Begin() => original = new Dictionary<(BaseGraphProcessor, string), object>();
        internal void End(bool commit)
        {
            if (!commit)
            {
                foreach (var entry in original)
                {
                    // 变量只接受非空的强类型值，空值代表此前未被本轮覆盖。
                    if (entry.Value == null) variables.Remove(entry.Key);
                    else variables[entry.Key] = entry.Value;
                }
            }
            original = null;
        }
        internal void Reset() => variables.Clear();
        internal object ReadVariable(BaseGraphProcessor graph, string id)
        {
            var variable = GraphVariables.Find(graph, id) ?? throw new ArgumentException("变量不存在。");
            return variables.TryGetValue((graph, id), out var value) ? value : variable.Value;
        }
        internal void Write(BaseGraphProcessor graph, string id, object value, bool input)
        {
            var variable = GraphVariables.Find(graph, id)?.Copy() ?? throw new ArgumentException("变量不存在。");
            if (input && variable.scope != VariableScope.Input && !variable.exposed) throw new ArgumentException("变量未对外开放。");
            variable.Value = value;
            var key = (graph, id);
            if (original != null && !original.ContainsKey(key))
                original.Add(key, variables.TryGetValue(key, out var previous) ? previous : null);
            variables[key] = variable.Value;
        }
    }
}
