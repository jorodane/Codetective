using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Codetective.Operations
{
    public readonly struct ObjectReferenceSpan
    {
        public int Start { get; }
        public int Length { get; }
        public int End => Start + Length;
        public string Id { get; }

        public ObjectReferenceSpan(int start, int length, string id)
        { Start = start; Length = length; Id = id; }

        public ObjectReferenceSpan Shift(int offset) => new ObjectReferenceSpan(Start + offset, Length, Id);
    }

    /// <summary>Write [[objectId|visible label]] in story text to attach a stable object ID to a phrase.</summary>
    public sealed class ObjectReferenceText
    {
        private static readonly Regex Links = new Regex(@"\[\[([^|\[\]\r\n]+)\|([^\[\]\r\n]+)\]\]");
        public string Text { get; }
        public IReadOnlyList<ObjectReferenceSpan> Spans { get; }

        public ObjectReferenceText(string text, IReadOnlyList<ObjectReferenceSpan> spans = null)
        { Text = text ?? ""; Spans = spans ?? Array.Empty<ObjectReferenceSpan>(); }

        public static ObjectReferenceText Parse(string source)
        {
            if (string.IsNullOrEmpty(source) || !source.Contains("[[")) return new ObjectReferenceText(source);
            var text = new StringBuilder();
            var spans = new List<ObjectReferenceSpan>();
            int start = 0;
            foreach (Match link in Links.Matches(source))
            {
                text.Append(source, start, link.Index - start);
                string label = link.Groups[2].Value;
                spans.Add(new ObjectReferenceSpan(text.Length, label.Length, link.Groups[1].Value));
                text.Append(label);
                start = link.Index + link.Length;
            }
            text.Append(source, start, source.Length - start);
            return new ObjectReferenceText(text.ToString(), spans);
        }

        public static string PlainText(string source) => string.IsNullOrEmpty(source) || !source.Contains("[[")
            ? source ?? "" : Links.Replace(source, "$2");

        public string ToSource()
        {
            var source = new StringBuilder();
            int start = 0;
            foreach (ObjectReferenceSpan span in Spans)
            {
                source.Append(Text, start, span.Start - start).Append("[[").Append(span.Id).Append('|')
                    .Append(Text, span.Start, span.Length).Append("]]");
                start = span.End;
            }
            return source.Append(Text, start, Text.Length - start).ToString();
        }

        public ObjectReferenceText WithText(string updated, int editStart = int.MaxValue, bool preserveEditedLabels = true)
        {
            if (Text == updated) return this;
            if (Spans.Count == 0) return new ObjectReferenceText(updated);
            int start = 0, oldEnd = Text.Length, newEnd = updated.Length;
            int prefixLimit = Math.Min(editStart, Math.Min(oldEnd, newEnd));
            while (start < prefixLimit && Text[start] == updated[start]) start++;
            while (oldEnd > start && newEnd > start && Text[oldEnd - 1] == updated[newEnd - 1])
            {
                oldEnd--;
                newEnd--;
            }
            int delta = newEnd - oldEnd;
            var spans = new List<ObjectReferenceSpan>();
            foreach (ObjectReferenceSpan span in Spans)
            {
                if (span.End <= start) spans.Add(span);
                else if (span.Start >= oldEnd) spans.Add(span.Shift(delta));
                else if (preserveEditedLabels && span.Start <= start && span.End >= oldEnd && span.Length + delta > 0 &&
                    IsReferenceLabel(updated.Substring(span.Start, span.Length + delta)))
                    spans.Add(new ObjectReferenceSpan(span.Start, span.Length + delta, span.Id));
            }
            return new ObjectReferenceText(updated, spans);
        }

        public ObjectReferenceText InsertReference(int start, int length, string id, string label)
        {
            if (string.IsNullOrEmpty(id) || id.IndexOfAny(new[] { '|', '[', ']', '\r', '\n' }) >= 0 || !IsReferenceLabel(label))
                throw new ArgumentException("자료 참조의 이름 또는 표시 문구가 유효하지 않습니다.");
            int end = start + length;
            int delta = label.Length - length;
            var spans = Spans.Where(span => span.End <= start || span.Start >= end)
                .Select(span => span.Start >= end ? span.Shift(delta) : span)
                .Append(new ObjectReferenceSpan(start, label.Length, id)).OrderBy(span => span.Start).ToArray();
            return new ObjectReferenceText(Text.Remove(start, length).Insert(start, label), spans);
        }

        public ObjectReferenceText RemoveReference(int index) =>
            new ObjectReferenceText(Text, Spans.Where((_, spanIndex) => spanIndex != index).ToArray());

        public static bool IsReferenceLabel(string label) =>
            !string.IsNullOrWhiteSpace(label) && label.IndexOfAny(new[] { '[', ']', '\r', '\n' }) < 0;

        public ObjectReferenceText Slice(int start, int length) => new ObjectReferenceText(Text.Substring(start, length),
            Spans.Where(span => span.Start >= start && span.End <= start + length).Select(span => span.Shift(-start)).ToArray());

        public static ObjectReferenceText Join(string separator, IEnumerable<ObjectReferenceText> entries)
        {
            var text = new StringBuilder();
            var spans = new List<ObjectReferenceSpan>();
            foreach (ObjectReferenceText entry in entries)
            {
                if (text.Length > 0) text.Append(separator);
                foreach (ObjectReferenceSpan span in entry.Spans) spans.Add(span.Shift(text.Length));
                text.Append(entry.Text);
            }
            return new ObjectReferenceText(text.ToString(), spans);
        }
    }
}
