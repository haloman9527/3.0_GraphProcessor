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
using Atom;
using Atom.GraphProcessor.Editors;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

[CustomView(typeof(FloatNode))]
public class FloatNodeView : BaseNodeView
{
    public FloatField valueField;

    public FloatNodeView()
    {
        valueField = new FloatField { isDelayed = true };
        valueField.style.marginLeft = 3;
        valueField.style.marginRight = 3;
        valueField.RegisterValueChangedCallback(OnFloatFieldChanged);
        controls.Add(valueField);
    }

    protected override void DoInit()
    {
        base.DoInit();
        var v = ViewModel as FloatNodeProcessor;
        this.valueField.SetValueWithoutNotify(v.Value);
        this.ViewModel.RegisterValueChanged<float>(nameof(FloatNode.num), OnFloatNumChanged);
    }

    protected override void DoUnInit()
    {
        this.ViewModel.UnregisterValueChanged<float>(nameof(FloatNode.num), OnFloatNumChanged);
        base.DoUnInit();
    }

    private void OnFloatFieldChanged(ChangeEvent<float> evt)
    {
        var v = ViewModel as FloatNodeProcessor;
        var before = v.Value;
        var after = evt.newValue;
        if (before.Equals(after)) return;
        try { Owner.Context.SetParameter(v, "value", after); }
        catch (System.ArgumentException ex)
        {
            valueField.SetValueWithoutNotify(before);
            Owner.Context.graphWindow.ShowNotification(new UnityEngine.GUIContent(ex.Message));
        }
    }

    private void OnFloatNumChanged(ViewModel.ValueChangedArg<float> arg)
    {
        valueField.SetValueWithoutNotify(arg.newValue);
    }
}
#endif
