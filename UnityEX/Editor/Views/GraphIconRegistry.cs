using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    public readonly struct GraphIcon
    {
        public readonly Texture2D Texture;
        public readonly Rect UV;
        public readonly bool Tintable;
        internal GraphIcon(Texture2D texture, Rect uv, bool tintable)
        {
            Texture = texture;
            UV = uv;
            Tintable = tintable;
        }

        public void Apply(Image target, Color tint)
        {
            // 节点库复用行时必须同时重设图集区域和颜色。
            target.image = Texture;
            target.uv = UV;
            target.tintColor = Tintable ? tint : Color.white;
            target.scaleMode = ScaleMode.ScaleToFit;
        }
    }

    public static class GraphIconRegistry
    {
        private static readonly string[] AtlasKeys = ("atom ice help graph undo redo fit full panel left float search path minus plus close " +
            "bolt target curve damage number layers reset unlink config").Split(' ');
        private static readonly string[] UnityNames = {
            "GameObject Icon", "Prefab Icon", "SceneAsset Icon", "ScriptableObject Icon", "TextAsset Icon", "cs Script Icon",
            "Transform Icon", "Camera Icon", "Light Icon", "AudioSource Icon", "AudioClip Icon", "Animation Icon", "Animator Icon",
            "Material Icon", "Mesh Icon", "Texture2D Icon", "Sprite Icon", "ParticleSystem Icon", "Rigidbody Icon", "BoxCollider Icon",
            "Folder Icon", "Settings", "Search Icon", "PlayButton", "PauseButton", "Refresh", "Favorite", "console.warnicon", "console.erroricon"
        };
        private static readonly Dictionary<string, (Texture2D texture, string path, bool tint)> Custom =
            new Dictionary<string, (Texture2D, string, bool)>(StringComparer.Ordinal);
        private static Texture2D atlas;
        internal static event Action Changed;
        public static IEnumerable<string> BuiltinKeys => AtlasKeys.Concat(new[] { "log" });
        public static IEnumerable<string> RegisteredKeys => Custom.Keys.OrderBy(k => k, StringComparer.Ordinal);
        public static IEnumerable<string> UnityKeys => UnityNames.Where(n => UnityTexture(n)).Select(n => "unity:" + n);

        public static void Register(string key, Texture2D texture, bool tintable = false)
        {
            if (!texture) throw new ArgumentNullException(nameof(texture));
            Add(key, texture, null, tintable);
        }

        // 初始化时可注册路径，首次绘制时再由 AssetDatabase 加载。
        public static void Register(string key, string path, bool tintable = false)
        {
            if (!IsAssetPath(path)) throw new ArgumentException("请使用 Assets/ 或 Packages/ 下的纹理路径。", nameof(path));
            Add(key, null, path, tintable);
        }

        private static bool IsAssetPath(string key) => !string.IsNullOrEmpty(key) &&
            (key.StartsWith("Assets/", StringComparison.Ordinal) || key.StartsWith("Packages/", StringComparison.Ordinal)) &&
            !key.Contains("\\") && !key.Split('/').Any(x => x == ".." || x == "." || x.Length == 0);

        private static void Add(string key, Texture2D texture, string path, bool tintable)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Trim() != key || key.Contains(":") || key.Contains("/") ||
                key.Any(char.IsControl) || BuiltinKeys.Contains(key) || Custom.ContainsKey(key))
                throw new ArgumentException("图标键无效、已注册或与内置名称冲突。", nameof(key));
            Custom.Add(key, (texture, path, tintable));
            Changed?.Invoke();
        }

        public static bool Unregister(string key)
        {
            if (key == null || !Custom.Remove(key)) return false;
            Changed?.Invoke();
            return true;
        }

        private static Texture2D UnityTexture(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Contains("/") || name.Contains("\\")) return null;
            // 类型图标由 Unity 按当前主题选择，工具栏图标再按资源名查找。
            if (name.EndsWith(" Icon", StringComparison.Ordinal))
            {
                var type = name switch
                {
                    "GameObject Icon" => typeof(GameObject), "Transform Icon" => typeof(Transform),
                    "Camera Icon" => typeof(Camera), "Light Icon" => typeof(Light),
                    "SceneAsset Icon" => typeof(SceneAsset), "ScriptableObject Icon" => typeof(ScriptableObject),
                    "TextAsset Icon" => typeof(TextAsset), "cs Script Icon" => typeof(MonoScript),
                    "AudioSource Icon" => typeof(AudioSource), "AudioClip Icon" => typeof(AudioClip),
                    "Animation Icon" => typeof(Animation), "Animator Icon" => typeof(Animator),
                    "Material Icon" => typeof(Material), "Mesh Icon" => typeof(Mesh),
                    "Texture2D Icon" => typeof(Texture2D), "Sprite Icon" => typeof(Sprite),
                    "ParticleSystem Icon" => typeof(ParticleSystem), "Rigidbody Icon" => typeof(Rigidbody),
                    "BoxCollider Icon" => typeof(BoxCollider), _ => null
                };
                if (type != null && EditorGUIUtility.ObjectContent(null, type).image is Texture2D texture) return texture;
            }
            var found = EditorGUIUtility.FindTexture(name);
            if (found) return found;
            if (EditorGUIUtility.isProSkin && EditorGUIUtility.Load("Icons/d_" + name + ".png") is Texture2D dark) return dark;
            return EditorGUIUtility.Load("Icons/" + name + ".png") as Texture2D;
        }

        public static bool TryResolve(string key, out GraphIcon icon)
        {
            icon = default;
            if (string.IsNullOrWhiteSpace(key)) return false;
            int index = Array.IndexOf(AtlasKeys, key == "log" ? "layers" : key);
            if (index >= 0)
            {
                if (!atlas) atlas = Resources.Load<Texture2D>("GraphProcessor/Textures/BlueprintIcons");
                if (!atlas) return false;
                icon = new GraphIcon(atlas, new Rect(index % 8 / 8f, (3 - index / 8) / 4f, 1f / 8, .25f), true);
                return true;
            }
            Texture2D source = null;
            bool tintable = false;
            if (Custom.TryGetValue(key, out var item))
            {
                source = item.path == null ? item.texture : AssetDatabase.LoadAssetAtPath<Texture2D>(item.path);
                tintable = item.tint;
            }
            else if (key.StartsWith("unity:", StringComparison.Ordinal) && key.Length > 6)
                source = UnityTexture(key.Substring(6));
            else if (IsAssetPath(key)) source = AssetDatabase.LoadAssetAtPath<Texture2D>(key);
            if (!source) return false;
            icon = new GraphIcon(source, new Rect(0, 0, 1, 1), tintable);
            return true;
        }

        public static GraphIcon Resolve(string key)
        {
            if (!TryResolve(key, out var icon)) TryResolve("graph", out icon);
            return icon;
        }
    }
}
