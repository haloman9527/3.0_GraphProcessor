#if UNITY_EDITOR
using Atom.GraphProcessor;
using Atom.GraphProcessor.Editors;
using UnityEngine.UIElements;

[CustomView(typeof(FloatNode))]
public class FloatNodeView : BaseNodeView
{
    // 兼容旧扩展读取数值框，控件由统一端口工厂创建。
    public FloatField valueField => PortViews[ConstValues.FLOW_OUT_PORT_NAME].Q<FloatField>("Default-value");
}
#endif
