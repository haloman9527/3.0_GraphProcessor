using System;
using UnityEngine;

namespace Atom.GraphProcessor
{
    [CreateAssetMenu(menuName = "Atom/Graph/关系图", fileName = "Relation Graph")]
    public sealed class RelationGraphAsset : ScriptableObject, IGraphAsset
    {
        [SerializeField] private Graph data = new Graph(new RelationGraph());
        public Type GraphType => typeof(RelationGraph);
        public Graph LoadGraph() => data;
        public void SaveGraph(Graph graph) => data = graph;
    }
}
