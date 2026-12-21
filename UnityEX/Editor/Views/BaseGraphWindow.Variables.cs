#if UNITY_EDITOR
using System;
using Atom.UIElements;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Atom.GraphProcessor.Editors
{
    public abstract partial class BaseGraphWindow
    {
        private static Color VariableColor(VariableKind kind) => BlueprintArt.ColorOf(kind switch
        {
            VariableKind.Float => "#80e9a8", VariableKind.Int => "#77e3a6",
            VariableKind.Bool => "#fa666e", VariableKind.String => "#85dcd8",
            VariableKind.Vector2 => "#e6ad66", VariableKind.Vector3 => "#f4ce68", _ => "#d5a6f6"
        });

        private VisualElement VariableRow(GraphVariable item, int references)
        {
            var row = new VisualElement { name = "Variable-" + item.id, focusable = true, tooltip = $"{item.kind} · {references} 处引用  {item.description}" };
            row.AddToClassList("var-row");
            row.EnableInClassList("current", selectedVariable == item.id);
            var handle = new VisualElement();
            handle.AddToClassList("var-handle");
            var dot = new VisualElement { style = { backgroundColor = VariableColor(item.kind) } };
            dot.AddToClassList("var-dot");
            handle.Add(dot);
            var name = new Label(item.name);
            name.AddToClassList("var-name");
            handle.Add(name);
            row.Add(handle);
            BindVariableDrag(handle, item);
            row.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                if (selectedVariable != item.id) SelectVariable(item.id);
                if (e.clickCount == 2 && handle.worldBound.Contains(e.position)) LocateVariable(item.id);
            }, TrickleDown.TrickleDown);
            row.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.target != row) return;
                if (e.keyCode == KeyCode.F2) RenameVariable(item.id);
                else if (e.keyCode == KeyCode.Delete) DeleteVariable(item.id);
                else if (e.keyCode == KeyCode.Return) SelectVariable(item.id);
                else return;
                e.StopImmediatePropagation();
            });
            row.AddManipulator(new ContextualMenuManipulator(e =>
            {
                e.menu.AppendAction("重命名  F2", _ => RenameVariable(item.id));
                e.menu.AppendAction("创建读取节点", _ => PlaceVariable(item, false, GraphView.worldBound.center));
                if (!item.readOnly && GraphCapabilities.AllowsVariables(GraphProcessor, true))
                    e.menu.AppendAction("创建写入节点", _ => PlaceVariable(item, true, GraphView.worldBound.center));
                e.menu.AppendAction("查找引用", _ => LocateVariable(item.id));
                e.menu.AppendSeparator();
                e.menu.AppendAction("删除", _ => DeleteVariable(item.id));
                e.StopPropagation();
            }));
            var value = VariableField(item, true);
            value.name = "Inline-" + item.id;
            value.AddToClassList("var-value");
            row.Add(value);
            var count = new Button(() => LocateVariable(item.id)) { text = references.ToString(), tooltip = "定位引用节点" };
            count.AddToClassList("var-count");
            row.Add(count);
            return row;
        }

        private VisualElement VariableField(GraphVariable item, bool inline)
        {
            var label = inline ? null : "默认值";
            switch (item.kind)
            {
                case VariableKind.Float: return Bind(new ScrubbableFloatField(label));
                case VariableKind.Int: return Bind(new ScrubbableIntegerField(label));
                case VariableKind.String: return Bind(new TextField(label) { isDelayed = true });
                case VariableKind.Bool: return Bind(new Toggle(label));
                case VariableKind.Color: return Bind(new UnityEditor.UIElements.ColorField(label));
                case VariableKind.Vector2 when !inline: return Bind(new Vector2Field(label));
                case VariableKind.Vector3 when !inline: return Bind(new Vector3Field(label));
                default: return new Button(() => SelectVariable(item.id)) { text = item.kind.ToString(), tooltip = "在检查器编辑" };
            }
            VisualElement Bind<T>(BaseField<T> field)
            {
                field.userData = item.id;
                field.SetValueWithoutNotify((T)item.Value);
                if (field is IScrubbableField numeric)
                {
                    PortFieldFactory.BindScrubber(numeric, context.Session, item.id, () => context.Session.BeginVariableEdit(item.id));
                }
                field.RegisterValueChangedCallback(e =>
                {
                    if (field is IScrubbableField number && number.Scrubber.IsDragging) return;
                    EditVariable(item.id, x => x.Value = e.newValue);
                });
                return field;
            }
        }

        private static void SyncVariableValue(VisualElement field, GraphVariable item)
        {
            if (field?.userData as string != item.id) return;
            void Sync<T>(BaseField<T> input)
            {
                if (item.Value is T value && !Equals(value, input.value)) input.SetValueWithoutNotify(value);
            }
            switch (field)
            {
                case FloatField f: Sync(f); break;
                case IntegerField i: Sync(i); break;
                case TextField s: Sync(s); break;
                case Toggle b: Sync(b); break;
                case UnityEditor.UIElements.ColorField c: Sync(c); break;
                case Vector2Field two: Sync(two); break;
                case Vector3Field three: Sync(three); break;
            }
        }

        private void ClearVariableSelection(bool refresh = false)
        {
            if (selectedVariable == null) return;
            variableList?.Q("Variable-" + selectedVariable)?.RemoveFromClassList("current");
            selectedVariable = null;
            if (refresh) RefreshInspectorPanel();
        }

        private void SelectVariable(string id)
        {
            if (blackboard == null || FindVariable(id) == null) return;
            GraphView.ClearSelection();
            ClearVariableSelection();
            selectedVariable = id;
            variableList.Q("Variable-" + id)?.AddToClassList("current");
            ShowInspectorPage();
        }

        private void LocateVariable(string id)
        {
            var nodes = VariableUsers(id).ToArray();
            if (nodes.Length == 0) { SelectVariable(id); ShowNotification(new GUIContent("该变量暂无引用")); return; }
            GraphView.ClearSelection();
            foreach (var node in nodes)
                if (GraphView.NodeViews.TryGetValue(node.ID, out var view)) GraphView.AddToSelection(view);
            if (GraphView.selection.Count > 0) GraphView.FrameSelection();
            RefreshInspectorPanel();
        }

        private void RenameVariable(string id)
        {
            SelectVariable(id);
            var field = inspectorBody.Q<TextField>("VariableName");
            field?.Focus();
            field?.SelectAll();
        }

        private GraphVariable DraftVariable(VariableKind kind, string prefix)
        {
            var name = prefix;
            int i = 2;
            while (GraphProcessor.Model.variables.Any(v => string.Equals(v?.name, name, StringComparison.OrdinalIgnoreCase))) name = prefix + i++;
            return new GraphVariable { name = name, kind = kind, scope = VariableScope.Local };
        }

        private void NewVariable(VariableKind kind)
        {
            if (blackboard == null) return;
            var item = DraftVariable(kind, "新变量");
            if (!TryVariableEdit(() => GraphVariables.Put(context.Session, item))) return;
            RevealVariable(item);
            RenameVariable(item.id);
        }

        private void RevealVariable(GraphVariable item)
        {
            if (blackboard == null) return;
            refreshVariables?.Pause();
            refreshVariables = null;
            SelectBaseTab(-1);
            if (!showBlackboard) ToggleBlackboard();
            onlyUnused = false;
            blackboardFoldout.Q("UnusedOnly").RemoveFromClassList("current");
            foldedScopes.Remove(ScopeLabel(item.scope));
            variableSearch.SetValueWithoutNotify("");
            RefreshBlackboardList();
            var controller = blackboard;
            variableList.schedule.Execute(() => controller.Reveal(item.id));
        }

        private bool TryVariableEdit(Action edit)
        {
            try { edit(); return true; }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException || ex is OverflowException)
            {
                ShowNotification(new GUIContent(ex.Message));
                RefreshBlackboardList();
                RefreshInspectorPanel();
                return false;
            }
        }

        private void EditVariable(string id, Action<GraphVariable> change)
        {
            var current = FindVariable(id);
            if (current == null) return;
            TryVariableEdit(() =>
            {
                var copy = current.Copy();
                change(copy);
                GraphVariables.Put(context.Session, copy);
            });
        }

        private void DeleteVariable(string id)
        {
            var references = VariableUsers(id).Count();
            if (references != 0)
            {
                SelectVariable(id);
                ShowNotification(new GUIContent($"请先处理检查器中列出的 {references} 处引用"));
                return;
            }
            if (TryVariableEdit(() => GraphVariables.Remove(context.Session, id))) ClearVariableSelection(true);
        }

        private bool DrawVariableInspector()
        {
            if (selectedVariable == null) return false;
            var item = FindVariable(selectedVariable);
            if (item == null) { ClearVariableSelection(); return false; }
            var users = VariableUsers(item.id).ToList();
            var summary = new VisualElement { name = "InspectorSummary" };
            var icon = BlueprintArt.Glyph("number", 22);
            icon.tintColor = VariableColor(item.kind);
            summary.Add(icon);
            var labels = new VisualElement();
            labels.Add(new Label(item.name) { name = "SummaryTitle", enableRichText = false });
            labels.Add(new Label($"{ScopeLabel(item.scope)}   ·   {item.kind}") { name = "SummaryMeta" });
            summary.Add(labels);
            inspectorBody.Add(summary);
            inspectorHint.style.display = DisplayStyle.None;
            void Field<T>(BaseField<T> field, string name, T value, Action<GraphVariable, T> write)
            {
                field.name = name;
                field.SetValueWithoutNotify(value);
                field.RegisterValueChangedCallback(e => EditVariable(item.id, x => write(x, e.newValue)));
                inspectorBody.Add(field);
            }
            Field(new TextField("名称") { isDelayed = true }, "VariableName", item.name, (x, val) => x.name = val.Trim());
            var type = new EnumField("类型", item.kind);
            type.SetEnabled(users.Count == 0);
            type.tooltip = users.Count == 0 ? "切换类型将重置默认值" : "请先处理引用再修改类型";
            Field<Enum>(type, "VariableKind", item.kind, (x, val) =>
            {
                x.kind = (VariableKind)val;
                x.Value = x.ValueType == typeof(string) ? "" : Activator.CreateInstance(x.ValueType);
            });
            var scope = new DropdownField("作用域", new[] { VariableScope.Input, VariableScope.Local, VariableScope.Output }.Select(ScopeLabel).ToList(), 0);
            Field(scope, "VariableScope", ScopeLabel(item.scope), (x, val) => x.scope = val == "输入参数" ? VariableScope.Input : val == "输出参数" ? VariableScope.Output : VariableScope.Local);
            var field = VariableField(item, false);
            field.name = "VariableDefault";
            inspectorBody.Add(field);
            Field(new TextField("分类") { isDelayed = true }, "VariableCategory", item.category ?? "", (x, val) => x.category = val.Trim());
            Field(new TextField("描述") { isDelayed = true }, "VariableDescription", item.description ?? "", (x, val) => x.description = val);
            Field(new Toggle("对外暴露"), "VariableExposed", item.exposed, (x, val) => x.exposed = val);
            var readOnly = new Toggle("只读");
            readOnly.SetEnabled(!users.Any(n => ((GraphVariableNode)n.Model).write));
            Field(readOnly, "VariableReadOnly", item.readOnly, (x, val) => x.readOnly = val);
            var refs = new Label($"引用节点    {users.Count}");
            refs.AddToClassList("gp-section");
            inspectorBody.Add(refs);
            foreach (var user in users) inspectorBody.Add(RelatedButton(user));
            inspectorBody.Add(new Button(() => DeleteVariable(item.id)) { text = "删除变量", name = "DeleteVariable" });
            return true;
        }
    }
}
#endif
