using System;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    public sealed class GraphIconPicker : EditorWindow
    {
        private Action<string> onPick;
        private string selected;
        private ToolbarSearchField search;
        private ScrollView grid;
        private Label status;
        private Button confirm, copy;
        private Image preview;
        private TextField keyField;

        [MenuItem("Tools/Atom Graph/图标库")]
        public static void OpenLibrary()
        {
            var library = Resources.FindObjectsOfTypeAll<GraphIconPicker>().FirstOrDefault(w => w.onPick == null);
            if (!library) library = CreateInstance<GraphIconPicker>();
            library.titleContent = new GUIContent("Atom Graph · 图标库");
            library.Show();
            library.Focus();
        }

        public static void Pick(string current, Action<string> onPick)
        {
            var picker = CreateInstance<GraphIconPicker>();
            picker.onPick = onPick ?? throw new ArgumentNullException(nameof(onPick));
            picker.selected = current;
            picker.titleContent = new GUIContent("选择图标");
            picker.ShowUtility();
        }

        private void OnEnable()
        {
            minSize = new Vector2(410, 330);
            GraphIconRegistry.Changed += Refresh;
            EditorApplication.projectChanged += Refresh;
        }

        private void OnDisable()
        {
            GraphIconRegistry.Changed -= Refresh;
            EditorApplication.projectChanged -= Refresh;
        }

        public void CreateGUI()
        {
            var root = rootVisualElement;
            root.Clear();
            var bar = new Toolbar();
            search = new ToolbarSearchField { name = "IconSearch", tooltip = "搜索图标键或 Unity 名称" };
            search.style.flexGrow = 1;
            search.RegisterValueChangedCallback(_ => Refresh());
            bar.Add(search);
            bar.Add(new ToolbarButton(() => { search.value = string.Empty; Refresh(); }) { text = "全部" });
            root.Add(bar);
            grid = new ScrollView { name = "IconGrid" };
            grid.style.flexGrow = 1;
            root.Add(grid);
            var footer = new VisualElement();
            footer.style.paddingLeft = footer.style.paddingRight = 9;
            footer.style.paddingTop = footer.style.paddingBottom = 7;
            var details = new VisualElement();
            details.style.flexDirection = FlexDirection.Row;
            details.style.alignItems = Align.Center;
            preview = new Image { name = "IconPreview" };
            preview.style.width = preview.style.height = 32;
            preview.style.marginRight = 6;
            details.Add(preview);
            keyField = new TextField { name = "IconKey", tooltip = "图标键、unity:名称或 Assets/、Packages/ 下的纹理路径" };
            keyField.style.flexGrow = 1;
            keyField.style.minWidth = 60;
            keyField.RegisterValueChangedCallback(e => SelectKey(e.newValue));
            details.Add(keyField);
            var texture = new ObjectField { name = "IconTexture", objectType = typeof(Texture2D), allowSceneObjects = false,
                tooltip = "选择项目纹理，使用其资源路径" };
            texture.style.width = 125;
            texture.RegisterValueChangedCallback(e =>
            {
                if (e.newValue) SelectKey(AssetDatabase.GetAssetPath(e.newValue));
                texture.SetValueWithoutNotify(null);
            });
            details.Add(texture);
            footer.Add(details);
            var actions = new VisualElement();
            actions.style.flexDirection = FlexDirection.Row;
            actions.style.alignItems = Align.Center;
            actions.style.marginTop = 6;
            status = new Label();
            status.style.flexGrow = 1;
            actions.Add(status);
            copy = new Button(() => Copy(false)) { name = "CopyKey", text = "复制键" };
            actions.Add(copy);
            confirm = new Button(Confirm) { name = "UseIcon", text = onPick == null ? "复制 .Icon(…)" : "应用" };
            actions.Add(confirm);
            if (onPick != null) actions.Add(new Button(() => { onPick(string.Empty); Close(); }) { text = "恢复默认" });
            footer.Add(actions);
            root.Add(footer);
            Refresh();
            search.Focus();
        }

        private void Refresh()
        {
            if (grid == null) return;
            grid.Clear();
            string query = search.value?.Trim() ?? string.Empty;
            void Section(string title, System.Collections.Generic.IEnumerable<string> keys)
            {
                var matches = keys.Where(k => k.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
                if (matches.Length == 0) return;
                var heading = new Label(title + "   " + matches.Length);
                heading.style.unityFontStyleAndWeight = FontStyle.Bold;
                heading.style.marginTop = 10;
                heading.style.marginLeft = 10;
                grid.Add(heading);
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.flexWrap = Wrap.Wrap;
                row.style.marginLeft = 5;
                foreach (var key in matches)
                {
                    var tile = new Button(() => SelectKey(key)) { name = "Icon-" + key, tooltip = key, userData = key };
                    tile.style.width = 91;
                    tile.style.height = 64;
                    tile.style.marginTop = 5;
                    tile.style.alignItems = Align.Center;
                    tile.style.justifyContent = Justify.Center;
                    tile.style.flexDirection = FlexDirection.Column;
                    tile.Add(BlueprintArt.Glyph(key, 25, "#b6d9ff"));
                    var caption = new Label(key.StartsWith("unity:", StringComparison.Ordinal) ? key.Substring(6) : key)
                        { pickingMode = PickingMode.Ignore, enableRichText = false };
                    caption.style.maxWidth = 82;
                    caption.style.marginTop = 5;
                    caption.style.overflow = Overflow.Hidden;
                    caption.style.textOverflow = TextOverflow.Ellipsis;
                    caption.style.whiteSpace = WhiteSpace.NoWrap;
                    tile.Add(caption);
                    row.Add(tile);
                }
                grid.Add(row);
            }
            Section("Blueprint", GraphIconRegistry.BuiltinKeys);
            Section("项目注册", GraphIconRegistry.RegisteredKeys);
            Section("Unity 常用", GraphIconRegistry.UnityKeys);
            if (grid.contentContainer.childCount == 0) grid.Add(new HelpBox("无匹配图标。也可以在下方输入完整键或选择项目纹理。", HelpBoxMessageType.Info));
            SelectKey(selected ?? "graph");
        }

        private void SelectKey(string key)
        {
            selected = key;
            keyField.SetValueWithoutNotify(key);
            bool valid = GraphIconRegistry.TryResolve(key, out var icon);
            if (valid) icon.Apply(preview, Color.white);
            else preview.image = null;
            confirm.SetEnabled(valid);
            copy.SetEnabled(valid);
            status.text = valid ? "已选中" : "请选择有效图标";
            grid.Query<Button>().ForEach(tile => tile.style.backgroundColor = Equals(tile.userData, key)
                ? new StyleColor(new Color(.18f, .37f, .55f)) : new StyleColor(StyleKeyword.Null));
        }

        private void Copy(bool declaration)
        {
            EditorGUIUtility.systemCopyBuffer = declaration
                ? ".Icon(\"" + selected.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\")" : selected;
            status.text = "已复制";
        }

        private void Confirm()
        {
            if (onPick == null) { Copy(true); return; }
            onPick(selected);
            Close();
        }
    }
}
