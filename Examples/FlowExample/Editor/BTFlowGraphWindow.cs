#if UNITY_EDITOR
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

using Atom.GraphProcessor.Editors;

[CustomView(typeof(FlowGraph))]
public class BTGraphWindow : BaseGraphWindow
{
    protected override GraphEditorElement CreateEditor() => new BTGraphEditorElement();
}

public sealed class BTGraphEditorElement : GraphEditorElement
{
    protected override BaseGraphView NewGraphView()
    {
        return new BTGraphView();
    }
}
#endif