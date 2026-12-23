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

        private Dictionary<long, StickyNoteProcessor> m_Notes;

        #endregion

        #region Properties

        public IReadOnlyDictionary<long, StickyNoteProcessor> Notes
        {
            get { return m_Notes; }
        }

        #endregion

        private void InitNotes()
        {
            if (m_Model.notes == null)
                m_Model.notes = new List<StickyNote>();

            m_Notes = new Dictionary<long, StickyNoteProcessor>(m_Model.notes.Count);
            for (var index = 0; index < m_Model.notes.Count; index++)
            {
                var note = m_Model.notes[index];
                if (note == null)
                {
                    ReportDiagnostic($"[MissingNote] 第 {index + 1} 条便签为空，已隔离。");
                    continue;
                }

                if (m_Notes.ContainsKey(note.id))
                {
                    ReportDiagnostic($"[DuplicateNote] 便签 #{note.id} 重复，已隔离。");
                    continue;
                }

                var noteProcessor = ViewModelFactory.ProduceViewModel(note) as StickyNoteProcessor;
                noteProcessor.Owner = this;
                m_Notes.Add(note.id, noteProcessor);
            }
        }

        #region API

        public void AddNote(string title, string content, InternalVector2Int position)
        {
            var note = new StickyNote();
            note.id = GraphProcessorUtil.GenerateId();
            note.position = position;
            note.title = title;
            note.content = content;
            AddNote(ViewModelFactory.ProduceViewModel(note) as StickyNoteProcessor);
        }

        public void AddNote(StickyNoteProcessor note) => InsertNote(note, Model.notes.Count);

        internal void InsertNote(StickyNoteProcessor note, int index)
        {
            if ((uint)index > Model.notes.Count) throw new ArgumentOutOfRangeException(nameof(index));
            GraphEditSession.RequireWrite(this);
            if (note == null || m_Notes.ContainsKey(note.ID))
                return;

            if (note.Owner != null && note.Owner != this) throw new InvalidOperationException("便签属于其他图。");
            GraphEditSession.RequireAvailable(note.Model, this);
            GraphEditSession.Find(Model)?.TrackElement(note.Model, true);
            note.Owner = this;
            m_Notes.Add(note.ID, note);
            m_Model.notes.Insert(index, note.Model);
            m_GraphEvents.Publish(new AddNoteEventArgs(note));
        }

        public void RemoveNote(long id)
        {
            GraphEditSession.RequireWrite(this);
            if (!m_Notes.TryGetValue(id, out var note))
                return;
            GraphEditSession.RequireOwner(this, note.Model);
            m_Notes.Remove(note.ID);
            note.Owner = null;
            GraphEditSession.Find(Model)?.TrackElement(note.Model, false);
            m_Model.notes.Remove(note.Model);
            m_GraphEvents.Publish(new RemoveNoteEventArgs(note));
        }

        #endregion
    }
}
