#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    internal static class BlueprintArt
    {
        internal static Color ColorOf(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out var color);
            return color;
        }
        internal static void Icon(Image image, string key, int size, string tint = "#c5cbd5")
        {
            Icon(image, key, size, ColorOf(tint));
        }
        internal static void Icon(Image image, string key, int size, Color tint)
        {
            GraphIconRegistry.Resolve(key).Apply(image, tint);
            image.pickingMode = PickingMode.Ignore;
            image.style.width = size;
            image.style.height = size;
            image.style.flexShrink = 0;
        }
        internal static void Arrow(MeshGenerationContext context, Vector2 center, float radius, Color color)
        {
            var p = context.painter2D;
            p.fillColor = color;
            p.BeginPath();
            p.MoveTo(center + new Vector2(-radius, -radius));
            p.LineTo(center + new Vector2(.1f * radius, -radius));
            p.LineTo(center + new Vector2(radius, 0));
            p.LineTo(center + new Vector2(.1f * radius, radius));
            p.LineTo(center + new Vector2(-radius, radius));
            p.ClosePath();
            p.Fill();
        }
        internal static Image Glyph(string key, int size = 16, string tint = "#c5cbd5") => Glyph(key, size, ColorOf(tint));
        internal static Image Glyph(string key, int size, Color tint)
        {
            var image = new Image();
            Icon(image, key, size, tint);
            return image;
        }
        internal static Button ActionButton(string id, string icon, string text, Action action, int width, string hint = null)
        {
            var b = new Button(action) { name = id, tooltip = hint ?? text };
            b.AddToClassList("bp-button");
            b.style.width = width;
            if (icon != null) b.Add(Glyph(icon));
            if (!string.IsNullOrEmpty(text)) b.Add(new Label(text) { pickingMode = PickingMode.Ignore });
            return b;
        }

        internal static VisualElement Spacer() => new VisualElement { style = { flexGrow = 1, minWidth = 0 } };
    }
}
#endif
