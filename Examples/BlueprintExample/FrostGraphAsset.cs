using System;
using UnityEngine;
namespace Atom.GraphProcessor.Examples
{
    [CreateAssetMenu(menuName = "Atom/Graph/冰霜新星", fileName = "冰霜新星")]
    public sealed class FrostGraphAsset : ScriptableObject, IGraphAsset, IGraphAssetPresentation
    {
        [SerializeField, InspectorName("副标题")] private string subtitle;
        [SerializeField, GraphIcon, InspectorName("图标"), Tooltip("点击选择图标，留空使用图类型默认图标。")]
        private string iconOverride;
        public string Subtitle => subtitle;
        public string IconOverride => iconOverride;
        [SerializeField] private Graph data = FrostGraph.Example();
        public Type GraphType => typeof(FrostGraph);
        public Graph LoadGraph() => data;
        public void SaveGraph(Graph graph) => data = graph;
    }

    [Serializable]
    public sealed class FrostGraph : GraphData
    {
        public static Graph Example()
        {
            var graph = new Graph(new FrostGraph()) { zoom = .85f };
            void Place(GraphNodeData node, int x, int y)
            {
                graph.nodes.Add(FrostGraphProcessor.Definitions.CreateRecord(graph.nodes.Count + 1, node, new InternalVector2Int(x, y)));
            }
            var connectionIds = new GraphConnectionIds();
            void Wire(long from, string output, long to, string input) => graph.connections.Add(
                new GraphConnection { id = connectionIds.Allocate(), fromNode = from, fromPort = output, toNode = to, toPort = input });
            Place(new CastSkill(), 27, 74);
            Place(new QueryArea(), 353, 55);
            Place(new SkillScale(), 29, 408);
            Place(new DistanceFalloff(), 353, 364);
            Place(new ApplyDamage(), 679, 79);
            Place(new FreezeTarget(), 1005, 114);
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
    public sealed class VerticalPortDemo : GraphNodeData
    {
        public bool condition = true;
    }

    public sealed class VerticalPortDemoDefinition : NodeDefinition<VerticalPortDemo>
    {
        protected override void Define(NodeBuilder<VerticalPortDemo> node) => node.Key("demo.vertical")
            .Menu("测试/上下端口分支").Category("测试").Icon("bolt").Color(.43f, .35f, .76f)
            .Keywords("上下布局", "纵向", "垂直", "vertical", "branch")
            .Tooltip("从顶部接入执行线，左侧设置条件，底部从左到右分别为条件成立和条件不成立。仅演示布局与连线。")
            .ExecutionInput("执行", vertical: true, label: "进入")
            .Input("条件", n => n.condition, "条件")
            .ExecutionOutput("成立", vertical: true, label: "条件成立")
            .ExecutionOutput("不成立", vertical: true, label: "条件不成立");
    }

    [Serializable]
    public sealed class DynamicPortDemo : GraphNodeData
    {
        public bool useLimit = true;
        public float limit = 100;
    }

    public sealed class DynamicPortDemoDefinition : NodeDefinition<DynamicPortDemo>
    {
        protected override void Define(NodeBuilder<DynamicPortDemo> node) => node.Key("demo.dynamic")
            .Menu("测试/动态端口测试").Category("测试").Icon("config").Color(.25f, .57f, .73f).Keywords("通配", "动态", "Wildcard")
            .Tooltip("开启限幅后可接入上限。A、B 与结果共用数据类型。下方可增加数值输入和执行分支。")
            .Version(2)
            .Input("启用限幅", n => n.useLimit, "启用限幅").Input("上限", n => n.limit, "上限").WhenInput<bool>("启用限幅", enabled => enabled)
            .WildcardInput("A", label: "输入 A").WildcardInput("B", label: "输入 B").WildcardOutput("结果", label: "输出结果")
            .DynamicInputs<float>("value", "数值").DynamicOutputs<ExecutionSignal>("branch", "分支");
    }

    [Serializable]
    public sealed class CastSkill : GraphNodeData { public string mode = "立即施放"; public float cooldown = 8, windup = .3f; }
    [Serializable]
    public sealed class QueryArea : GraphNodeData { public string filter = "仅敌方"; public float radius = 6; public bool excludeSelf = true; public int limit = 8; }
    [Serializable]
    public sealed class SkillScale : GraphNodeData { public string source = "技能配置"; public float amount = 120, growth = 1.2f; }
    [Serializable]
    public sealed class DistanceFalloff : GraphNodeData { public string curve = "平滑衰减"; public float minimum = .4f, range = 10; }
    [Serializable]
    public sealed class ApplyDamage : GraphNodeData
    {
        public string resist = "常规抗性";
        public float amount = 100, criticalMultiplier = 1.5f, cap = 1000;
        public string element = "冰霜";
        public bool critical = true;
    }
    [Serializable]
    public sealed class FreezeTarget : GraphNodeData { public string policy = "刷新时间"; public float duration = 2.5f; public bool stack; public int maxStacks = 3; }

    [Serializable]
    public sealed class DictionaryDemoNode : GraphNodeData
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
    public sealed class FrostGraphProcessor : BaseGraphProcessor, IBlueprintDocument, IBlueprintCurveProvider
    {
        public FrostGraphProcessor(Graph graph) : base(graph) { }
        public string TabIcon => "ice";
        public long InitialSelection => 5;
        public Graph CreateExample() => FrostGraph.Example();
        public string CurveParameter(GraphNodeData model) => model is DistanceFalloff ? nameof(DistanceFalloff.curve) : null;
        public string[] Options(string name) => name switch
        {
            "element" => new[] { "冰霜", "火焰", "雷电", "物理" },
            "mode" => new[] { "立即施放", "引导施放" },
            "filter" => new[] { "仅敌方", "所有单位", "仅友方" },
            "source" => new[] { "角色属性", "技能配置", "固定倍率" },
            "curve" => new[] { "平滑衰减", "线性衰减", "恒定" },
            "resist" => new[] { "常规抗性", "无视抗性", "仅护盾" },
            "policy" => new[] { "刷新时间", "叠加时长", "取较大值" },
            _ => null
        };
        public override GraphNodeRegistry NodeDefinitions => Definitions;
        public static readonly GraphNodeRegistry Definitions = new GraphNodeRegistry("frost")
            .Register<SubGraphNodeDefinition>()
            .Register<CastSkillDefinition>()
            .Register<QueryAreaDefinition>()
            .Register<SkillScaleDefinition>()
            .Register<DistanceFalloffDefinition>()
            .Register<ApplyDamageDefinition>()
            .Register<FreezeTargetDefinition>()
            .Register<ComplexPropertyDemoDefinition>()
            .Register<DynamicPortDemoDefinition>()
            .Register<VerticalPortDemoDefinition>()
            .Configure(f => f.Use<System.Func<IGraphValuePreview>>(GraphEvaluationContext.CreatePreview)
                .Use<IGraphDocumentReader>(new GraphDocumentReader<FrostGraph>()))
            .Register<DictionaryDemoNodeDefinition>();
    }

    // 目标组与普通数据、执行信号分开，示例仅描述技能图的编辑结构。
    internal sealed class Targets { }

    public sealed class CastSkillDefinition : NodeDefinition<CastSkill>
    {
        protected override void Define(NodeBuilder<CastSkill> node) => node.Key("cast")
            .Menu("事件/施放技能").Category("事件").Icon("bolt").Color(.91f, .26f, .32f)
            .Keywords("sfjn", "cast", "释放", "冷却").Tooltip("定义技能的施放方式、前摇和冷却时间，向后续节点传递触发信号和中心点。")
            .ExecutionOutput("触发").DataOutput<Vector3>("中心点")
            .Input("冷却时间", n => n.cooldown, configure: p => p.Tooltip("两次施放之间的间隔，单位为秒"))
            .Property(n => n.mode, label: "施放模式")
            .Property(n => n.windup, label: "前摇 / 秒");
    }

    public sealed class QueryAreaDefinition : NodeDefinition<QueryArea>
    {
        protected override void Define(NodeBuilder<QueryArea> node) => node.Key("query")
            .Menu("函数/范围查询").Category("函数").Icon("target").Color(.22f, .53f, .86f)
            .Keywords("fwcx", "范围", "area", "query", "半径").Tooltip("以中心点为圆心，按半径、阵营和数量上限筛选目标，输出目标组。")
            .ExecutionInput("执行").ExecutionOutput("完成")
            .RequiredInput<Vector3>("中心点").DataOutput<Targets>("目标组")
            .Input("半径", n => n.radius, configure: p => p.Tooltip("从中心点到查询边界的距离"))
            .Input("排除自身", n => n.excludeSelf)
            .Property(n => n.filter, label: "筛选规则")
            .Property(n => n.limit, label: "目标上限");
    }

    public sealed class SkillScaleDefinition : NodeDefinition<SkillScale>
    {
        protected override void Define(NodeBuilder<SkillScale> node) => node.Key("scale")
            .Menu("变量/技能系数").Category("变量").Icon("number").Color(.88f, .56f, .21f)
            .Keywords("jnxs", "scale", "系数", "成长").Tooltip("设置基础值、来源策略和成长倍率，为后续伤害计算提供数值。")
            .DataOutput<float>("数值")
            .Input("基础值", n => n.amount, configure: p => p.Tooltip("应用成长倍率之前的数值"))
            .Property(n => n.source, label: "来源策略")
            .Property(n => n.growth, label: "成长倍率");
    }

    public sealed class DistanceFalloffDefinition : NodeDefinition<DistanceFalloff>
    {
        protected override void Define(NodeBuilder<DistanceFalloff> node) => node.Key("falloff")
            .Menu("计算/距离衰减").Category("纯函数").Icon("curve").Color(.21f, .64f, .44f)
            .Keywords("jlsj", "falloff", "curve", "衰减").Tooltip("按距离和曲线调整基础值。下限倍率决定最远处保留的比例。")
            .RequiredInput<float>("基础值").DataOutput<float>("结果")
            .Input("下限倍率", n => n.minimum, configure: p => p.Tooltip("衰减后保留的最低倍率"))
            .Property(n => n.curve, label: "曲线类型")
            .Property(n => n.range, label: "影响距离");
    }

    public sealed class ApplyDamageDefinition : NodeDefinition<ApplyDamage>
    {
        protected override void Define(NodeBuilder<ApplyDamage> node) => node.Key("damage")
            .Menu("函数/造成伤害").Category("函数").Icon("damage").Color(.22f, .53f, .86f)
            .Keywords("zcsh", "sh", "damage", "暴击", "抗性").Tooltip("配置对目标组造成的伤害、元素和暴击规则。命中组可传给后续状态节点。")
            .ExecutionInput("执行").ExecutionOutput("完成")
            .RequiredInput<Targets>("目标").DataOutput<Targets>("命中组")
            .Input("伤害量", n => n.amount).Input("伤害类型", n => n.element).Input("允许暴击", n => n.critical)
            .Property(n => n.criticalMultiplier, label: "暴击倍率",
                configure: p => p.VisibleWhenInput<bool>("允许暴击", enabled => enabled).Step(.01).Tooltip("允许暴击时生效"))
            .Property(n => n.resist, label: "抗性处理").Property(n => n.cap, label: "伤害上限");
    }

    public sealed class FreezeTargetDefinition : NodeDefinition<FreezeTarget>
    {
        protected override void Define(NodeBuilder<FreezeTarget> node) => node.Key("freeze")
            .Menu("状态/附加冰冻").Category("状态").Icon("ice").Color(.58f, .38f, .82f)
            .Keywords("fjbd", "freeze", "冰冻", "叠加").Tooltip("设置目标组的冰冻时长、重复施加规则和叠加层数。")
            .ExecutionInput("执行").RequiredInput<Targets>("目标")
            .Input("持续时间", n => n.duration, configure: p => p.Tooltip("单次冰冻持续的秒数"))
            .Input("可叠加", n => n.stack).Property(n => n.policy, label: "重复施加")
            .Property(n => n.maxStacks, label: "最大层数",
                configure: p => p.EnabledWhenInput<bool>("可叠加", enabled => enabled).Tooltip("开启可叠加后编辑"));
    }

    public sealed class DictionaryDemoNodeDefinition : NodeDefinition<DictionaryDemoNode>
    {
        protected override void Define(NodeBuilder<DictionaryDemoNode> node) => node.Key("dictionary-demo")
            .Menu("测试/字典绘制测试").Category("测试").Icon("config").Color(.24f, .52f, .72f)
            .Keywords("Dictionary", "测试", "字典", "map").Tooltip("选中后在右侧检查器编辑元素伤害。第一组随资产保存，第二组仅用于对照。")
            .Property(n => n.damage, label: "元素伤害")
            .Property(n => n.damage1, label: "普通字典（不保存）");
    }
}
