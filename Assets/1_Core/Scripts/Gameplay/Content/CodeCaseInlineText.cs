using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    public readonly struct CaseInlineObject
    {
        public ObjectReferenceSpan Reference { get; }
        public int Start { get; }
        public int End { get; }
        public CaseInlineObject(ObjectReferenceSpan reference, int start, int end)
        { Reference = reference; Start = start; End = end; }
    }

    public readonly struct CaseInlineEdit
    {
        public CodeCaseInlineText Text { get; }
        public int Caret { get; }
        public CaseInlineEdit(CodeCaseInlineText text, int caret) { Text = text; Caret = caret; }
    }

    /// <summary>An authored sentence with atomic object references. The native text
    /// editor sees padded captions; only the original text and object IDs are saved.</summary>
    public sealed class CodeCaseInlineText
    {
        private const char Padding = '\u00A0';
        public ObjectReferenceText Content { get; }
        public string Source => Content.ToSource();
        public string Display { get; }
        public IReadOnlyList<CaseInlineObject> Objects { get; }

        public CodeCaseInlineText(ObjectReferenceText content)
        {
            Content = content ?? new ObjectReferenceText("");
            var display = new StringBuilder();
            var objects = new List<CaseInlineObject>();
            int previous = 0;
            foreach (ObjectReferenceSpan reference in Content.Spans)
            {
                display.Append(Content.Text, previous, reference.Start - previous);
                int start = display.Length;
                // Reserve real layout space for the object block without changing
                // the authored caption or the text shown by the game.
                display.Append(Padding).Append(Content.Text.Substring(reference.Start, reference.Length).Replace(' ', Padding)).Append(Padding);
                objects.Add(new CaseInlineObject(reference, start, display.Length));
                previous = reference.End;
            }
            display.Append(Content.Text, previous, Content.Text.Length - previous);
            Display = display.ToString();
            Objects = objects.ToArray();
        }

        public static CodeCaseInlineText Parse(string source) => new CodeCaseInlineText(ObjectReferenceText.Parse(source));

        public int Snap(int position, int direction = 0)
        {
            position = Math.Max(0, Math.Min(Display.Length, position));
            foreach (CaseInlineObject item in Objects)
                if (position > item.Start && position < item.End)
                    return direction < 0 || direction == 0 && position - item.Start < item.End - position ? item.Start : item.End;
            return position;
        }

        public bool IsBoundary(int position) => position == Snap(position);
        public (int Anchor, int Caret) SnapSelection(int anchor, int caret, int direction = 0) =>
            anchor == caret ? (Snap(anchor, direction), Snap(caret, direction)) :
            anchor < caret ? (Snap(anchor, -1), Snap(caret, 1)) : (Snap(anchor, 1), Snap(caret, -1));

        public int ContentPosition(int displayPosition, int direction = 0)
        {
            int position = Snap(displayPosition, direction);
            return position - 2 * Objects.Count(item => item.End <= position);
        }

        public int DisplayPosition(int contentPosition, int direction = 0)
        {
            int position = Math.Max(0, Math.Min(Content.Text.Length, contentPosition));
            foreach (CaseInlineObject item in Objects)
            {
                ObjectReferenceSpan reference = item.Reference;
                if (position > reference.Start && position < reference.End)
                    return direction < 0 || direction == 0 && position - reference.Start < reference.End - position ? item.Start : item.End;
            }
            return position + 2 * Objects.Count(item => item.Reference.End <= position);
        }

        public (int Start, int Length) ContentRange(int anchor, int caret)
        {
            var selection = SnapSelection(anchor, caret);
            int start = ContentPosition(Math.Min(selection.Anchor, selection.Caret));
            int end = ContentPosition(Math.Max(selection.Anchor, selection.Caret));
            return (start, end - start);
        }

        public ObjectReferenceText Copy(int anchor, int caret)
        {
            var range = ContentRange(anchor, caret);
            return Content.Slice(range.Start, range.Length);
        }

        public CaseInlineEdit Replace(int anchor, int caret, ObjectReferenceText inserted)
        {
            var range = ContentRange(anchor, caret);
            inserted ??= new ObjectReferenceText("");
            ObjectReferenceText content = ObjectReferenceText.Join("", new[]
            {
                Content.Slice(0, range.Start), inserted,
                Content.Slice(range.Start + range.Length, Content.Text.Length - range.Start - range.Length)
            });
            var result = new CodeCaseInlineText(content);
            return new CaseInlineEdit(result, result.DisplayPosition(range.Start + inserted.Text.Length, 1));
        }

        public CaseInlineEdit InsertObject(int anchor, int caret, string id, string defaultLabel)
        {
            ObjectReferenceText selected = Copy(anchor, caret);
            string label = ObjectReferenceText.IsReferenceLabel(selected.Text) ? selected.Text : defaultLabel;
            return Replace(anchor, caret, new ObjectReferenceText("").InsertReference(0, 0, id, label));
        }

        public CaseInlineEdit ReplaceObject(CaseInlineObject item, string id, string label) =>
            Replace(item.Start, item.End, new ObjectReferenceText("").InsertReference(0, 0, id, label));

        public CaseInlineEdit Unlink(CaseInlineObject item) =>
            Replace(item.Start, item.End, new ObjectReferenceText(Content.Text.Substring(item.Reference.Start, item.Reference.Length)));

        public bool TryDeleteObject(int position, bool backwards, out CaseInlineEdit edit)
        {
            foreach (CaseInlineObject item in Objects)
                if (backwards ? position > item.Start && position <= item.End : position >= item.Start && position < item.End)
                {
                    edit = Replace(item.Start, item.End, new ObjectReferenceText(""));
                    return true;
                }
            edit = default;
            return false;
        }

        /// <summary>Translate edits from the native IME-aware text control back to
        /// the document. A partially affected object is always replaced atomically.</summary>
        public CaseInlineEdit ApplyNativeEdit(string updated, int oldAnchor, int oldCaret, int newCaret, int editHint)
        {
            if (updated == Display) return new CaseInlineEdit(this, Snap(newCaret));
            var selection = SnapSelection(oldAnchor, oldCaret);
            int start = Math.Min(selection.Anchor, selection.Caret), end = Math.Max(selection.Anchor, selection.Caret);

            // Prefer the actual selected range (including caret-only insertion).
            // Equal adjacent captions must not cause an edit of the wrong object.
            if (TryReplacement(start, end, out string inserted))
                return Replace(start, end, new ObjectReferenceText(inserted));

            // Backspace/word deletion is located by the resulting native caret.
            int removed = Display.Length - updated.Length;
            if (removed > 0 && newCaret >= 0 && newCaret + removed <= Display.Length &&
                TryReplacement(newCaret, newCaret + removed, out inserted) && inserted.Length == 0)
                return Replace(newCaret, newCaret + removed, new ObjectReferenceText(""));

            start = 0; end = Display.Length; int newEnd = updated.Length;
            int prefix = Math.Min(Math.Min(end, newEnd), Math.Max(0, editHint));
            while (start < prefix && Display[start] == updated[start]) start++;
            while (end > start && newEnd > start && Display[end - 1] == updated[newEnd - 1]) { end--; newEnd--; }
            return Replace(start, end, new ObjectReferenceText(updated.Substring(start, newEnd - start)));

            bool TryReplacement(int left, int right, out string replacement)
            {
                int suffix = Display.Length - right;
                replacement = null;
                if (updated.Length < left + suffix ||
                    string.CompareOrdinal(Display, 0, updated, 0, left) != 0 ||
                    string.CompareOrdinal(Display, right, updated, updated.Length - suffix, suffix) != 0) return false;
                replacement = updated.Substring(left, updated.Length - left - suffix);
                return true;
            }
        }
    }
}
