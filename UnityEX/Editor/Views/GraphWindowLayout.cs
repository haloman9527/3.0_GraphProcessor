#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Atom.GraphProcessor.Editors
{
    // 每个窗口独立保留布局。重建视图时复用，只有新窗口读取同类图的最近偏好。
    internal sealed class GraphWindowLayout
    {
        [Serializable]
        private sealed class Dock
        {
            public string tab;
            public bool right;
        }

        [Serializable]
        private sealed class State
        {
            // 旧版只保存一个活动标签。读入后迁移到按选择优先级排列的打开列表。
            public string active;
            public bool projectionInspectorInitialized;
            public List<string> openTabs = new();
            public float leftWidth, rightWidth;
            public int outlineSide = -1;
            public Vector2 outlinePosition = new Vector2(-1, -1);
            public List<Dock> docks = new();
        }

        private readonly string key;
        private readonly State current;
        internal Type ModelType { get; }
        internal bool ReadOnly { get; }
        internal bool IsOpen(string tab) => current.openTabs.Contains(tab);
        internal IReadOnlyList<string> OpenTabs => current.openTabs;
        internal int OutlineSide => Mathf.Clamp(current.outlineSide, -1, 1);
        internal Vector2 OutlinePosition => current.outlinePosition;
        internal float Width(bool right) => right ? current.rightWidth : current.leftWidth;

        private readonly bool projection;
        private readonly List<string> initialTabs = new();
        internal GraphWindowLayout(BaseGraphProcessor graph, bool projection = false, bool readOnly = false)
        {
            ReadOnly = readOnly;
            this.projection = projection || readOnly;
            if (projection && !readOnly)
                foreach (var entry in GraphEditorExtensions.For(graph))
                    if (entry.Draw != null && entry.Toolbar) initialTabs.Add("ExtensionTab-" + entry.Id);
            ModelType = graph.ModelType;
            key = $"Atom.GraphProcessor.Layout.{ModelType.Assembly.GetName().Name}.{ModelType.FullName}";
            // 同一模型的制作窗口与只读窗口各自保存侧栏状态。
            if (readOnly) key += ".ReadOnly";
            current = Read();
        }

        private State Read()
        {
            var json = EditorPrefs.GetString(key, "");
            if (json.Length > 0)
            {
                var state = new State();
                try
                {
                    JsonUtility.FromJsonOverwrite(json, state);
                    if (!string.IsNullOrEmpty(state.active) && state.openTabs.Count == 0)
                        state.openTabs.Add(state.active);
                    state.active = null;
                    if (projection && !state.projectionInspectorInitialized)
                    {
                        state.projectionInspectorInitialized = true;
                        if (!state.openTabs.Contains("InspectorTab")) state.openTabs.Add("InspectorTab");
                    }
                    return state;
                }
                catch (ArgumentException)
                {
                    // 忽略损坏的布局，沿用旧版偏好。
                }
            }
            var defaults = new State
            {
                leftWidth = EditorPrefs.GetFloat("Atom.GraphProcessor.Workspace.Width", 0),
                rightWidth = EditorPrefs.GetFloat("Atom.GraphProcessor.Inspector.Width", 0),
                outlineSide = EditorPrefs.GetInt("Atom.GraphProcessor.Outline.Dock", -1)
            };
            if (projection)
            {
                defaults.projectionInspectorInitialized = true;
                defaults.openTabs.Add("InspectorTab");
                defaults.openTabs.AddRange(initialTabs);
                return defaults;
            }
            if (GraphProcessorEditorSettings.InspectorActive.Value) defaults.openTabs.Add("InspectorTab");
            if (GraphProcessorEditorSettings.ItemLibraryActive.Value) defaults.openTabs.Add("LibraryTab");
            return defaults;
        }

        // 旧窗口只提交本次改动，避免把其他窗口最近修改的字段覆盖掉。
        private void Change(Action<State> change)
        {
            change(current);
            var latest = Read();
            change(latest);
            EditorPrefs.SetString(key, JsonUtility.ToJson(latest));
        }

        // 工具栏只增删目标标签，点击侧栏标签才改变当前页。
        internal void SetOpen(string tab, bool open) => Change(s =>
        {
            if (!open) s.openTabs.Remove(tab);
            else if (!s.openTabs.Contains(tab)) s.openTabs.Add(tab);
        });

        internal void CloseTabs(HashSet<string> tabs) => Change(s => s.openTabs.RemoveAll(tabs.Contains));

        internal void Select(string tab) => Change(s =>
        {
            s.openTabs.Remove(tab);
            s.openTabs.Insert(0, tab);
        });

        internal void SetOutlineSide(int side) => Change(s => s.outlineSide = side);
        internal void SetOutlinePosition(Vector2 point) => Change(s => s.outlinePosition = point);
        internal void SetWidth(bool right, float width) => Change(s =>
        {
            if (right) s.rightWidth = width;
            else s.leftWidth = width;
        });

        internal bool IsRight(string tab, bool fallback, Type processorType)
        {
            var dock = current.docks.Find(d => d.tab == tab);
            if (dock != null) return dock.right;
            // 投影图首次使用原生检查器时，避免继承其他图的旧版全局停靠位置。
            if (projection && tab == "InspectorTab") return fallback;
            var prefix = tab.StartsWith("ExtensionTab-", StringComparison.Ordinal) ? processorType.FullName + "." : "";
            return EditorPrefs.GetBool("Atom.GraphProcessor.Panel.Dock." + prefix + tab, fallback);
        }

        internal void SetDock(string tab, bool right) => Change(s =>
        {
            var dock = s.docks.Find(d => d.tab == tab);
            if (dock == null) s.docks.Add(new Dock { tab = tab, right = right });
            else dock.right = right;
        });
    }
}
#endif
