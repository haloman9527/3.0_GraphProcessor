using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Atom.GraphProcessor
{
    public enum PortConversionKind { Incompatible, Direct, Implicit, Explicit, Ambiguous }

    public interface IPortValueConverter
    {
        Type Source { get; }
        Type Target { get; }
        string Id { get; }
        string Label { get; }
        string Warning { get; }
        bool CanPreview { get; }
        object Convert(object input);
    }

    public sealed class PortTypeCompatibility
    {
        public PortConversionKind Kind { get; }
        public IPortValueConverter Converter { get; }
        public IReadOnlyList<IPortValueConverter> Choices { get; }
        public string Reason { get; }
        public bool CanConnect => Kind == PortConversionKind.Direct || Kind == PortConversionKind.Implicit;
        internal PortTypeCompatibility(PortConversionKind kind, string reason = null, IPortValueConverter converter = null,
            IPortValueConverter[] choices = null)
        {
            Kind = kind;
            Reason = reason;
            Converter = converter;
            Choices = Array.AsReadOnly(choices ?? Array.Empty<IPortValueConverter>());
        }
        internal static readonly PortTypeCompatibility Direct = new PortTypeCompatibility(PortConversionKind.Direct);
        internal static readonly PortTypeCompatibility Invalid = new PortTypeCompatibility(PortConversionKind.Incompatible);
    }

    public sealed class PortTypeStyle
    {
        private bool frozen;
        internal void Freeze() => frozen = true;
        private void EnsureMutable()
        {
            if (frozen) throw new InvalidOperationException("端口样式已经冻结。");
        }
        public string Name { get; private set; }
        public InternalColor? Tint { get; private set; }
        public string Glyph { get; private set; }
        public PortTypeStyle DisplayName(string name) { EnsureMutable(); Name = name; return this; }
        public PortTypeStyle Color(float r, float g, float b) { EnsureMutable(); Tint = new InternalColor(r, g, b); return this; }
        public PortTypeStyle Icon(string key) { EnsureMutable(); Glyph = key; return this; }
    }

    public sealed partial class GraphNodeRegistry
    {
        public PortConverterRegistry Converters { get; } = new PortConverterRegistry();
    }

    // 在图初始化前完成注册。仅匹配单步转换，按声明类型缓存结果。
    public sealed class PortConverterRegistry
    {
        private sealed class Rule<TIn,TOut> : IPortValueConverter
        {
            public Type Source => typeof(TIn);
            public Type Target => typeof(TOut);
            public string Id { get; }
            public string Label { get; }
            public string Warning { get; }
            public bool CanPreview { get; }
            private readonly Func<TIn,TOut> convert;
            public Rule(Func<TIn,TOut> convert, string id, string label, string warning, bool preview)
            {
                this.convert = convert ?? throw new ArgumentNullException(nameof(convert));
                Id = id;
                Label = label ?? $"{Source.Name} → {Target.Name}";
                Warning = warning;
                CanPreview = preview;
            }
            public object Convert(object input) => convert((TIn)input);
        }

        public static PortConverterRegistry Global { get; } = Defaults();
        public static PortConverterRegistry For(BaseGraphProcessor graph) => graph?.NodeDefinitions?.Converters ?? Global;
        private readonly List<IPortValueConverter> rules = new List<IPortValueConverter>();
        private readonly Dictionary<string, IPortValueConverter> explicitRules = new Dictionary<string, IPortValueConverter>(StringComparer.Ordinal);
        private readonly Dictionary<Type, PortTypeStyle> styles = new Dictionary<Type, PortTypeStyle>();
        private readonly Dictionary<(Type,Type), PortTypeCompatibility> cache = new Dictionary<(Type,Type), PortTypeCompatibility>();
        private readonly Dictionary<string, Type> instanceTypes = new Dictionary<string, Type>(StringComparer.Ordinal);
        private int version, globalVersion;
        private bool frozen;
        internal void Freeze()
        {
            if (frozen) return;
            frozen = true;
            foreach (var style in styles.Values) style.Freeze();
        }
        private void EnsureMutable()
        {
            if (frozen) throw new InvalidOperationException("端口转换规则已冻结，请在图初始化前注册。");
        }

        internal Type ResolveInstanceType(string key) => instanceTypes.TryGetValue(key, out var type)
            ? type : this == Global ? null : Global?.ResolveInstanceType(key);

        private void RegisterInstanceType(Type type)
        {
            string key = GraphPort.Key(type);
            var existing = ResolveInstanceType(key);
            if (existing != null && existing != type) throw new ArgumentException($"端口类型键冲突 {key}。");
            instanceTypes[key] = type;
        }

        public PortTypeStyle RegisterType<T>()
        {
            EnsureMutable();
            if (!styles.TryGetValue(typeof(T), out var value))
            {
                RegisterInstanceType(typeof(T));
                styles.Add(typeof(T), value = new PortTypeStyle());
            }
            return value;
        }
        public PortTypeStyle Style(Type type) => styles.TryGetValue(type, out var style) ? style : this == Global ? null : Global.Style(type);
        public IPortValueConverter FindExplicit(string id) => id == null ? null : explicitRules.TryGetValue(id, out var rule) ? rule : this == Global ? null : Global?.FindExplicit(id);

        public PortConverterRegistry RegisterImplicit<TIn,TOut>(Func<TIn,TOut> convert, string warning = null, bool canPreview = false)
            => Add(new Rule<TIn,TOut>(convert, null, null, warning, canPreview));

        public PortConverterRegistry RegisterExplicit<TIn,TOut>(string id, string label, Func<TIn,TOut> convert, bool canPreview = false)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label)) throw new ArgumentException("显式转换需要稳定 ID 和名称。");
            return Add(new Rule<TIn,TOut>(convert, id, label, null, canPreview));
        }

        private PortConverterRegistry Add(IPortValueConverter rule)
        {
            EnsureMutable();
            if (rule.Source == typeof(ExecutionSignal) || rule.Target == typeof(ExecutionSignal) ||
                typeof(BaseNodeProcessor).IsAssignableFrom(rule.Source) || typeof(BaseNodeProcessor).IsAssignableFrom(rule.Target) ||
                rule.Target.IsAssignableFrom(rule.Source)) throw new ArgumentException("仅可注册需要转换的数据类型。");
            if (rule.Id != null)
            {
                if (FindExplicit(rule.Id) != null) throw new ArgumentException($"重复的转换 ID {rule.Id}");
                explicitRules.Add(rule.Id, rule);
            }
            else if (rules.Any(r => r.Id == null && r.Source == rule.Source && r.Target == rule.Target))
                throw new ArgumentException($"重复的自动转换 {rule.Label}");
            rules.Add(rule);
            version++;
            lock (cache) cache.Clear();
            return this;
        }

        public PortTypeCompatibility Resolve(Type source, Type target)
        {
            if (source == null || target == null || source == typeof(ExecutionSignal) || target == typeof(ExecutionSignal))
                return PortTypeCompatibility.Invalid;
            if (target.IsAssignableFrom(source)) return PortTypeCompatibility.Direct;
            lock (cache)
            {
                if (globalVersion != Global.version) { cache.Clear(); globalVersion = Global.version; }
                var key = (source, target);
                if (!cache.TryGetValue(key, out var result)) cache.Add(key, result = Match(source, target));
                return result;
            }
        }

        private PortTypeCompatibility Match(Type source, Type target)
        {
            var all = this == Global ? rules.AsEnumerable() : rules.Concat(Global.rules);
            var candidates = all.Where(r => r.Target == target && r.Source.IsAssignableFrom(source)).ToArray();
            // 本地同签名规则优先。不同接口间只接受唯一最具体的声明。
            var automatic = candidates.Where(r => r.Id == null).GroupBy(r => r.Source).Select(g => g.First()).ToArray();
            var best = automatic.Where(r => !automatic.Any(other => r != other && r.Source.IsAssignableFrom(other.Source))).ToArray();
            if (best.Length > 1) return new PortTypeCompatibility(PortConversionKind.Ambiguous,
                "自动转换冲突，请注册具体类型规则。匹配了 " + string.Join("、", best.Select(r => r.Source.FullName)));
            if (best.Length == 1) return new PortTypeCompatibility(PortConversionKind.Implicit, best[0].Warning, best[0]);
            var choices = candidates.Where(r => r.Id != null && FindExplicit(r.Id) == r).ToArray();
            return choices.Length == 0 ? PortTypeCompatibility.Invalid :
                new PortTypeCompatibility(PortConversionKind.Explicit, "需要显式转换节点。", choices: choices);
        }

        private static PortConverterRegistry Defaults()
        {
            var r = new PortConverterRegistry();
            foreach (VariableKind kind in Enum.GetValues(typeof(VariableKind))) r.RegisterInstanceType(GraphVariable.TypeOf(kind));
            foreach (var type in new[] { typeof(object), typeof(ExecutionSignal), typeof(byte), typeof(sbyte), typeof(char),
                typeof(short), typeof(ushort), typeof(uint), typeof(long), typeof(ulong), typeof(double), typeof(decimal) })
                r.RegisterInstanceType(type);
            r.RegisterImplicit<int,long>(v => v, canPreview: true)
                .RegisterImplicit<int,double>(v => v, canPreview: true)
                .RegisterImplicit<float,double>(v => v, canPreview: true)
                .RegisterImplicit<int,float>(v => v, "绝对值超过 16777216 时可能损失整数精度。", true);
            void Rounding<T>(string prefix, Func<T,double> number)
            {
                r.RegisterExplicit<T,int>(prefix + ".truncate", "截断", v => checked((int)Math.Truncate(number(v))), true)
                    .RegisterExplicit<T,int>(prefix + ".round", "四舍五入", v => checked((int)Math.Round(number(v), MidpointRounding.AwayFromZero)), true)
                    .RegisterExplicit<T,int>(prefix + ".floor", "向下取整", v => checked((int)Math.Floor(number(v))), true)
                    .RegisterExplicit<T,int>(prefix + ".ceil", "向上取整", v => checked((int)Math.Ceiling(number(v))), true);
            }
            Rounding<float>("f32.i32", v => v);
            Rounding<double>("f64.i32", v => v);
            r.RegisterExplicit<long,int>("i64.i32", "转为整数", v => checked((int)v), true)
                .RegisterExplicit<double,float>("f64.f32", "转为单精度", v => Finite((float)v), true)
                .RegisterExplicit<string,int>("text.i32", "解析整数", v => int.Parse(v, CultureInfo.InvariantCulture), true)
                .RegisterExplicit<string,float>("text.f32", "解析浮点数", v => Finite(float.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture)), true);
#if !UNITY_5_3_OR_NEWER
            r.RegisterImplicit<System.Numerics.Vector2,System.Numerics.Vector3>(v => new System.Numerics.Vector3(v, 0), canPreview: true)
                .RegisterExplicit<System.Numerics.Vector3,System.Numerics.Vector2>("unity.v3.v2", "取 XY 分量", v => new System.Numerics.Vector2(v.X, v.Y), true);
#endif
#if UNITY_5_3_OR_NEWER
            UnityPortConverters.Register(r);
#endif
            return r;
        }
        private static float Finite(float value) => float.IsInfinity(value) || float.IsNaN(value) ? throw new OverflowException("超出有限浮点数范围。") : value;
    }
}
