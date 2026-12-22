using System;
using UnityEngine;
using P = Atom.GraphProcessor.GraphNodeRegistry.Parameter;
using D = Atom.GraphProcessor.BasePort.Direction;
using C = Atom.GraphProcessor.BasePort.Capacity;

namespace Atom.GraphProcessor.Examples
{
    [CreateAssetMenu(menuName = "Atom/Graph/冰霜新星", fileName = "冰霜新星")]
    public sealed class FrostGraphAsset : ScriptableObject, IGraphAsset
    {
        [SerializeField] private FrostGraph data = FrostGraph.Example();
        public Type GraphType => typeof(FrostGraph);
        public BaseGraph LoadGraph() => data;
        public void SaveGraph(BaseGraph graph) => data = (FrostGraph)graph;
    }

    [Serializable]
    public sealed class FrostGraph : BaseGraph
    {
        public static FrostGraph Example()
        {
            var graph = new FrostGraph { zoom = .85f };
            void Place(BaseNode node, int x, int y)
            {
                node.id = graph.nodes.Count + 1;
                node.position = new InternalVector2Int(x, y);
                graph.nodes.Add(node);
            }
            void Wire(long from, string output, long to, string input) => graph.connections.Add(
                new BaseConnection { fromNode = from, fromPort = output, toNode = to, toPort = input });
            Place(new CastSkill(), 27, 74);
            Place(new QueryArea(), 307, 55);
            Place(new SkillScale(), 29, 408);
            Place(new DistanceFalloff(), 307, 364);
            Place(new ApplyDamage(), 596, 79);
            Place(new FreezeTarget(), 886, 114);
            Wire(1, "触发", 2, "执行");
            Wire(1, "中心点", 2, "中心点");
            Wire(2, "完成", 5, "执行");
            Wire(2, "目标组", 5, "目标");
            Wire(3, "数值", 4, "基础值");
            Wire(4, "结果", 5, "伤害量");
            Wire(5, "完成", 6, "执行");
            Wire(5, "命中组", 6, "目标");
            return graph;
        }
    }

    [Serializable]
    public sealed class DynamicPortDemo : BaseNode
    {
        public bool useLimit = true;
        public float limit = 100;
    }

    public sealed class DynamicPortDemoDefinition : NodeDefinition<DynamicPortDemo>
    {
        protected override void Define(NodeBuilder<DynamicPortDemo> node) => node.Key("demo.dynamic")
            .Menu("测试/动态端口测试").Icon("config").Color(.25f, .57f, .73f).Keywords("通配", "动态", "Wildcard")
            .Tooltip("开启限幅后可接入上限。A、B 与结果共用数据类型。下方可增加数值输入和执行分支。")
            .FormerKey("demo.pins").Version(2).Migrate(1, 2, m => { if (!m.Has("useLimit")) m.Set("useLimit", true); })
            .Input("启用限幅", n => n.useLimit).Input("上限", n => n.limit).When(n => n.useLimit)
            .ParameterAlias("max", "limit").PortAlias("最大值", "上限")
            .WildcardInput("A").WildcardInput("B").WildcardOutput("结果")
            .VariableInputs<float>("value", "数值").VariableOutputs<ExecutionSignal>("branch", "分支");
    }

    [Serializable, NodeMenu("事件/施放技能"), NodeTitle("施放技能"), NodeTitleColor(.91f,.26f,.32f)]
    public sealed class CastSkill : BaseNode { public string mode = "立即施放"; public float cooldown = 8, windup = .3f; }
    [Serializable, NodeMenu("函数/范围查询"), NodeTitle("范围查询"), NodeTitleColor(.22f,.53f,.86f)]
    public sealed class QueryArea : BaseNode { public string filter = "仅敌方"; public float radius = 6; public bool excludeSelf = true; public int limit = 8; }
    [Serializable, NodeMenu("变量/技能系数"), NodeTitle("技能系数"), NodeTitleColor(.88f,.56f,.21f)]
    public sealed class SkillScale : BaseNode { public string source = "技能配置"; public float amount = 120, growth = 1.2f; }
    [Serializable, NodeMenu("计算/距离衰减"), NodeTitle("距离衰减"), NodeTitleColor(.21f,.64f,.44f)]
    public sealed class DistanceFalloff : BaseNode { public string curve = "平滑衰减"; public float minimum = .4f, range = 10; }
    [Serializable, NodeMenu("函数/造成伤害"), NodeTitle("造成伤害"), NodeTitleColor(.22f,.53f,.86f)]
    public sealed class ApplyDamage : BaseNode
    { public string resist = "常规抗性";
        public float amount = 100, criticalMultiplier = 1.5f, cap = 1000;
        public string element = "冰霜";
        public bool critical = true;
    }
    [Serializable, NodeMenu("状态/附加冰冻"), NodeTitle("附加冰冻"), NodeTitleColor(.58f,.38f,.82f)]
    public sealed class FreezeTarget : BaseNode { public string policy = "刷新时间"; public float duration = 2.5f; public bool stack; public int maxStacks = 3; }

    [Serializable]
    public sealed class DictionaryDemoNode : BaseNode
    {
        public Atom.Unity.SerializableDictionary<string, int> damage = new Atom.Unity.SerializableDictionary<string, int>
        {
            ["冰霜"] = 120, ["火焰"] = 80, ["雷电"] = 60
        };

        // 保留普通字典作为绘制和持久化对照。
        public System.Collections.Generic.Dictionary<string, int> damage1 = new System.Collections.Generic.Dictionary<string, int>
        {
            ["冰霜"] = 120, ["火焰"] = 80, ["雷电"] = 60
        };
    }

    [ViewModel(typeof(FrostGraph))]
    public sealed class FrostGraphProcessor : BaseGraphProcessor, IGraphProfile, IGraphExporter, IBlueprintDocument
    {
        public FrostGraphProcessor(FrostGraph graph) : base(graph) { }
        public string Kind => "frost";
        public string DisplayName => "冰霜新星";
        public string Subtitle => "Frost Nova";
        public string Breadcrumb => "技能库　/　冰霜新星　/　";
        public string TabIcon => "ice";
        public long InitialSelection => 5;
        public BaseGraph CreateExample() => FrostGraph.Example();
        public string[] Options(string name) => name switch
        {
            "mode" => new[] { "立即施放", "引导施放" },
            "filter" => new[] { "仅敌方", "所有单位", "仅友方" },
            "source" => new[] { "角色属性", "技能配置", "固定倍率" },
            "curve" => new[] { "平滑衰减", "线性衰减", "恒定" },
            "resist" => new[] { "常规抗性", "无视抗性", "仅护盾" },
            "policy" => new[] { "刷新时间", "叠加时长", "取较大值" },
            _ => null
        };
        public GraphNodeRegistry Registry => Definitions;
        public GraphReport Validate(bool includeTopology) => GraphWorkflow.Inspect(this, includeTopology);
        public object ExportDocument() => GraphDocument.Export(this, this);
        private static readonly GraphNodeRegistry Definitions = new GraphNodeRegistry()
            .Register<CastSkill>("cast",
                P.Bind<CastSkill,float>("cooldown", "冷却时间", n => n.cooldown, (n,v) => n.cooldown = v),
                P.Bind<CastSkill,string>("mode", "施放模式", n => n.mode, (n,v) => n.mode = v),
                P.Bind<CastSkill,float>("windup", "前摇 / 秒", n => n.windup, (n,v) => n.windup = v))
            .Register<QueryArea>("query",
                P.Bind<QueryArea,float>("radius", "半径", n => n.radius, (n,v) => n.radius = v),
                P.Bind<QueryArea,bool>("excludeSelf", "排除自身", n => n.excludeSelf, (n,v) => n.excludeSelf = v),
                P.Bind<QueryArea,string>("filter", "筛选规则", n => n.filter, (n,v) => n.filter = v),
                P.Bind<QueryArea,int>("limit", "目标上限", n => n.limit, (n,v) => n.limit = v))
            .Register<SkillScale>("scale",
                P.Bind<SkillScale,float>("amount", "基础值", n => n.amount, (n,v) => n.amount = v),
                P.Bind<SkillScale,string>("source", "来源策略", n => n.source, (n,v) => n.source = v),
                P.Bind<SkillScale,float>("growth", "成长倍率", n => n.growth, (n,v) => n.growth = v))
            .Register<DistanceFalloff>("falloff",
                P.Bind<DistanceFalloff,float>("minimum", "下限倍率", n => n.minimum, (n,v) => n.minimum = v),
                P.Bind<DistanceFalloff,string>("curve", "曲线类型", n => n.curve, (n,v) => n.curve = v),
                P.Bind<DistanceFalloff,float>("range", "影响距离", n => n.range, (n,v) => n.range = v))
            .Register<ApplyDamage>("damage",
                P.Bind<ApplyDamage,float>("amount", "伤害量", n => n.amount, (n,v) => n.amount = v),
                P.Bind<ApplyDamage,string>("element", "伤害类型", n => n.element, (n,v) => n.element = v),
                P.Bind<ApplyDamage,bool>("critical", "允许暴击", n => n.critical, (n,v) => n.critical = v),
                P.Bind<ApplyDamage,float>("criticalMultiplier", "暴击倍率", n => n.criticalMultiplier, (n,v) => n.criticalMultiplier = v,
                    p => p.VisibleWhen(n => n.critical).Step(.01).Tooltip("允许暴击时生效")),
                P.Bind<ApplyDamage,string>("resist", "抗性处理", n => n.resist, (n,v) => n.resist = v),
                P.Bind<ApplyDamage,float>("cap", "伤害上限", n => n.cap, (n,v) => n.cap = v))
            .Register<FreezeTarget>("freeze",
                P.Bind<FreezeTarget,float>("duration", "持续时间", n => n.duration, (n,v) => n.duration = v),
                P.Bind<FreezeTarget,bool>("stack", "可叠加", n => n.stack, (n,v) => n.stack = v),
                P.Bind<FreezeTarget,string>("policy", "重复施加", n => n.policy, (n,v) => n.policy = v),
                P.Bind<FreezeTarget,int>("maxStacks", "最大层数", n => n.maxStacks, (n,v) => n.maxStacks = v,
                    p => p.EnabledWhen(n => n.stack).Tooltip("开启可叠加后编辑")))
            .Register<ComplexPropertyDemoDefinition>()
            .Register<DynamicPortDemoDefinition>()
            .Define<DictionaryDemoNode>(n => n.Key("dictionary-demo").Menu("测试/字典绘制测试")
                .Icon("config").Color(.24f, .52f, .72f).Keywords("Dictionary", "测试", "字典", "map")
                .Tooltip("选中后在右侧检查器编辑元素伤害。第一组随资产保存，第二组仅用于对照。")
                .Property(x => x.damage, label: "元素伤害")
                .Property(x => x.damage1, label: "普通字典（不保存）"));
    }

    // 示例只描述技能图的编辑结构。执行流和目标组使用独立类型，避免误连数据线。
    public abstract class FrostNodeProcessor : BaseNodeProcessor, IBlueprintHeader
    {
        protected sealed class Signal { }
        protected sealed class Targets { }
        public string Category { get; }
        public string IconName { get; }
        protected FrostNodeProcessor(BaseNode node, string category, string icon) : base(node)
        {
            Category = category;
            IconName = icon;
        }
        protected void Input<T>(string name, string parameter = null, string[] choices = null) =>
            AddPort(new BlueprintPort(name, D.Left, C.Single, typeof(T), parameter, choices, typeof(T) == typeof(Signal)));
        protected void Output<T>(string name) => AddPort(new BlueprintPort(name, D.Right, C.Multi, typeof(T), execution: typeof(T) == typeof(Signal)));
    }

    [ViewModel(typeof(CastSkill))]
    public sealed class CastProcessor : FrostNodeProcessor
    {
        public CastProcessor(CastSkill n) : base(n, "事件", "bolt")
        { Output<Signal>("触发"); Output<Vector3>("中心点"); Input<float>("冷却时间", "cooldown"); }
    }
    [ViewModel(typeof(QueryArea))]
    public sealed class AreaProcessor : FrostNodeProcessor
    {
        public AreaProcessor(QueryArea n) : base(n, "函数", "target")
        {
            Input<Signal>("执行"); Output<Signal>("完成"); Input<Vector3>("中心点"); Output<Targets>("目标组");
            Input<float>("半径", "radius"); Input<bool>("排除自身", "excludeSelf");
        }
    }
    [ViewModel(typeof(SkillScale))]
    public sealed class ScaleProcessor : FrostNodeProcessor
    {
        public ScaleProcessor(SkillScale n) : base(n, "变量", "number")
        { Output<float>("数值"); Input<float>("基础值", "amount"); }
    }
    [ViewModel(typeof(DistanceFalloff))]
    public sealed class FalloffProcessor : FrostNodeProcessor
    {
        public FalloffProcessor(DistanceFalloff n) : base(n, "纯函数", "curve")
        { Input<float>("基础值"); Output<float>("结果"); Input<float>("下限倍率", "minimum"); }
    }
    [ViewModel(typeof(ApplyDamage))]
    public sealed class DamageProcessor : FrostNodeProcessor
    {
        public DamageProcessor(ApplyDamage n) : base(n, "函数", "damage")
        {
            Input<Signal>("执行"); Output<Signal>("完成"); Input<Targets>("目标"); Output<Targets>("命中组");
            Input<float>("伤害量", "amount"); Input<string>("伤害类型", "element", new[] { "冰霜", "火焰", "雷电", "物理" });
            Input<bool>("允许暴击", "critical");
        }
    }
    [ViewModel(typeof(FreezeTarget))]
    public sealed class FreezeProcessor : FrostNodeProcessor
    {
        public FreezeProcessor(FreezeTarget n) : base(n, "状态", "ice")
        { Input<Signal>("执行"); Input<Targets>("目标"); Input<float>("持续时间", "duration"); Input<bool>("可叠加", "stack"); }
    }
}
