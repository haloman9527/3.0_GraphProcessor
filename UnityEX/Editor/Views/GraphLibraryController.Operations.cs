#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Atom.GraphProcessor.Editors
{
    internal sealed partial class GraphLibraryController
    {
        internal void OpenInsertion(BaseConnectionProcessor edge, Vector2 position) => OpenPicker(position, null, edge);

        private void AddInsertionRows(LibraryPane pane, List<NodeDescriptor> entries)
        {
            var registry = window.GraphProcessor.NodeDefinitions;
            if (registry == null) return;
            var edge = pane.Edge;
            foreach (var entry in entries)
            {
                var def = registry.Find(entry.Type);
                if (def == null) continue;
                foreach (var input in entry.Ports.Where(p => p.IsActive && p.IsExecution == edge.FromPort.IsExecution && BaseGraphProcessor.ArePortsCompatible(edge.FromPort, p)))
                foreach (var output in entry.Ports.Where(p => p.IsActive && p.IsExecution == edge.ToPort.IsExecution && BaseGraphProcessor.ArePortsCompatible(p, edge.ToPort)))
                {
                    var edit = GraphEdit.Unlink(edge);
                    edit.op = "insert";
                    edit.id = GraphWorkflow.Id(GraphProcessorUtil.GenerateId());
                    edit.type = def.Key;
                    edit.input = input.Name;
                    edit.output = output.Name;
                    pane.Rows.Add(new LibraryItem { Descriptor = entry, Insert = edit,
                        Caption = $"{entry.Title}   ·   {input.DisplayName ?? input.Name} → {output.DisplayName ?? output.Name}  ·  {entry.Category}" });
                }
            }
        }

        private void ChooseInsertion(LibraryPane pane, GraphEdit edit)
        {
            if (pane != popupLibrary) return;
            CloseLibraryPopup();
            if (pane.Revision != window.EditDocument.Revision || window.Context.Session.IsEditing)
            {
                window.ShowNotification(new GUIContent("图已变化，请重新选择"));
                return;
            }
            window.PreviewEdit("在线上插入", edit);
        }
    }
}
#endif
