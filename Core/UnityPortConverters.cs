#if UNITY_5_3_OR_NEWER
using UnityEngine;

namespace Atom.GraphProcessor
{
    internal static class UnityPortConverters
    {
        internal static void Register(PortConverterRegistry registry)
        {
            registry.RegisterImplicit<Vector2,Vector3>(v => new Vector3(v.x, v.y, 0), canPreview: true)
                .RegisterExplicit<Vector3,Vector2>("unity.v3.v2", "取 XY 分量", v => new Vector2(v.x, v.y), true);
        }
    }
}
#endif
