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

using System;
using System.Collections.Generic;

namespace Atom.GraphProcessor
{
    public partial class BaseGraphProcessor
    {
        #region Fields
        private Groups m_Groups;

        #endregion

        #region Properties

        public Groups Groups
        {
            get { return m_Groups; }
        }

        #endregion

        private void InitGroups()
        {
            this.m_Groups = new Groups();
            var groupIds = new HashSet<long>();
            var groupedNodeIds = new HashSet<long>();
            
            for (int i = 0; i < Model.groups.Count; i++)
            {
                var group = Model.groups[i];
                if (group == null || !groupIds.Add(group.id))
                {
                    ReportDiagnostic($"[InvalidGroup] 组为空或 ID 重复，索引 {i}。");
                    continue;
                }

                // 不完整的分组整体隔离，避免编辑操作改写原始成员关系。
                var members = new HashSet<long>();
                if (group.nodes == null || group.nodes.Exists(id => !m_Nodes.ContainsKey(id) || !members.Add(id) || groupedNodeIds.Contains(id)))
                {
                    ReportDiagnostic($"[InvalidGroup] 分组 #{group.id} 成员缺失、重复或已被其他分组引用，已隔离。");
                    continue;
                }
                groupedNodeIds.UnionWith(members);
                var groupVM = (GroupProcessor)ViewModelFactory.ProduceViewModel(group);
                groupVM.Owner = this;
                m_Groups.AddGroup(groupVM);
            }
        }

        #region API

        public void AddGroup(GroupProcessor group) => InsertGroup(group, Model.groups.Count);

        internal void InsertGroup(GroupProcessor group, int index)
        {
            if ((uint)index > Model.groups.Count) throw new ArgumentOutOfRangeException(nameof(index));
            GraphEditSession.RequireWrite(this);
            if (group == null || group.Owner != null || group.Model.nodes == null || group.Model.nodes.Exists(id => !Nodes.ContainsKey(id)))
                throw new InvalidOperationException("分组已挂载或成员不存在。");
            GraphEditSession.RequireAvailable(group.Model, this);
            m_Groups.AddGroup(group);
            GraphEditSession.Find(Model)?.TrackElement(group.Model, true);
            m_Model.groups.Insert(index, group.Model);
            group.Owner = this;
            m_GraphEvents.Publish(new AddGroupEventArgs(group));
        }

        public void RemoveGroup(GroupProcessor group)
        {
            GraphEditSession.RequireWrite(this);
            if (group == null || group.Owner != this || !m_Groups.GroupMap.TryGetValue(group.ID, out var active) || active != group || !Model.groups.Contains(group.Model))
                throw new InvalidOperationException("分组已失效或不属于当前图。");
            GraphEditSession.RequireOwner(this, group.Model);
            m_Groups.RemoveGroup(group);
            group.Owner = null;
            GraphEditSession.Find(Model)?.TrackElement(group.Model, false);
            m_Model.groups.Remove(group.Model);
            m_GraphEvents.Publish(new RemoveGroupEventArgs(group));
        }

        public virtual GroupProcessor NewGroup(string groupName)
        {
            var group = new Group()
            {
                id = GraphProcessorUtil.GenerateId(),
                groupName = groupName
            };
            return ViewModelFactory.ProduceViewModel(group) as GroupProcessor;
        }

        #endregion
    }

    public class Groups
    {
        private Dictionary<long, GroupProcessor> m_GroupMap = new Dictionary<long, GroupProcessor>();
        private Dictionary<long, GroupProcessor> m_NodeGroupMap = new Dictionary<long, GroupProcessor>();

        public IReadOnlyDictionary<long, GroupProcessor> GroupMap
        {
            get { return m_GroupMap; }
        }

        public IReadOnlyDictionary<long, GroupProcessor> NodeGroupMap
        {
            get { return m_NodeGroupMap; }
        }

        public void AddNodeToGroup(GroupProcessor group, BaseNodeProcessor node) => InsertNode(group, node, group.Model.nodes.Count);

        internal void InsertNode(GroupProcessor group, BaseNodeProcessor node, int index)
        {
            GraphEditSession.RequireWrite(node.Owner);
            if (node.Owner == null || group.Owner != node.Owner || !ReferenceEquals(node.Owner.Groups, this) ||
                !m_GroupMap.TryGetValue(group.ID, out var active) || active != group ||
                !node.Owner.Nodes.TryGetValue(node.ID, out var current) || current != node)
                throw new InvalidOperationException("分组和节点必须属于当前图。");
            GraphEditSession.RequireOwner(group.Owner, group.Model);
            if (m_NodeGroupMap.TryGetValue(node.ID, out var _group))
            {
                GraphEditSession.RequireOwner(node.Owner, _group.Model);
                if (_group == group)
                {
                    return;
                }
                else
                {
                    _group.Model.nodes.Remove(node.ID);
                    _group.NotifyNodeRemoved(node);
                }
            }

            m_NodeGroupMap[node.ID] = group;
            group.Model.nodes.Insert(index, node.ID);
            group.NotifyNodeAdded(node);
        }

        public void RemoveNodeFromGroup(BaseNodeProcessor node)
        {
            GraphEditSession.RequireWrite(node.Owner);
            if (!ReferenceEquals(node.Owner?.Groups, this)) throw new InvalidOperationException("节点不属于当前图。");
            if (!m_NodeGroupMap.TryGetValue(node.ID, out var group))
                return;

            GraphEditSession.RequireOwner(node.Owner, group.Model);
            m_NodeGroupMap.Remove(node.ID);
            group.Model.nodes.Remove(node.ID);
            group.NotifyNodeRemoved(node);
        }

        internal void AddGroup(GroupProcessor group)
        {
            if (group == null)
                throw new ArgumentNullException(nameof(group));

            var members = new HashSet<long>();
            if (group.Model.nodes == null || group.Model.nodes.Exists(id => !members.Add(id) || m_NodeGroupMap.ContainsKey(id)))
                throw new InvalidOperationException("分组成员缺失或重复。");
            m_GroupMap.Add(group.ID, group);
            foreach (var id in members) m_NodeGroupMap.Add(id, group);
        }

        internal bool RemoveGroup(GroupProcessor group)
        {
            if (m_GroupMap.Remove(group.ID))
            {
                foreach (var nodeID in group.Nodes)
                {
                    if (m_NodeGroupMap.TryGetValue(nodeID, out var mappedGroup) && mappedGroup == group)
                        m_NodeGroupMap.Remove(nodeID);
                }

                return true;
            }

            return false;
        }
    }
}
