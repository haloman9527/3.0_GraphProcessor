#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Atom.UnityEditors;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;

namespace Atom.GraphProcessor.Editors
{
    public abstract partial class BaseGraphView
    {
        private static GraphClipboardData s_Clipboard;
        private static int s_PasteSerial;

        private sealed class GraphClipboardData
        {
            public readonly List<GraphNode> Nodes = new List<GraphNode>();
            public readonly List<GraphConnection> Connections = new List<GraphConnection>();
            public readonly List<Group> Groups = new List<Group>();
            public readonly List<StickyNote> Notes = new List<StickyNote>();
            public InternalVector2Int Anchor;
            public readonly Dictionary<string, GraphVariable> Variables = new Dictionary<string, GraphVariable>();

            public bool HasData => Nodes.Count > 0 || Notes.Count > 0 || Groups.Count > 0;
        }

        public void CopySelectionToClipboard()
        {
            if (selection.Count == 0)
            {
                s_Clipboard = null;
                s_PasteSerial = 0;
                return;
            }

            s_Clipboard = BuildClipboardFromSelection();
            s_PasteSerial = 0;
        }

        public void CutSelectionToClipboard()
        {
            if (selection.Count == 0)
                return;

            CopySelectionToClipboard();
            if (PreparePaste(true) == null || Context.Session.IsEditing) return;
            // 剪贴板包含整组内容，剪切时保留 Unity 的递归删除行为。
            if (selection.Exists(item => item is GroupView) && deleteSelection == null) base.DeleteSelection();
            else DeleteSelectionCallback(AskUser.DontAskUser);
        }

        public void DuplicateSelection()
        {
            if (selection.Count == 0)
                return;

            CopySelectionToClipboard();
            PasteClipboard();
        }

        public void PasteClipboard()
        {
            var plan = PreparePaste(true);
            if (plan == null) return;

            var clip = s_Clipboard;
            var mouse = GetMousePosition().ToInternalVector2Int();
            var step = new InternalVector2Int(24 * s_PasteSerial, 24 * s_PasteSerial);
            var delta = (mouse - clip.Anchor) + step;

            var nodeIdMap = new Dictionary<long, long>(clip.Nodes.Count);
            var nodeVMs = new List<BaseNodeProcessor>(clip.Nodes.Count);
            for (var i = 0; i < clip.Nodes.Count; i++)
            {
                var nodeModel = (GraphNode)CloneModel(clip.Nodes[i]);
                plan.Remap(nodeModel.data);
                var oldId = nodeModel.id;
                nodeModel.id = GraphProcessorUtil.GenerateId();
                nodeModel.position = nodeModel.position + delta;
                nodeIdMap[oldId] = nodeModel.id;
                nodeVMs.Add(ViewModel.CreateProcessor(nodeModel));
            }

            var noteVMs = new List<StickyNoteProcessor>(clip.Notes.Count);
            for (var i = 0; i < clip.Notes.Count; i++)
            {
                var noteModel = (StickyNote)CloneModel(clip.Notes[i]);
                noteModel.id = GraphProcessorUtil.GenerateId();
                noteModel.position = noteModel.position + delta;
                noteVMs.Add(ViewModelFactory.ProduceViewModel(noteModel) as StickyNoteProcessor);
            }

            var groupVMs = new List<GroupProcessor>(clip.Groups.Count);
            var groupNodeMaps = new List<(GroupProcessor group, BaseNodeProcessor node)>();
            for (var i = 0; i < clip.Groups.Count; i++)
            {
                var groupModel = (Group)CloneModel(clip.Groups[i]);
                groupModel.id = GraphProcessorUtil.GenerateId();
                groupModel.position = groupModel.position + delta;
                groupModel.nodes.Clear();
                var groupVM = ViewModelFactory.ProduceViewModel(groupModel) as GroupProcessor;
                groupVMs.Add(groupVM);

                for (var n = 0; n < clip.Groups[i].nodes.Count; n++)
                {
                    var oldNodeId = clip.Groups[i].nodes[n];
                    if (!nodeIdMap.TryGetValue(oldNodeId, out var newNodeId))
                        continue;
                    for (var p = 0; p < nodeVMs.Count; p++)
                    {
                        if (nodeVMs[p].ID == newNodeId)
                        {
                            groupNodeMaps.Add((groupVM, nodeVMs[p]));
                            break;
                        }
                    }
                }
            }

            var connectionVMs = new List<BaseConnectionProcessor>(clip.Connections.Count);
            for (var i = 0; i < clip.Connections.Count; i++)
            {
                var connectionModel = (GraphConnection)CloneModel(clip.Connections[i]);
                if (!nodeIdMap.TryGetValue(connectionModel.fromNode, out var newFromId))
                    continue;
                if (!nodeIdMap.TryGetValue(connectionModel.toNode, out var newToId))
                    continue;
                connectionModel.fromNode = newFromId;
                connectionModel.toNode = newToId;
                connectionModel.id = ViewModel.AllocateConnectionId();
                connectionVMs.Add(connectionModel.CreateProcessor());
            }

            var edits = new List<GraphEdit>(nodeVMs.Count + connectionVMs.Count);
            foreach (var node in nodeVMs) edits.Add(GraphEdit.Add(node));
            foreach (var edge in connectionVMs)
            {
                var link = GraphEdit.Unlink(edge);
                link.sourceEdge = null;
                link.op = "connect";
                link.preparedEdge = edge;
                edits.Add(link);
            }
            var graph = ViewModel;
            var paste = new CommandService.CombinedCommands();
            if (edits.Count > 0) paste.Add(new GraphEditCommand(graph, edits));
            paste.Add(new CommandService.ActionCommand(() =>
            {
                for (var i = 0; i < noteVMs.Count; i++)
                    graph.AddNote(noteVMs[i]);
                for (var i = 0; i < groupVMs.Count; i++)
                    graph.AddGroup(groupVMs[i]);
                for (var i = 0; i < groupNodeMaps.Count; i++)
                    graph.Groups.AddNodeToGroup(groupNodeMaps[i].group, groupNodeMaps[i].node);
            },
            () =>
            {
                for (var i = 0; i < groupVMs.Count; i++)
                    graph.RemoveGroup(groupVMs[i]);
                for (var i = 0; i < noteVMs.Count; i++)
                    graph.RemoveNote(noteVMs[i].ID);
            }));
            if (Context.Session.IsEditing) return;
            try
            {
                using var scope = Context.Session.BeginGroup("粘贴图元素");
                foreach (var variable in plan.Imports) GraphVariables.Put(Context.Session, variable);
                if (Context.Do(paste).IsFailure || scope.Commit().IsFailure) return;
            }
            catch (Exception error)
            {
                Context.graphWindow.ShowNotification(new GUIContent(error.GetBaseException().Message));
                return;
            }
            ClearSelection();
            for (var i = 0; i < nodeVMs.Count; i++)
            {
                if (NodeViews.TryGetValue(nodeVMs[i].ID, out var nodeView))
                    AddToSelection(nodeView);
            }
            for (var i = 0; i < noteVMs.Count; i++)
            {
                if (NoteViews.TryGetValue(noteVMs[i].ID, out var noteView))
                    AddToSelection(noteView);
            }
            for (var i = 0; i < groupVMs.Count; i++)
            {
                if (GroupViews.TryGetValue(groupVMs[i].ID, out var groupView))
                    AddToSelection(groupView);
            }
            s_PasteSerial++;
        }

        private bool HasClipboardData() => PreparePaste(false) != null;

        private GraphPastePlan PreparePaste(bool notify)
        {
            if (s_Clipboard == null || !s_Clipboard.HasData) return null;
            try { return GraphPastePlan.Prepare(ViewModel, s_Clipboard.Nodes.ConvertAll(n => n.data), s_Clipboard.Variables); }
            catch (InvalidOperationException error)
            {
                if (notify) Context.graphWindow.ShowNotification(new GUIContent(error.Message));
                return null;
            }
        }

        private GraphClipboardData BuildClipboardFromSelection()
        {
            var data = new GraphClipboardData();
            var nodeIds = new HashSet<long>();
            var selectedGroups = new List<GroupProcessor>();
            var connectionKeys = new HashSet<string>();

            foreach (var item in selection)
            {
                switch (item)
                {
                    case BaseNodeView nodeView:
                        nodeIds.Add(nodeView.ViewModel.ID);
                        break;
                    case StickyNoteView noteView:
                        data.Notes.Add((StickyNote)CloneModel(noteView.ViewModel.Model));
                        break;
                    case GroupView groupView:
                        selectedGroups.Add(groupView.ViewModel);
                        foreach (var nodeId in groupView.ViewModel.Nodes)
                            nodeIds.Add(nodeId);
                        break;
                }
            }

            foreach (var nodeId in nodeIds)
            {
                if (ViewModel.Nodes.TryGetValue(nodeId, out var node))
                {
                    data.Nodes.Add((GraphNode)CloneModel(node.Record));
                    if (node.Model is GraphVariableNode link && GraphVariables.Find(ViewModel, link.variableId) is GraphVariable definition)
                        data.Variables[definition.id] = definition.Copy();
                }
            }

            for (var i = 0; i < selectedGroups.Count; i++)
            {
                var group = (Group)CloneModel(selectedGroups[i].Model);
                group.nodes.RemoveAll(id => !nodeIds.Contains(id));
                data.Groups.Add(group);
            }

            for (var i = 0; i < ViewModel.Connections.Count; i++)
            {
                var c = ViewModel.Connections[i];
                if (nodeIds.Contains(c.FromNodeID) && nodeIds.Contains(c.ToNodeID))
                {
                    var key = $"{c.FromNodeID}:{c.FromPortName}->{c.ToNodeID}:{c.ToPortName}";
                    if (connectionKeys.Add(key))
                        data.Connections.Add((GraphConnection)CloneModel(c.Model));
                }
            }

            data.Anchor = CalcClipboardAnchor(data);
            return data;
        }

        private static InternalVector2Int CalcClipboardAnchor(GraphClipboardData data)
        {
            var has = false;
            var minX = 0;
            var minY = 0;
            for (var i = 0; i < data.Nodes.Count; i++)
            {
                var p = data.Nodes[i].position;
                if (!has)
                {
                    has = true;
                    minX = p.x;
                    minY = p.y;
                }
                else
                {
                    if (p.x < minX) minX = p.x;
                    if (p.y < minY) minY = p.y;
                }
            }
            for (var i = 0; i < data.Notes.Count; i++)
            {
                var p = data.Notes[i].position;
                if (!has)
                {
                    has = true;
                    minX = p.x;
                    minY = p.y;
                }
                else
                {
                    if (p.x < minX) minX = p.x;
                    if (p.y < minY) minY = p.y;
                }
            }
            for (var i = 0; i < data.Groups.Count; i++)
            {
                var p = data.Groups[i].position;
                if (!has)
                {
                    has = true;
                    minX = p.x;
                    minY = p.y;
                }
                else
                {
                    if (p.x < minX) minX = p.x;
                    if (p.y < minY) minY = p.y;
                }
            }

            return has ? new InternalVector2Int(minX, minY) : InternalVector2Int.zero;
        }

        private static object CloneModel(object source)
        {
            if (source == null)
                return null;
            var clone = Activator.CreateInstance(source.GetType());
            EditorUtility.CopySerializedManagedFieldsOnly(source, clone);
            return clone;
        }
    }
}
#endif
