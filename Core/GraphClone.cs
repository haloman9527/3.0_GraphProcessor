using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;

namespace Atom.GraphProcessor
{
    public static class GraphRuntimeUtil
    {
        public static Graph Clone(this Graph graph)
        {
            return graph == null ? null : (Graph)CloneObject(graph, new Dictionary<object, object>(ReferenceEqualityComparer.Instance));
        }

        internal static object CloneValue(object value) => value == null || IsImmutable(value.GetType())
            ? value : CloneObject(value, new Dictionary<object, object>(ReferenceEqualityComparer.Instance));

        // 数组和列表保留顺序，字典按键匹配。循环引用按对象对记录，避免递归回到同一对。
        internal static bool SameValue(object left, object right) => SameValue(left, right, null);

        private static bool SameValue(object left, object right, HashSet<(object, object)> seen)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.GetType() != right.GetType()) return false;
            var type = left.GetType();
            if (left is Type || left is Delegate || IsImmutable(type)) return left.Equals(right);
#if UNITY_5_3_OR_NEWER
            if (left is UnityEngine.Object asset) return asset == (UnityEngine.Object)right;
            if (left is UnityEngine.AnimationCurve curve)
            {
                var other = (UnityEngine.AnimationCurve)right;
                return curve.preWrapMode == other.preWrapMode && curve.postWrapMode == other.postWrapMode &&
                       SameValue(curve.keys, other.keys, seen);
            }
#endif
            if (!type.IsValueType)
            {
                seen ??= new HashSet<(object, object)>(PairComparer.Instance);
                if (!seen.Add((left, right))) return true;
            }
            if (left is IDictionary map)
            {
                var other = (IDictionary)right;
                var comparer = type.GetProperty("Comparer");
                if (map.Count != other.Count || !Equals(comparer?.GetValue(map), comparer?.GetValue(other))) return false;
                foreach (DictionaryEntry entry in map)
                    if (!other.Contains(entry.Key) || !SameValue(entry.Value, other[entry.Key], seen)) return false;
                return true;
            }
            if (left is Array array)
            {
                var other = (Array)right;
                for (int d = 0; d < array.Rank; d++)
                    if (array.GetLength(d) != other.GetLength(d) || array.GetLowerBound(d) != other.GetLowerBound(d)) return false;
                var values = other.GetEnumerator();
                foreach (var item in array)
                    if (!values.MoveNext() || !SameValue(item, values.Current, seen)) return false;
                return true;
            }
            if (left is IList list)
            {
                var other = (IList)right;
                if (list.Count != other.Count) return false;
                for (int i = 0; i < list.Count; i++)
                    if (!SameValue(list[i], other[i], seen)) return false;
                return true;
            }
            foreach (var field in BusinessFields(type))
                if (!SameValue(field.GetValue(left), field.GetValue(right), seen)) return false;
            return true;
        }

        private sealed class PairComparer : IEqualityComparer<(object, object)>
        {
            internal static readonly PairComparer Instance = new PairComparer();
            public bool Equals((object, object) x, (object, object) y) =>
                ReferenceEquals(x.Item1, y.Item1) && ReferenceEquals(x.Item2, y.Item2);
            public int GetHashCode((object, object) pair) => unchecked(
                ReferenceEqualityComparer.Instance.GetHashCode(pair.Item1) * 397 ^ ReferenceEqualityComparer.Instance.GetHashCode(pair.Item2));
        }

        private static object CloneObject(object source, IDictionary<object, object> visited)
        {
            if (source == null)
                return null;

            var type = source.GetType();
#if UNITY_5_3_OR_NEWER
            if (source is UnityEngine.Object) return source;
            // 曲线持有原生资源，不能逐字段复制内部指针。
            if (source is UnityEngine.AnimationCurve curve)
            {
                if (visited.TryGetValue(curve, out var known)) return known;
                var copy = new UnityEngine.AnimationCurve(curve.keys) { preWrapMode = curve.preWrapMode, postWrapMode = curve.postWrapMode };
                visited[curve] = copy;
                return copy;
            }
#endif
            if (source is Type || source is Delegate || IsImmutable(type))
                return source;

            if (visited.TryGetValue(source, out var existing))
                return existing;

            if (type.IsArray)
            {
                var sourceArray = (Array)source;
                var cloneArray = (Array)sourceArray.Clone();
                visited[source] = cloneArray;
                if (ContainsReferences(type.GetElementType()))
                {
                    var indices = new int[sourceArray.Rank];
                    void CopyDimension(int dimension)
                    {
                        for (int i = sourceArray.GetLowerBound(dimension); i <= sourceArray.GetUpperBound(dimension); i++)
                        {
                            indices[dimension] = i;
                            if (dimension + 1 < indices.Length) CopyDimension(dimension + 1);
                            else cloneArray.SetValue(CloneObject(sourceArray.GetValue(indices), visited), indices);
                        }
                    }
                    CopyDimension(0);
                }

                return cloneArray;
            }

            if (source is IList sourceList)
            {
                var cloneList = (IList)CreateInstance(type);
                visited[source] = cloneList;
                foreach (var item in sourceList)
                {
                    cloneList.Add(CloneObject(item, visited));
                }

                return cloneList;
            }

            if (source is IDictionary sourceDictionary)
            {
                var comparer = type.GetProperty("Comparer");
                var constructor = comparer == null ? null : type.GetConstructor(new[] { comparer.PropertyType });
                var cloneDictionary = (IDictionary)(constructor == null ? CreateInstance(type) : constructor.Invoke(new[] { comparer.GetValue(source) }));
                visited[source] = cloneDictionary;
                foreach (DictionaryEntry entry in sourceDictionary)
                {
                    var key = CloneObject(entry.Key, visited);
                    var value = CloneObject(entry.Value, visited);
                    cloneDictionary.Add(key, value);
                }

                return cloneDictionary;
            }

            if (type.IsValueType && !ContainsReferences(type)) return source;

            var clone = CreateInstance(type);
            visited[source] = clone;

            foreach (var field in GetAllFields(type))
            {
                if (field.IsStatic)
                    continue;

                field.SetValue(clone, CloneObject(field.GetValue(source), visited));
            }

            return clone;
        }

        private static bool ContainsReferences(Type type)
        {
            if (!type.IsValueType) return true;
            if (type.IsPointer || IsImmutable(type)) return false;
            foreach (var field in GetAllFields(type))
                if (ContainsReferences(field.FieldType)) return true;
            return false;
        }

        private static bool IsImmutable(Type type)
        {
            return type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(Type);
        }

        private static object CreateInstance(Type type)
        {
            try
            {
                return Activator.CreateInstance(type, true);
            }
            catch
            {
#if NET8_0_OR_GREATER
                return System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
#else
                return FormatterServices.GetUninitializedObject(type);
#endif
            }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, FieldInfo[]> FieldCache = new System.Collections.Concurrent.ConcurrentDictionary<Type, FieldInfo[]>();
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, FieldInfo[]> BusinessCache = new System.Collections.Concurrent.ConcurrentDictionary<Type, FieldInfo[]>();
        internal static FieldInfo[] BusinessFields(Type type) => BusinessCache.GetOrAdd(type,
            t => Array.FindAll(GetAllFields(t), f => !f.IsDefined(typeof(NonSerializedAttribute), false)));
        internal static bool SameBusinessData(object left, object right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.GetType() != right.GetType()) return false;
            foreach (var field in BusinessFields(left.GetType()))
                if (!SameValue(field.GetValue(left), field.GetValue(right))) return false;
            return true;
        }
        internal static bool HasInstanceFields(Type type) => BusinessFields(type).Length != 0;
        private static FieldInfo[] GetAllFields(Type type) => FieldCache.GetOrAdd(type, CollectFields);

        private static FieldInfo[] CollectFields(Type type)
        {
            var result = new List<FieldInfo>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            while (type != null && type != typeof(object))
            {
                foreach (var field in type.GetFields(flags))
                {
                    result.Add(field);
                }

                type = type.BaseType;
            }
            return result.ToArray();
        }

        internal sealed class ReferenceEqualityComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceEqualityComparer Instance = new ReferenceEqualityComparer();

            public new bool Equals(object x, object y)
            {
                return ReferenceEquals(x, y);
            }

            public int GetHashCode(object obj)
            {
                return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
            }
        }
    }
}
