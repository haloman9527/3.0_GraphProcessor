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

#if UNITY_EDITOR
using Atom.GraphProcessor.Editors;


[CustomView(typeof(SampleGraph))]
public class SampleGraphWindow : BaseGraphWindow
{
    protected override GraphEditorElement CreateEditor() => new SampleGraphEditorElement();
}

public sealed class SampleGraphEditorElement : GraphEditorElement
{
    protected override BaseGraphView NewGraphView() => new SampleGraphView();

}
#endif
