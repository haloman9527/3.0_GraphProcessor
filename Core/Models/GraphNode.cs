using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    [Serializable]
    public abstract class GraphNodeData { }

    [Serializable]
    public sealed class GraphNode
    {
#if UNITY_5_3_OR_NEWER
        [UnityEngine.SerializeReference]
#endif
        public GraphNodeData data;
#if UNITY_5_3_OR_NEWER
        [UnityEngine.SerializeField]
#endif
        internal string typeKey;
#if UNITY_5_3_OR_NEWER
        [UnityEngine.SerializeField]
#endif
        internal int schemaVersion;
        public string TypeKey => typeKey;
        public int SchemaVersion => schemaVersion;
        public long id;
        public InternalVector2Int position;
        public string title;
        public List<GraphPort> ports = new List<GraphPort>();

        public GraphNode() { }
        public GraphNode(long id, GraphNodeData data, InternalVector2Int position = default)
        {
            this.id = id;
            this.data = data ?? throw new ArgumentNullException(nameof(data));
            this.position = position;
            typeKey = data.GetType().FullName;
            schemaVersion = 1;
        }
    }
}
