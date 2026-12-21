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
using Atom.GraphProcessor;
using Atom.GraphProcessor.Editors;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor.UIElements;

[CustomView(typeof(SampleGraph))]
public class SampleGraphWindow : BaseGraphWindow
{
    private VisualElement tracePanel;

    protected override BaseGraphView NewGraphView() => new SampleGraphView();

    protected override void BuildToolBar()
    {
        base.BuildToolBar();
        tracePanel = null;
        ToolbarLeft.Add(new ToolbarButton(ShowTrace) { text = "追踪", tooltip = "重新求值，点击记录定位节点" });
        ToolbarLeft.Add(new ToolbarButton(Evaluate) { text = "求值", tooltip = "在同一轮内计算所有 Log 节点" });
    }

    private void ShowTrace()
    {
        var run = MathWorkflow.Run((SampleGraphProcessor)GraphProcessor, true);
        tracePanel?.RemoveFromHierarchy();
        tracePanel = CreateOverlay("MathTrace", "求值快照 · 点击定位", () => tracePanel.RemoveFromHierarchy());
        var list = new ScrollView();
        tracePanel.Add(list);
        foreach (var issue in run.report.issues) list.Add(new Label(issue.message));
        if (run.trace != null)
            foreach (var step in run.trace)
            {
                var action = step.action == "cache" ? "复用" : step.action == "error" ? "错误" : "计算";
                AddRow(step.node, $"{action}  #{step.node}  {step.port}  = {step.value}");
            }
        if (run.traceTruncated) list.Add(new Label("仅显示前 4096 条记录"));
        foreach (var output in run.outputs) AddRow(output.node, $"输出  #{output.node}  = {output.value}");

        void AddRow(string id, string label)
        {
            var row = new Button(() =>
            {
                if (!GraphView.NodeViews.TryGetValue(GraphTransaction.ParseId(id), out var view))
                {
                    ShowNotification(new GUIContent("节点已移除，请重新追踪。"));
                    return;
                }
                GraphView.ClearSelection();
                GraphView.AddToSelection(view);
                GraphView.FrameSelection();
            }) { text = label, tooltip = label };
            list.Add(row);
        }
    }

    private void Evaluate()
    {
        var run = MathWorkflow.Run((SampleGraphProcessor)GraphProcessor);
        if (!run.report.IsValid)
        {
            var issue = run.report.issues[0];
            ShowNotification(new GUIContent($"{issue.node} {issue.port} {issue.message}".Trim()));
            return;
        }
        var results = run.outputs.ConvertAll(output => $"Log #{output.node} = {output.value}");
        var message = string.Join("\n", results) + $"\n复用 {run.cacheHits} 次";
        ShowNotification(new GUIContent(message));
    }
}
#endif
