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
            Model.MigratePlacemats();
            this.m_Groups = new Groups();
            var groupIds = new HashSet<long>();
            var groupedNodeIds = new HashSet<long>();
            
            for (int i = 0; i < Model.groups.Count; i++)
            {
                var group = Model.groups[i];
                if (group == null || !groupIds.Add(group.id))
                {
                    ReportDiagnostic($"[InvalidGroup] 组为空或 ID 重复，索引 {i}。");
                    Model.groups.RemoveAt(i--);
                    continue;
                }

                if (group.nodes == null)
                {
                    ReportDiagnostic($"[InvalidGroup] Group id={group.id} had a null node list, recreated.");
                    group.nodes = new List<long>();
                }

                for (int j = group.nodes.Count - 1; j >= 0; j--)
                {
                    if (!m_Nodes.ContainsKey(group.nodes[j]))
                    {
                        ReportDiagnostic($"[InvalidGroup] Group id={group.id} contains missing node {group.nodes[j]}, removed.");
                        group.nodes.RemoveAt(j);
                        continue;
                    }

                    if (!groupedNodeIds.Add(group.nodes[j]))
                    {
                        ReportDiagnostic($"[InvalidGroup] Node id={group.nodes[j]} belongs to multiple groups, removed from group id={group.id}.");
                        group.nodes.RemoveAt(j);
                    }
                }

                var groupVM = (GroupProcessor)ViewModelFactory.ProduceViewModel(group);
                groupVM.Owner = this;
                m_Groups.AddGroup(groupVM);
            }
        }

        #region API

        public void AddGroup(GroupProcessor group)
        {
            GraphEditSession.RequireWrite(this);
            m_Groups.AddGroup(group);
            m_Model.groups.Add(group.Model);
            group.Owner = this;
            m_GraphEvents.Publish(new AddGroupEventArgs(group));
        }

        public void RemoveGroup(GroupProcessor group)
        {
            GraphEditSession.RequireWrite(this);
            m_Groups.RemoveGroup(group);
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
            if (node.Owner == null || group.Owner != node.Owner || !ReferenceEquals(node.Owner.Groups, this))
                throw new InvalidOperationException("分组和节点必须属于当前图。");
            if (m_NodeGroupMap.TryGetValue(node.ID, out var _group))
            {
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

            m_NodeGroupMap.Remove(node.ID);
            group.Model.nodes.Remove(node.ID);
            group.NotifyNodeRemoved(node);
        }

        public void AddGroup(GroupProcessor group)
        {
            if (group == null)
                throw new ArgumentNullException(nameof(group));

            group.Model.nodes ??= new List<long>();
            this.m_GroupMap.Add(group.ID, group);
            // 只处理新加入的 group 中的节点映射，不重复遍历已有 group
            for (var index = group.Model.nodes.Count - 1; index >= 0; index--)
            {
                var nodeID = group.Model.nodes[index];
                if (m_NodeGroupMap.ContainsKey(nodeID))
                {
                    group.Model.nodes.RemoveAt(index);
                    continue;
                }

                this.m_NodeGroupMap[nodeID] = group;
            }
        }

        public bool RemoveGroup(GroupProcessor group)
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
