#if UNITY_EDITOR
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    internal sealed class GraphMiniMapController
    {
        private readonly BaseGraphView view;
        private const float MiniMapWidth = 208;
        private const float MiniMapHeight = 140;
        private const float MiniMapInset = 10;
        private MiniMap miniMap;
        internal GraphMiniMapController(BaseGraphView view)
        {
            this.view = view;
            view.RegisterCallback<GeometryChangedEvent>(evt =>
            {
                if (evt.oldRect.size != evt.newRect.size) PositionMiniMap();
            });
        }

        internal bool Active
        {
            get => miniMap != null;
            set
            {
                if (value == false && miniMap != null)
                {
                    view.Remove(miniMap);
                    miniMap = null;
                }

                if (value == true && miniMap == null)
                {
                    miniMap = new MiniMap()
                    {
                        // Unity 重绘时会按这两个上限重新设置外框，必须与停靠尺寸一致。
                        maxWidth = MiniMapWidth,
                        maxHeight = MiniMapHeight,
                        anchored = true,
                    };
                    view.Add(miniMap);
                    PositionMiniMap();
                }
            }
        }

        private void PositionMiniMap()
        {
            if (miniMap == null || !miniMap.anchored || !(view.layout.width > 0 && view.layout.height > 0))
                return;

            bool visible = view.layout.width >= 390 && view.layout.height >= 300;
            miniMap.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible) return;

            miniMap.SetPosition(new Rect(view.layout.width - MiniMapWidth - MiniMapInset,
                view.layout.height - MiniMapHeight - MiniMapInset, MiniMapWidth, MiniMapHeight));
        }
    }
}
#endif
