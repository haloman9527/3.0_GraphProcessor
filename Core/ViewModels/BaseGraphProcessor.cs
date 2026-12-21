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
    [ViewModel(typeof(BaseGraph))]
    public partial class BaseGraphProcessor : ViewModel
    {
        /// <summary>
        /// Graph数据
        /// </summary>
        private BaseGraph m_Model;
        
        /// <summary>
        /// Graph数据Type
        /// </summary>
        private Type m_ModelType;
        
        /// <summary>
        /// Graph的操作事件
        /// </summary>
        private GraphEvents m_GraphEvents;

        /// <summary>
        /// 自定义事件
        /// </summary>
        private EventStation<string> m_Events;
        
        /// <summary>
        /// 黑板
        /// </summary>
        private BlackboardProcessor<string> m_Blackboard;

        /// <summary>
        /// 图加载/修复诊断信息
        /// </summary>
        private List<string> m_Diagnostics;
        private readonly HashSet<string> m_Reported = new HashSet<string>();

        public BaseGraphProcessor(BaseGraph model)
        {
            if (model == null)
                throw new ArgumentNullException(nameof(model));

            m_Model = model;
            m_ModelType = model.GetType();
            m_Model.pan = m_Model.pan == default ? InternalVector2Int.zero : m_Model.pan;
            m_Model.zoom = m_Model.zoom == 0 ? 1 : m_Model.zoom;
            // notes 在 BaseGraph 中已初始化，此处保持防御性空检查与 nodes/connections 对齐
            if (m_Model.nodes == null) m_Model.nodes = new List<BaseNode>();
            if (m_Model.connections == null) m_Model.connections = new List<BaseConnection>();
            if (m_Model.groups == null) m_Model.groups = new List<Group>();
            if (m_Model.notes == null) m_Model.notes = new List<StickyNote>();
            if (m_Model.placemats == null) m_Model.placemats = new List<PlacematData>();

            m_GraphEvents = new GraphEvents();
            m_Events = new EventStation<string>();
            m_Blackboard = new BlackboardProcessor<string>(new Blackboard<string>(), new EventStation<string>());
            m_Diagnostics = new List<string>(16);

            BeginInitNodes();
            BeginInitConnections();
            EndInitConnections();
            EndInitNodes();
            InitGroups();
            InitNotes();
            InitPlacemats();
            HasUnresolvedIssues = m_Diagnostics.Count != 0;
        }
        
        public BaseGraph Model
        {
            get { return m_Model; }
        }

        public Type ModelType
        {
            get { return m_ModelType; }
        }

        public InternalVector2Int Pan
        {
            get => Model.pan;
            set => SetFieldValue(ref Model.pan, value, nameof(BaseGraph.pan));
        }

        public float Zoom
        {
            get => Model.zoom;
            set => SetFieldValue(ref Model.zoom, value, nameof(BaseGraph.zoom));
        }

        public GraphEvents GraphEvents
        {
            get { return m_GraphEvents; }
        }

        public EventStation<string> Events
        {
            get { return m_Events; }
        }

        public BlackboardProcessor<string> Blackboard
        {
            get { return m_Blackboard; }
        }

        public IReadOnlyList<string> Diagnostics
        {
            get { return m_Diagnostics; }
        }

        // 仅加载阶段的损坏记录阻止覆盖，运行期的求值错误不影响保存。
        public bool HasUnresolvedIssues { get; private set; }

        public virtual GraphValidationResult ValidateModel()
        {
            return GraphValidationUtil.Validate(m_Model);
        }

        public GraphValidationResult RepairModel()
        {
            var result = GraphValidationUtil.Repair(m_Model);
            AppendDiagnostics(result.Messages);
            return result;
        }

        internal void ReportDiagnostic(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return;
            if (m_Reported.Add(message)) m_Diagnostics.Add(message);
        }

        internal void AppendDiagnostics(IEnumerable<string> messages)
        {
            if (messages == null)
                return;

            foreach (var message in messages)
            {
                ReportDiagnostic(message);
            }
        }
    }
}
