#if UNITY_5_3_OR_NEWER
using Atom;
using Atom.GraphProcessor;

[System.Serializable]
public sealed class RandomSampleNode : GraphNodeData
{
    public float min, max = 1f;
    public int seed = -1;
}

public sealed class RandomSampleNodeDefinition : NodeDefinition<RandomSampleNode>
{
    protected override void Define(NodeBuilder<RandomSampleNode> node) => node.Key(nameof(RandomSampleNode))
        .Version(2)
        .Menu("数学/随机数").Category("采样").Icon("number").Color(.76f, .47f, .19f)
        .Keywords("Random", "随机数", "suijishu", "概率", "种子", "seed", "range")
        .Tooltip("每次调用在指定范围内抽取一个浮点数。种子 -1 为自动，非负整数生成可复现序列。上下限填反时自动交换。")
        .Input("Min", n => n.min, "最小值", configure: p => p.Step(.1).Tooltip("范围下限，默认 0"))
        .Input("Max", n => n.max, "最大值", configure: p => p.Step(.1).Tooltip("范围上限，默认 1。上下限相等时直接返回该值"))
        .Input("Seed", n => n.seed, "种子", configure: p => p.Min(-1).Step(1).Tooltip("-1 自动，0 及以上使用独立序列。改变种子会重启序列"))
        .Output<float>(ConstValues.FLOW_OUT_PORT_NAME, EvaluationPolicy.PerCall, "随机值");
}

[ViewModel(typeof(RandomSampleNode))]
public sealed class RandomSampleNodeProcessor : BaseNodeProcessor, IGetPortValue, IGetPortValue<float>
{
    public RandomSampleNodeProcessor(GraphNode record) : base(record, MathWorkflow.Registry.Find(typeof(RandomSampleNode))) { }
    private sealed class Sequence
    {
        internal int seed = -1;
        internal System.Random generator;
    }

    private Sequence detached;

    public float GetValue(GraphEvaluationContext context, string portName)
    {
        if (!context.TryRead(Ports["Min"], out float min) || !context.TryRead(Ports["Max"], out float max) ||
            !context.TryRead(Ports["Seed"], out int seed)) return default;
        if (seed < -1)
        {
            context.Fail(Ports["Seed"], "种子必须为 -1 或非负整数");
            return default;
        }
        if (float.IsNaN(min) || float.IsInfinity(min) || float.IsNaN(max) || float.IsInfinity(max))
        {
            context.Fail(Ports[portName], "随机范围必须是有限数值");
            return default;
        }
        var state = Owner == null ? (detached ??= new Sequence()) : context.NodeState<Sequence>(this);
        if (state.seed != seed)
        {
            state.seed = seed;
            state.generator = seed == -1 ? null : new System.Random(seed);
        }
        if (min == max) return min;
        if (min > max) (min, max) = (max, min);
        double unit = state.generator?.NextDouble() ?? UnityEngine.Random.value;
        // 使用双精度计算跨度，避免两端都是合法浮点数时相减溢出。
        return (float)(min + ((double)max - min) * unit);
    }
    object IGetPortValue.GetValue(GraphEvaluationContext context, string portName) => GetValue(context, portName);
}
#endif
