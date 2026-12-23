#region 注 释

/***
 *
 *  Title:
 *
 *  Description:
 *
 *  Date:
 *  Version:
 *  Writer: 半只龙虾人
 *  Github: https://github.com/haloman9527
 *  Blog: https://www.haloman.net/
 *
 */

#endregion

using Atom.GraphProcessor;
using System;
using Sirenix.OdinInspector;
using UnityEngine;

[CreateAssetMenu]
public class SampleGraphAsset : ScriptableObject, ISubGraphAsset
{
    [SerializeField]
    private Graph data = new Graph(new SampleGraph());

    public Type GraphType => typeof(SampleGraph);

    public void SaveGraph(Graph graph) => this.data = graph;

    public Graph LoadGraph() => data;

    [Button]
    public void Reset()
    {
        SaveGraph(new Graph(new SampleGraph()));
    }
}
