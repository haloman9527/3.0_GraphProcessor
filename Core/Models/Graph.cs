using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    [Serializable]
    public class GraphData { }

    [Serializable]
    public sealed class Graph
    {
#if UNITY_5_3_OR_NEWER
        [UnityEngine.SerializeReference]
#endif
        public GraphData data;
        public float zoom = 1;
        public InternalVector2Int pan;
        public List<GraphNode> nodes = new List<GraphNode>();
        // 列表顺序就是分支的执行顺序。
        public List<GraphConnection> connections = new List<GraphConnection>();
        public List<GraphVariable> variables = new List<GraphVariable>();
        public List<Group> groups = new List<Group>();
        public List<StickyNote> notes = new List<StickyNote>();

        public Graph() : this(new GraphData()) { }
        public Graph(GraphData data) => this.data = data ?? throw new ArgumentNullException(nameof(data));

        public BaseGraphProcessor CreateProcessor()
        {
            var type = data == null ? null : ViewModelFactory.GetViewModelType(data.GetType());
            return type == null ? new BaseGraphProcessor(this) : (BaseGraphProcessor)Activator.CreateInstance(type, this);
        }
    }
}
