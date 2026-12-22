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
    [Serializable]
    public class BaseGraph
    {
        public float zoom = 1;
        public InternalVector2Int pan = new InternalVector2Int(0, 0);
#if UNITY_5_3_OR_NEWER
        [UnityEngine.SerializeReference]
#endif
        public List<BaseNode> nodes = new List<BaseNode>();
#if UNITY_5_3_OR_NEWER
        [UnityEngine.SerializeField, UnityEngine.HideInInspector]
#endif
        internal List<SavedNodeInfo> identities;
#if UNITY_5_3_OR_NEWER
        [UnityEngine.SerializeReference]
#endif
        public List<BaseConnection> connections = new List<BaseConnection>();
        public List<GraphVariable> variables = new List<GraphVariable>();
        public List<Group> groups = new List<Group>();
        public List<StickyNote> notes = new List<StickyNote>();

        // 只用于读取旧资产。背景板未记录成员，迁移时不根据矩形猜测归属。
#if UNITY_5_3_OR_NEWER
        [UnityEngine.SerializeField, UnityEngine.HideInInspector]
#endif
        private List<PlacematData> placemats = new List<PlacematData>();

        internal void MigratePlacemats()
        {
            if (placemats == null || placemats.Count == 0) return;
            var used = new HashSet<long>();
            foreach (var group in groups)
                if (group != null) used.Add(group.id);
            // 先保留所有可沿用的旧编号，冲突项按原顺序分配新编号。
            var reserved = new HashSet<long>(used);
            foreach (var item in placemats)
                if (item != null) reserved.Add(item.id);
            long next = 1;
            foreach (var item in placemats)
            {
                if (item == null) continue;
                long id = item.id;
                if (!used.Add(id))
                {
                    while (reserved.Contains(next)) next++;
                    id = next++;
                    used.Add(id);
                }
                groups.Add(new Group
                {
                    id = id, groupName = item.title, position = item.position, backgroundColor = item.color,
                    manualSize = true, size = item.size.x > 0 && item.size.y > 0 ? item.size : new InternalVector2Int(420, 260)
                });
            }
            placemats.Clear();
        }
    }
}
