using System;

namespace Atom.GraphProcessor
{
    [ViewModel(typeof(StickyNote))]
    public sealed class StickyNoteProcessor : ViewModel, IGraphElementProcessor, IGraphElementProcessor_Scope
    {
        protected override void DispatchNotification(System.Action action) => GraphEditSession.Publish(Owner, action);

        private StickyNote m_Model;
        private Type m_ModelType;
        public BaseGraphProcessor Owner { get; internal set; }

        public StickyNoteProcessor(StickyNote model)
        {
            this.m_Model = model;
            this.m_ModelType = model.GetType();
        }

        public StickyNote Model
        {
            get { return m_Model; }
        }

        public Type ModelType
        {
            get { return m_ModelType; }
        }

        object IGraphElementProcessor.Model
        {
            get { return m_Model; }
        }

        /// <summary> 唯一标识 </summary>
        public long ID
        {
            get { return Model.id; }
        }

        public InternalVector2Int Position
        {
            get => Model.position;
            set { GraphEditSession.CheckElement(Owner, Model); SetFieldValue(ref Model.position, value, nameof(StickyNote.position)); }
        }

        public InternalVector2Int Size
        {
            get => Model.size;
            set { GraphEditSession.CheckElement(Owner, Model); SetFieldValue(ref Model.size, value, nameof(StickyNote.size)); }
        }

        public string Title
        {
            get => Model.title;
            set { GraphEditSession.CheckElement(Owner, Model); SetFieldValue(ref Model.title, value, nameof(StickyNote.title)); }
        }

        public string Content
        {
            get => Model.content;
            set { GraphEditSession.CheckElement(Owner, Model); SetFieldValue(ref Model.content, value, nameof(StickyNote.content)); }
        }
    }
}
