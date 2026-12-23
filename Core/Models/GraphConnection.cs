using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    // 每张图独立维护已占用的 ID。批量粘贴时，待插入的连线也依次取得不同的 ID。
    public sealed class GraphConnectionIds
    {
        private readonly HashSet<long> used = new HashSet<long>();
        private long next = 1;

        public GraphConnectionIds() { }

        public GraphConnectionIds(IEnumerable<GraphConnection> existing)
        {
            if (existing == null) throw new ArgumentNullException(nameof(existing));
            foreach (var edge in existing)
                if (edge == null || !Add(edge.id)) throw new ArgumentException("已有连线的 ID 为空、重复或无效。", nameof(existing));
        }

        public bool Add(long id)
        {
            if (id <= 0 || !used.Add(id)) return false;
            if (id >= next && id < long.MaxValue) next = id + 1;
            return true;
        }

        public bool Contains(long id) => used.Contains(id);
        public void Remove(long id) => used.Remove(id);

        public long Allocate()
        {
            while (used.Contains(next)) next = Advance(next);
            var result = next;
            next = Advance(next);
            return result;
        }

        private static long Advance(long value) => value == long.MaxValue ? 1 : value + 1;
    }

    [Serializable]
    public abstract class GraphConnectionData { }

    [Serializable]
    public sealed class GraphConnection
    {
#if UNITY_5_3_OR_NEWER
        [UnityEngine.SerializeReference]
#endif
        public GraphConnectionData data;
        public string typeKey;
        public int schemaVersion;
        public long id;
        public long fromNode;
        public string fromPort;
        public long toNode;
        public string toPort;

        public BaseConnectionProcessor CreateProcessor()
        {
            var type = data == null ? null : ViewModelFactory.GetViewModelType(data.GetType());
            return type == null ? new BaseConnectionProcessor(this) : (BaseConnectionProcessor)Activator.CreateInstance(type, this);
        }
    }
}
