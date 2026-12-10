using System;
using System.Text;
using Codetective.Operations;

namespace Codetective.Terminal
{
    public enum CompletionKey { Tab, Enter, Space }
    public enum CompletionKeyAction { Accept, Submit, TypeCharacter, None }

    /// <summary>A proposed edit. Displaying it never changes the input or executes a command.</summary>
    public readonly struct InlineCompletion
    {
        public string Text { get; }
        public int Caret { get; }
        public ObjectReferenceText References { get; }
        private bool AddsReference { get; }
        private bool SubmitOnExactEnter { get; }
        public InlineCompletion(string text, int caret)
        {
            Text = text ?? "";
            Caret = Math.Max(0, Math.Min(caret, Text.Length));
            References = null;
            AddsReference = false;
            SubmitOnExactEnter = false;
        }
        public InlineCompletion(ObjectReferenceText content, int caret, bool addsReference, bool submitOnExactEnter = false) : this(content.Text, caret)
        { References = content; AddsReference = addsReference; SubmitOnExactEnter = submitOnExactEnter; }
        public bool Changes(TerminalCompletionInput input) => input.Anchor == input.Caret && (Text != input.Text || AddsReference);

        public InlineCompletion PreferExactSubmission() => References == null ? this : new InlineCompletion(References, Caret, AddsReference, true);

        public InlineCompletion ForSpaceKey()
        {
            int separator = Caret;
            while (separator > 0 && Text[separator - 1] == ' ') separator--;
            if (separator == Caret) return this;

            // The key supplies the separator; discard the suggestion's automatic padding.
            string completed = Text.Remove(separator, Caret - separator);
            if (separator == completed.Length || completed[separator] != ' ')
                completed = completed.Insert(separator, " ");
            return References == null ? new InlineCompletion(completed, separator + 1) :
                new InlineCompletion(new ObjectReferenceText(completed, References.Spans), separator + 1, AddsReference, SubmitOnExactEnter);
        }

        public string SuffixFor(TerminalCompletionInput input)
        {
            if (!Changes(input)) return "";
            string typed = input.Text.Substring(0, input.Caret).Normalize(NormalizationForm.FormKD);
            string proposed = Text.Substring(0, Caret);
            if (!proposed.Normalize(NormalizationForm.FormKD).StartsWith(typed, StringComparison.Ordinal)) return "";
            int consumed = 0;
            int decomposed = 0;
            // An unfinished Hangul syllable occupies one visible character. Keep that
            // character solid and preview only characters following the proposed syllable.
            while (consumed < proposed.Length && decomposed < typed.Length)
            {
                int count = char.IsHighSurrogate(proposed[consumed]) && consumed + 1 < proposed.Length ? 2 : 1;
                decomposed += proposed.Substring(consumed, count).Normalize(NormalizationForm.FormKD).Length;
                consumed += count;
            }
            return proposed.Substring(consumed);
        }
        public string PreviewFrom(int visibleStart) => Text.Substring(Math.Max(0, Math.Min(visibleStart, Caret)),
            Caret - Math.Max(0, Math.Min(visibleStart, Caret)));
        public static CompletionKeyAction Resolve(CompletionKey key, TerminalCompletionInput input, InlineCompletion? suggestion, bool submitOnEnter)
        {
            if (suggestion.HasValue && suggestion.Value.Changes(input))
            {
                InlineCompletion proposed = suggestion.Value;
                string typed = input.Text.Normalize(NormalizationForm.FormC);
                string completed = proposed.Text.Normalize(NormalizationForm.FormC);
                // An unselected displayed caption may be entered normally.
                // In particular, Space inside a multi-word name is its own
                // character, not an instruction to accept the whole link.
                if (proposed.SubmitOnExactEnter && key == CompletionKey.Space && completed.Length > typed.Length &&
                    completed.StartsWith(typed, StringComparison.Ordinal) && char.IsWhiteSpace(completed[typed.Length]))
                    return CompletionKeyAction.TypeCharacter;
                bool exactEnter = proposed.SubmitOnExactEnter && key == CompletionKey.Enter &&
                    (completed == typed || completed == typed + ".");
                if (!exactEnter && (key != CompletionKey.Space || HasTypedPrefix(input))) return CompletionKeyAction.Accept;
            }
            if (key == CompletionKey.Enter) return submitOnEnter ? CompletionKeyAction.Submit : CompletionKeyAction.TypeCharacter;
            return key == CompletionKey.Space ? CompletionKeyAction.TypeCharacter : CompletionKeyAction.None;
        }

        private static bool HasTypedPrefix(TerminalCompletionInput input)
        {
            if (input.Caret == 0) return false;
            // After '=', '.', '(' or a separator, the next name has not been typed yet.
            char last = input.Text[input.Caret - 1];
            return char.IsLetterOrDigit(last) || last == '_';
        }
    }
}
