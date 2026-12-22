#if UNITY_EDITOR
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    // 在宿主提供的区域内只读展示节点，不挂载到画布，不执行节点逻辑。
    public sealed class GraphNodePreview : VisualElement
    {
        public BaseNodeView View { get; }

        public GraphNodePreview(BaseGraphView graph, BaseNodeProcessor sample)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            if (sample == null) throw new ArgumentNullException(nameof(sample));
            style.height = 160;
            style.overflow = Overflow.Hidden;
            View = CreateView(graph, sample);
            View.style.transformOrigin = new TransformOrigin(0, 0);
            Add(View);
            pickingMode = PickingMode.Ignore;
            View.RegisterCallback<GeometryChangedEvent>(Fit);
            RegisterCallback<GeometryChangedEvent>(Fit);
        }

        internal static BaseNodeView CreateView(BaseGraphView graph, BaseNodeProcessor sample)
        {
            var view = new DefaultNodeView();
            view.BuildPreview(sample, graph);
            view.style.position = Position.Absolute;
            MakeReadOnly(view);
            return view;
        }

        // 测量原始尺寸，缩放结果不参与下一次测量。
        private void Fit(GeometryChangedEvent evt)
        {
            const float padding = 32;
            var size = View.layout.size;
            if (!(size.x > 0 && size.y > 0 && layout.width > padding)) return;
            float scale = Mathf.Min(1, (layout.width - padding) / size.x, 260 / size.y);
            style.height = Mathf.Max(128, Mathf.Ceil(size.y * scale) + padding);
            if (!(layout.height > padding)) return;
            scale = Mathf.Min(scale, (layout.height - padding) / size.y);
            View.style.scale = new Scale(new Vector3(scale, scale, 1));
            View.style.left = (layout.width - size.x * scale) * .5f;
            View.style.top = (layout.height - size.y * scale) * .5f;
        }

        internal static void MakeReadOnly(VisualElement element)
        {
            element.pickingMode = PickingMode.Ignore;
            element.focusable = false;
            foreach (var child in element.hierarchy.Children()) MakeReadOnly(child);
        }
    }
}
#endif
