#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    internal static class BlueprintCurve
    {
        internal static void AddTo(VisualElement parent, BaseNodeProcessor node, GraphViewContext context, bool preview = false)
        {
            var parameter = (context.Session.Graph as IBlueprintCurveProvider)?.CurveParameter(node.Model);
            if (parameter == null) return;
            var field = context.ResolveDefinition(node)?.Find(parameter);
            if (field == null) return;
            var chart = new VisualElement { name = "CurvePreview", pickingMode = PickingMode.Ignore };
            chart.AddToClassList("bp-curve");
            void Repaint(GraphChangeSet change) { if (change.HasDirectChange(node.ID)) chart.MarkDirtyRepaint(); }
            if (!preview)
            {
                chart.RegisterCallback<AttachToPanelEvent>(_ => context.Watch(node.ID, Repaint));
                chart.RegisterCallback<DetachFromPanelEvent>(_ => context.Unwatch(node.ID, Repaint));
            }
            chart.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D;
                Vector2 Pt(float x, float y) => new Vector2(chart.contentRect.x + chart.contentRect.width * x / 200, chart.contentRect.y + chart.contentRect.height * y / 54);
                p.lineWidth = 1;
                p.strokeColor = BlueprintArt.ColorOf("#343c43");
                p.BeginPath();
                for (int x = 40; x < 200; x += 40) { p.MoveTo(Pt(x, 0)); p.LineTo(Pt(x, 54)); }
                for (int y = 18; y < 54; y += 18) { p.MoveTo(Pt(0, y)); p.LineTo(Pt(200, y)); }
                p.Stroke();
                var mode = field.Read(node.Model) as string;
                int height = mode == "恒定" ? 9 : 45;
                p.BeginPath();
                p.MoveTo(Pt(9, 9));
                if (mode == "线性衰减" || mode == "恒定") p.LineTo(Pt(191, height));
                else p.BezierCurveTo(Pt(88, 9), Pt(110, 45), Pt(191, 45));
                p.lineWidth = 2;
                p.strokeColor = BlueprintArt.ColorOf("#7de3a1");
                p.Stroke();
                p.LineTo(Pt(191, 54)); p.LineTo(Pt(9, 54)); p.ClosePath();
                p.fillColor = BlueprintArt.ColorOf("#74e7ac19"); p.Fill();
                p.fillColor = BlueprintArt.ColorOf("#95ecbb");
                p.BeginPath(); p.Arc(Pt(9, 9), 3, 0, 360); p.Fill();
                p.BeginPath(); p.Arc(Pt(191, height), 3, 0, 360); p.Fill();
            };
            parent.Add(chart);
        }
    }
}
#endif
