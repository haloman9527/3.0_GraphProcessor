using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Atom.GraphProcessor.Editors
{
    [CustomPropertyDrawer(typeof(GraphIconAttribute))]
    public sealed class GraphIconDrawer : PropertyDrawer
    {
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (property.propertyType != SerializedPropertyType.String)
            {
                EditorGUI.LabelField(position, label.text, "图标字段必须是字符串");
                return;
            }
            using var scope = new EditorGUI.PropertyScope(position, label, property);
            var rect = EditorGUI.PrefixLabel(position, scope.content);
            var value = property.stringValue;
            var preview = new Rect(rect.x, rect.y, rect.height, rect.height);
            if (!property.hasMultipleDifferentValues && GraphIconRegistry.TryResolve(value, out var icon))
                GUI.DrawTextureWithTexCoords(preview, icon.Texture, icon.UV);
            rect.xMin += rect.height + 4;
            var text = property.hasMultipleDifferentValues ? "—" : string.IsNullOrEmpty(value) ? "默认图标" : value;
            if (!GUI.Button(rect, new GUIContent(text, value), EditorStyles.popup)) return;
            // 选择器异步返回，重新获取属性以免持有已释放的 SerializedProperty。
            var targets = property.serializedObject.targetObjects;
            var path = property.propertyPath;
            GraphIconPicker.Pick(value, key =>
            {
                if (targets.Any(target => !target)) return;
                using var serialized = new SerializedObject(targets);
                var field = serialized.FindProperty(path);
                if (field == null || field.propertyType != SerializedPropertyType.String) return;
                field.stringValue = key;
                serialized.ApplyModifiedProperties();
            });
        }
    }
}
