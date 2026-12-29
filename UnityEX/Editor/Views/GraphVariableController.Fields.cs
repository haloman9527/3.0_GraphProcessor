#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Atom.UIElements;

namespace Atom.GraphProcessor.Editors
{
    internal sealed partial class GraphVariableController
    {
        internal static Color VariableColor(VariableKind kind) => BlueprintArt.ColorOf(kind switch
        {
            VariableKind.Float => "#80e9a8", VariableKind.Int => "#77e3a6",
            VariableKind.Bool => "#fa666e", VariableKind.String => "#85dcd8",
            VariableKind.Vector2 => "#e6ad66", VariableKind.Vector3 => "#f4ce68", VariableKind.Vector4 => "#f1de88", _ => "#d5a6f6"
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
            var count = new Button { text = references.ToString(), tooltip = "单击依次定位引用，双击选中全部引用" };
            BindVariableDrag(handle, item);
            row.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0 || e.target == count || e.target is VisualElement target && count.Contains(target)) return;
                if (selectedVariable != item.id) SelectVariable(item.id);
                if (e.clickCount == 2 && handle.worldBound.Contains(e.position)) LocateVariable(item.id);
            }, TrickleDown.TrickleDown);
            row.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.target != row) return;
                if (inspectorBody != null && e.keyCode == KeyCode.F2) RenameVariable(item.id);
                else if (e.keyCode == KeyCode.Delete) DeleteVariable(item.id);
                else if (e.keyCode == KeyCode.Return) SelectVariable(item.id);
                else return;
                e.StopImmediatePropagation();
            });
            row.AddManipulator(new ContextualMenuManipulator(e =>
            {
                if (inspectorBody != null) e.menu.AppendAction("重命名  F2", _ => RenameVariable(item.id));
                e.menu.AppendAction("创建读取节点", _ => PlaceVariable(item, false, window.GraphView.worldBound.center));
                if (!item.readOnly && GraphCapabilities.AllowsVariables(window.GraphProcessor, true))
                    e.menu.AppendAction("创建写入节点", _ => PlaceVariable(item, true, window.GraphView.worldBound.center));
                e.menu.AppendAction("查找引用", _ => LocateVariable(item.id));
                e.menu.AppendSeparator();
                e.menu.AppendAction("删除", _ => DeleteVariable(item.id));
                e.StopPropagation();
            }));
            var value = VariableField(item, true);
            value.name = "Inline-" + item.id;
            value.AddToClassList("var-value");
            long? lastReference = null;
            GraphSelectionController.BindNavigation(count, select =>
            {
                if (select) { LocateVariable(item.id); return; }
                var users = VariableUsers(item.id).ToArray();
                if (users.Length == 0) { window.ShowNotification(new GUIContent("该变量暂无引用")); return; }
                int next = (Array.FindIndex(users, user => user.ID == lastReference) + 1) % users.Length;
                lastReference = users[next].ID;
                window.PingNode(users[next].ID);
            });
            count.AddToClassList("var-count");
            if (BlackboardController.NeedsValueRow(item.kind))
            {
                row.AddToClassList("var-vector-row");
                var header = new VisualElement();
                header.AddToClassList("var-vector-header");
                header.Add(handle);
                header.Add(count);
                row.Add(header);
                row.Add(value);
            }
            else
            {
                row.Add(handle);
                row.Add(value);
                row.Add(count);
            }
            return row;
        }

        private sealed class VariableBinding
        {
            internal string Id;
            internal Type Type;
            internal Action Refresh;
        }

        private VisualElement VariableField(GraphVariable item, bool inline)
        {
            var binding = new PropertyEditorRegistry.Binding
            {
                Read = () => FindVariable(item.id) is GraphVariable current && current.kind == item.kind ? current.Value : item.Value,
                Write = value => EditVariable(item.id, x => x.Value = value)
            };
            var field = window.Context.Editors.Create(new PropertyEditorContext { Label = inline ? null : "默认值", ValueType = item.ValueType,
                Mode = inline ? PropertyDisplayMode.Blackboard : PropertyDisplayMode.Inspector, InitialValue = item.Value,
                Options = PropertyDescriptor.Default }, binding);
            if (field is IScrubbableVectorField)
            {
                // 仅修改向量值，保留列表行和分量焦点，连续编辑时两侧始终读取同一个变量。
                binding.Write = value => TryVariableEdit(() =>
                {
                    var current = FindVariable(item.id);
                    if (current == null || current.kind != item.kind) return;
                    using var edit = window.Context.Session.BeginVariableEdit(item.id);
                    var result = edit.Update(value);
                    if (result.IsSuccess) result = edit.Commit();
                    if (result.IsFailure) throw new InvalidOperationException(result.Issues.Count == 0 ? "向量修改失败。" : result.Issues[0].Message);
                });
            }
            field.userData = new VariableBinding { Id = item.id, Type = item.ValueType, Refresh = binding.Refresh };
            binding.Refresh();
            PortFieldFactory.BindScrubber(field, window.Context.Session, item.id, () => window.Context.Session.BeginVariableEdit(item.id), binding);
            return field;
        }

        private static void SyncVariableValue(VisualElement field, GraphVariable item)
        {
            if (field?.userData is VariableBinding binding && binding.Id == item.id && binding.Type == item.ValueType)
                binding.Refresh();
        }

        internal void ClearVariableSelection(bool refresh = false)
        {
            if (selectedVariable == null) return;
            variableList?.Q("Variable-" + selectedVariable)?.RemoveFromClassList("current");
            selectedVariable = null;
            if (refresh) window.RefreshInspectorPanel();
        }

        internal void SelectVariable(string id)
        {
            if (blackboard == null || FindVariable(id) == null) return;
            window.GraphView.ClearSelection();
            ClearVariableSelection();
            selectedVariable = id;
            variableList.Q("Variable-" + id)?.AddToClassList("current");
            window.Panels.ShowInspectorPage();
        }

        private void LocateVariable(string id)
        {
            var nodes = VariableUsers(id).ToArray();
            if (nodes.Length == 0) { SelectVariable(id); window.ShowNotification(new GUIContent("该变量暂无引用")); return; }
            window.GraphView.ClearSelection();
            foreach (var node in nodes)
                if (window.GraphView.NodeViews.TryGetValue(node.ID, out var view)) window.GraphView.AddToSelection(view);
            if (window.GraphView.selection.Count > 0) window.GraphView.FrameSelection();
            window.RefreshInspectorPanel();
        }

        private void RenameVariable(string id)
        {
            SelectVariable(id);
            var field = inspectorBody?.Q<TextField>("VariableName");
            field?.Focus();
            field?.SelectAll();
        }

        private GraphVariable DraftVariable(VariableKind kind, string prefix)
        {
            var name = prefix;
            int i = 2;
            while (window.GraphProcessor.Model.variables.Any(v => string.Equals(v?.name, name, StringComparison.OrdinalIgnoreCase))) name = prefix + i++;
            return new GraphVariable { name = name, kind = kind, scope = VariableScope.Local };
        }

        private void NewVariable(VariableKind kind)
        {
            if (blackboard == null) return;
            var item = DraftVariable(kind, "新变量");
            if (!TryVariableEdit(() => GraphVariables.Put(window.Context.Session, item))) return;
            RevealVariable(item);
            RenameVariable(item.id);
        }

        internal void RevealVariable(GraphVariable item)
        {
            if (blackboard == null) return;
            refreshVariables?.Pause();
            refreshVariables = null;
            if (!showBlackboard) window.Panels.ShowBlackboard();
            onlyUnused = false;
            blackboardFoldout.Q("UnusedOnly").RemoveFromClassList("current");
            foldedScopes.Remove(ScopeLabel(item.scope));
            variableSearch.SetValueWithoutNotify("");
            RefreshBlackboardList();
            var controller = blackboard;
            variableList.schedule.Execute(() =>
            {
                if (controller == blackboard) controller.Reveal(item.id);
            });
        }

        private bool TryVariableEdit(Action edit)
        {
            try { edit(); return true; }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException || ex is OverflowException)
            {
                window.ShowNotification(new GUIContent(ex.Message));
                RefreshBlackboardList();
                window.RefreshInspectorPanel();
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
                GraphVariables.Put(window.Context.Session, copy);
            });
        }

        private void DeleteVariable(string id)
        {
            var references = VariableUsers(id).Count();
            if (references != 0)
            {
                SelectVariable(id);
                window.ShowNotification(new GUIContent($"请先处理检查器中列出的 {references} 处引用"));
                return;
            }
            if (TryVariableEdit(() => GraphVariables.Remove(window.Context.Session, id))) ClearVariableSelection(true);
        }

        internal bool DrawVariableInspector()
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
            foreach (var user in users) inspectorBody.Add(window.SelectionTools.RelatedButton(user));
            inspectorBody.Add(new Button(() => DeleteVariable(item.id)) { text = "删除变量", name = "DeleteVariable" });
            return true;
        }
    }
}
#endif
