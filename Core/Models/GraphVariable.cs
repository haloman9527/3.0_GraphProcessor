using System;
#if UNITY_5_3_OR_NEWER
using Vector2 = UnityEngine.Vector2;
using Vector3 = UnityEngine.Vector3;
using Vector4 = UnityEngine.Vector4;
using Color = UnityEngine.Color;
#else
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;
using Color = Atom.GraphProcessor.InternalColor;
#endif

namespace Atom.GraphProcessor
{
    public enum VariableScope { Local, Input, Output }
    public enum VariableKind { Float, Int, Bool, String, Vector2, Vector3, Color, Vector4 }

    [Serializable]
    public sealed class GraphVariable
    {
        public string id = Guid.NewGuid().ToString("N");
        public string name = string.Empty, description = string.Empty, category = string.Empty;
        public bool readOnly, exposed;
        public VariableScope scope;
        public VariableKind kind;

        // Unity 不会序列化装箱的值。向量、颜色与标量使用同一组分量，跨宿主保留相同布局。
#if UNITY_5_3_OR_NEWER
        [UnityEngine.SerializeField]
#endif
        private float x, y, z, w = 1;
#if UNITY_5_3_OR_NEWER
        [UnityEngine.SerializeField]
#endif
        private int integer;
#if UNITY_5_3_OR_NEWER
        [UnityEngine.SerializeField]
#endif
        private bool boolean;
#if UNITY_5_3_OR_NEWER
        [UnityEngine.SerializeField]
#endif
        private string text = string.Empty;

        public Type ValueType => TypeOf(kind);
        internal static Type TypeOf(VariableKind kind) => kind switch
        {
            VariableKind.Float => typeof(float), VariableKind.Int => typeof(int),
            VariableKind.Bool => typeof(bool), VariableKind.String => typeof(string),
            VariableKind.Vector2 => typeof(Vector2), VariableKind.Vector3 => typeof(Vector3),
            VariableKind.Color => typeof(Color), VariableKind.Vector4 => typeof(Vector4), _ => typeof(object)
        };

        public object Value
        {
            get => kind switch
            {
                VariableKind.Float => x, VariableKind.Int => integer,
                VariableKind.Bool => boolean, VariableKind.String => text ?? string.Empty,
                VariableKind.Vector2 => new Vector2(x, y), VariableKind.Vector3 => new Vector3(x, y, z),
                VariableKind.Color => new Color(x, y, z, w),
                VariableKind.Vector4 => new Vector4(x, y, z, w),
                _ => throw new InvalidOperationException("未知变量类型。")
            };
            set
            {
                if (ValueType == typeof(object) || !ValueType.IsInstanceOfType(value))
                    throw new ArgumentException($"变量「{name}」需要 {kind} 类型的值。");
                switch (value)
                {
                    case int i: integer = i; break;
                    case bool b: boolean = b; break;
                    case string s: text = s; break;
                    case float f: Components(f); break;
#if UNITY_5_3_OR_NEWER
                    case Vector2 v2: Components(v2.x, v2.y); break;
                    case Vector3 v3: Components(v3.x, v3.y, v3.z); break;
                    case Vector4 v4: Components(v4.x, v4.y, v4.z, v4.w); break;
                    case Color c: Components(c.r, c.g, c.b, c.a); break;
#else
                    case Vector2 v2: Components(v2.X, v2.Y); break;
                    case Vector3 v3: Components(v3.X, v3.Y, v3.Z); break;
                    case Vector4 v4: Components(v4.X, v4.Y, v4.Z, v4.W); break;
                    case Color c: Components(c.r, c.g, c.b, c.a); break;
#endif
                }
            }
        }

        private void Components(float a, float b = 0, float c = 0, float d = 1)
        {
            bool Invalid(float v) => float.IsNaN(v) || float.IsInfinity(v);
            if (Invalid(a) || Invalid(b) || Invalid(c) || Invalid(d))
                throw new ArgumentException($"变量「{name}」需要有限的数值。");
            x = a;
            y = b;
            z = c;
            w = d;
        }

        public GraphVariable Copy() => (GraphVariable)MemberwiseClone();

        internal bool SameAs(GraphVariable other) => other != null && id == other.id && name == other.name &&
            category == other.category && description == other.description && kind == other.kind &&
            scope == other.scope && readOnly == other.readOnly && exposed == other.exposed && Equals(Value, other.Value);
    }

    // 加载时先构建端口再绑定所属图，需要保留引用创建时的类型以验证历史连线。
    [Serializable, NodeMenu("变量", hidden = true), NodeTitleColor(.88f, .56f, .21f)]
    public sealed class GraphVariableNode : BaseNode
    {
#if UNITY_5_3_OR_NEWER
        [UnityEngine.HideInInspector]
#endif
        public string variableId;
#if UNITY_5_3_OR_NEWER
        [UnityEngine.HideInInspector]
#endif
        public bool write;
#if UNITY_5_3_OR_NEWER
        [UnityEngine.HideInInspector]
#endif
        public VariableKind kind;
    }
}
