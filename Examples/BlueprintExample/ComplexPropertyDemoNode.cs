using System;
using System.Collections.Generic;
using UnityEngine;

namespace Atom.GraphProcessor.Examples
{
    // 只用于检查内置检查器的绘制、历史记录和 Unity 资产往返。
    [Serializable]
    public sealed class ComplexPropertyDemoNode : BaseNode
    {
        [Serializable]
        public struct DamageRange
        {
            public int minimum;
            public int maximum;
        }

        [Serializable]
        public sealed class Targeting
        {
            public float radius = 6f;
            public Vector3 offset = new Vector3(0, 1, 0);
            public bool excludeCaster = true;
            public DamageRange damage = new DamageRange { minimum = 80, maximum = 120 };
        }

        [Serializable]
        public sealed class Stage
        {
            public string name;
            public float delay;
            public float multiplier = 1f;
        }

        [Serializable] public abstract class Effect { public float duration = 2f; }
        [Serializable] public sealed class Slow : Effect { public float ratio = .35f; }
        [Serializable] public sealed class Shield : Effect { public int absorption = 150; }

        [Serializable]
        public sealed class EffectSet
        {
            [SerializeReference] public List<Effect> effects = new List<Effect>
            {
                new Slow(), new Shield { duration = 5f }
            };
        }

        public Targeting targeting = new Targeting();
        public DamageRange limits = new DamageRange { minimum = 10, maximum = 200 };
        public int[] levels = { 100, 125, 160, 200 };
        public List<Stage> stages = new List<Stage>
        {
            new Stage { name = "初次命中" },
            new Stage { name = "霜冻回响", delay = .6f, multiplier = .5f }
        };
        public EffectSet onHit = new EffectSet();
        public AnimationCurve falloff = AnimationCurve.EaseInOut(0, 1, 1, .2f);
        public Color tint = new Color(.35f, .78f, 1f);
        public Vector3 scale = Vector3.one;
    }

    public sealed class ComplexPropertyDemoDefinition : NodeDefinition<ComplexPropertyDemoNode>
    {
        protected override void Define(NodeBuilder<ComplexPropertyDemoNode> node)
        {
            node.Key("complex-properties-demo").Menu("测试/复杂属性绘制测试").Category("测试")
                .Icon("config").Color(.36f, .48f, .83f)
                .Keywords("复杂类型", "嵌套", "结构体", "列表", "数组", "多态", "曲线", "List", "Array", "Odin")
                .Tooltip("选中节点后在右侧检查器展开各组，测试编辑、撤销和保存。")
                .Property(n => n.targeting, label: "目标选择", configure: p => p.Group("嵌套配置").Order(10))
                .Property(n => n.limits, label: "伤害区间", configure: p => p.Group("嵌套配置").Order(11))
                .Property(n => n.levels, label: "等级数值", configure: p => p.Group("数组与列表").Order(20))
                .Property(n => n.stages, label: "命中阶段", configure: p => p.Group("数组与列表").Order(21))
                .Property(n => n.onHit, label: "命中效果", configure: p => p.Group("多态效果").Order(30).Tooltip("展开减速与护盾，查看不同派生类型的字段。"))
                .Property(n => n.falloff, label: "距离衰减", configure: p => p.Group("曲线与外观").Order(40))
                .Property(n => n.tint, label: "特效颜色", configure: p => p.Group("曲线与外观").Order(41))
                .Property(n => n.scale, label: "特效缩放", configure: p => p.Group("曲线与外观").Order(42));
        }
    }
}
