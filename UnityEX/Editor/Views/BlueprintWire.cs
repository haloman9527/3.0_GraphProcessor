#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    // 绘制、点选和框选共用同一组贝塞尔控制点。保留 GraphView 的端点跟踪和拖线流程。
    internal sealed class BlueprintWire : BetterEdgeControl
    {
        private readonly Edge edge;
        private readonly System.Action<MeshGenerationContext> drawStandard;
        private bool UseCurve => (edge?.output ?? edge?.input) is BasePortView port && (port.ViewModel is BlueprintPort || port.ViewModel?.Owner?.Header != null || port.ViewModel != null && port.ViewModel.ValueMode != PortValueMode.None) &&
            (edge.input == null || edge.output == null || edge.input.node != edge.output.node);

        public BlueprintWire(Edge owner) : base(owner)
        {
            edge = owner;
            drawStandard = generateVisualContent;
            generateVisualContent = DrawWire;
        }

        protected override void ComputeControlPoints()
        {
            base.ComputeControlPoints();
            if (!UseCurve) return;
            var p = controlPoints;
            var delta = to - from;
            Vector2 Handle(Orientation direction) => direction == Orientation.Horizontal
                ? Vector2.right * Mathf.Clamp(Mathf.Abs(delta.x) * .48f, 38, 180)
                : Vector2.up * Mathf.Clamp(Mathf.Abs(delta.y) * .48f, 38, 180);
            p[1] = from + Handle(outputOrientation);
            p[2] = to - Handle(inputOrientation);
        }

        private Vector2 Local(int index) => controlPoints[index] - layout.position;

        private void DrawWire(MeshGenerationContext context)
        {
            if (edgeWidth <= 0 || from == to) return;
            if (!UseCurve) { drawStandard?.Invoke(context); return; }
            bool flow = (edge?.output ?? edge?.input)?.ClassListContains("gp-exec") == true;
            var pen = context.painter2D;
            pen.strokeColor = edge.output == null ? inputColor : outputColor;
            pen.lineWidth = edgeWidth > 3 ? 5 : flow ? 3.6f : 2.6f;
            pen.lineCap = LineCap.Round;
            pen.BeginPath();
            pen.MoveTo(Local(0));
            pen.BezierCurveTo(Local(1), Local(2), Local(3));
            pen.Stroke();
        }

        public override bool ContainsPoint(Vector2 localPoint) => UseCurve ? Hit(localPoint, default, false) : base.ContainsPoint(localPoint);
        public override bool Overlaps(Rect rectangle) => UseCurve ? Hit(default, rectangle, true) : base.Overlaps(rectangle);

        private static bool Intersects(Rect rect, Vector2 start, Vector2 end)
        {
            var delta = end - start;
            var mid = (end + start) * .5f - rect.center;
            if (Mathf.Abs(mid.x) * 2 > rect.width + Mathf.Abs(delta.x) || Mathf.Abs(mid.y) * 2 > rect.height + Mathf.Abs(delta.y)) return false;
            return Mathf.Abs(mid.x * delta.y - mid.y * delta.x) * 2 <= rect.width * Mathf.Abs(delta.y) + rect.height * Mathf.Abs(delta.x);
        }

        private bool Hit(Vector2 point, Rect box, bool selectBox)
        {
            var a = Local(0);
            var b = Local(1);
            var c = Local(2);
            var d = Local(3);
            if (!selectBox && ((a - point).sqrMagnitude < 64 || (d - point).sqrMagnitude < 64)) return false;
            int steps = Mathf.Clamp(Mathf.CeilToInt((d - a).magnitude / 12), 16, 96);
            var prev = a;
            for (int k = 1; k <= steps; k++)
            {
                float t = (float)k / steps, u = 1 - t;
                var next = u*u*u*a + 3*u*u*t*b + 3*u*t*t*c + t*t*t*d;
                if (selectBox ? box.Contains(prev) || box.Contains(next) || Intersects(box, prev, next)
                              : HandleUtility.DistancePointLine(point, prev, next) <= 7.5f) return true;
                prev = next;
            }
            return false;
        }
    }
}
#endif
