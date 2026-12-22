using System;
using UnityEngine;

namespace Atom.GraphProcessor
{
    [CreateAssetMenu(menuName = "Atom/Graph/关系图", fileName = "Relation Graph")]
    public sealed class RelationGraphAsset : ScriptableObject, IGraphAsset
    {
        [SerializeField] private RelationGraph data = new RelationGraph();
        public Type GraphType => typeof(RelationGraph);
        public BaseGraph LoadGraph() => data;
        public void SaveGraph(BaseGraph graph) => data = (RelationGraph)graph;
    }
}
