using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Codetective.Operations;

namespace Codetective.Terminal
{
    /// <summary>A named slot in the game's simulated memory, not an OS memory address.</summary>
    public sealed class MemorySlot
    {
        private readonly DataSlot slot;
        public int Id => slot.id;
        public string Name => slot.name;
        public Datum Value => slot.value;

        internal MemorySlot(DataSlot slot)
        {
            this.slot = slot;
        }
        internal bool References(DataSlot value) => ReferenceEquals(slot, value);
    }

    public readonly struct CommandResult
    {
        public bool Success { get; }
        public string Message { get; }
        public ObjectReferenceText LinkedContent { get; }

        public CommandResult(bool success, string message, ObjectReferenceText linkedContent = null)
        {
            Success = success;
            Message = message;
            LinkedContent = linkedContent;
        }
    }

    public readonly struct TerminalCompletion
    {
        public string DisplayText { get; }
        public string ReplacementText { get; }
        public bool PreviouslyCompleted { get; }
        public DisplayedObjectReference? DisplayedReference { get; }

        public TerminalCompletion(string displayText, string replacementText, bool previouslyCompleted = false,
            DisplayedObjectReference? displayedReference = null)
        {
            DisplayText = displayText;
            ReplacementText = replacementText;
            PreviouslyCompleted = previouslyCompleted;
            DisplayedReference = displayedReference;
        }
    }

    /// <summary>One play session. Allocations and completion candidates share the same source of truth.</summary>
    public sealed class TerminalSession
    {
        private static readonly string[] Commands = { "free", "help", "answer" };
        public const string HelpText = KernelRuntime.Help;
        private readonly Dictionary<int, MemorySlot> wrappers = new Dictionary<int, MemorySlot>();
        private readonly Dictionary<string, DisplayedObjectReference[]> referenceSources = new Dictionary<string, DisplayedObjectReference[]>(StringComparer.Ordinal);
        private DisplayedObjectReference[] displayedReferences = Array.Empty<DisplayedObjectReference>();
        public IReadOnlyList<DisplayedObjectReference> DisplayedReferences => displayedReferences;
        public int DisplayedReferenceRevision { get; private set; }
        public KernelRuntime Runtime { get; }
        public TerminalSession(KernelRuntime runtime = null) { Runtime = runtime ?? new KernelRuntime(); }

        // UI sources are deliberately session-local: only actually shown links
        // enter this vocabulary, never a scan of future case/world data.
        public void SetDisplayedReferences(string source, IEnumerable<DisplayedObjectReference> references)
        {
            var next = (references ?? Enumerable.Empty<DisplayedObjectReference>()).Where(reference =>
                !string.IsNullOrEmpty(reference.Id) && ObjectReferenceText.IsReferenceLabel(reference.Label)).Distinct().ToArray();
            if (referenceSources.TryGetValue(source, out DisplayedObjectReference[] previous) && previous.SequenceEqual(next)) return;
            if (next.Length == 0) referenceSources.Remove(source);
            else referenceSources[source] = next;
            var merged = referenceSources.Values.SelectMany(items => items).Distinct().ToArray();
            if (displayedReferences.SequenceEqual(merged)) return;
            displayedReferences = merged; DisplayedReferenceRevision++;
        }

        public int Count => Runtime.Data.Count;
        public IReadOnlyList<MemorySlot> Memory => Runtime.Data.Values.OrderBy(slot => slot.id).Select(Wrap).ToArray();
        private MemorySlot Wrap(DataSlot slot)
        {
            if (!wrappers.TryGetValue(slot.id, out MemorySlot wrapper) || !wrapper.References(slot))
                wrappers[slot.id] = wrapper = new MemorySlot(slot);
            return wrapper;
        }

        public CommandResult Execute(string line)
        {
            ExecutionResult result = Runtime.Execute(line);
            return new CommandResult(result.Success, result.Message, result.LinkedContent);
        }

        public CommandResult ExecuteLinkedInput(string source, string displayedSource)
        {
            ExecutionResult result = Runtime.ExecuteLinkedInput(source, displayedSource, displayedReferences);
            return new CommandResult(result.Success, result.Message, result.LinkedContent);
        }

        public bool IsCompletedLinkedCommand(string source) => Runtime.IsCompletedCommand(source, true, displayedReferences);

        private IEnumerable<TerminalCompletion> CompleteValues(string line, bool isComposing, bool linkObjects) =>
            Runtime.Complete(line, isComposing, linkObjects, displayedReferences)
                .Select(c => new TerminalCompletion(c.Label, c.Replacement, c.PreviouslyCompleted, c.DisplayedReference));

        private IEnumerable<TerminalCompletion> CompleteAnswers(string prefix, bool isComposing, string command = "")
        {
            string comparison = ComparisonForm(prefix, isComposing);
            return Runtime.TerminalAnswerKeys
                .Where(key => ComparisonForm(key, isComposing).StartsWith(comparison, StringComparison.OrdinalIgnoreCase))
                .Select(key => new TerminalCompletion("[" + key + "]", command + key));
        }

        public IReadOnlyList<TerminalCompletion> Complete(string line, bool isComposing = false, bool linkObjects = false)
        {
            line = (line ?? string.Empty).Normalize(NormalizationForm.FormC).TrimStart();
            if (line.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                return Array.Empty<TerminalCompletion>();

            // A complete answer should submit with Enter even if a reference has the same name.
            if (Runtime.IsTerminalAnswerKey(line.TrimEnd().TrimEnd(';').TrimEnd()))
                return Array.Empty<TerminalCompletion>();

            int separator = -1;
            for (int i = 0; i < line.Length; i++)
            {
                if (char.IsWhiteSpace(line[i]))
                {
                    separator = i;
                    break;
                }
            }

            if (separator < 0)
            {
                var commands = Commands.Where(Runtime.CanUseTerminalKeyword)
                    .Select(command => new { Code = command, Name = CommandVocabulary.Match(CommandVocabulary.KeywordName(command, Runtime.Language),
                        CommandVocabulary.KeywordNames(command), line, isComposing) }).Where(c => c.Name != null)
                    .Select(command => new TerminalCompletion(command.Name, command.Code == "help" ? command.Name : command.Name + " "));
                return CompleteAnswers(line, isComposing).Concat(commands).Concat(CompleteValues(line, isComposing, linkObjects)).ToArray();
            }

            string enteredCommand = line.Substring(0, separator);
            string canonicalCommand = CommandVocabulary.Keyword(enteredCommand);
            string prefix = line.Substring(separator).TrimStart();
            // These spellings also work as reference names on the left of an assignment.
            if ((canonicalCommand == "code" || canonicalCommand == "answer") && prefix.StartsWith("=", StringComparison.Ordinal))
                canonicalCommand = null;
            if (!Runtime.CanUseTerminalKeyword(canonicalCommand)) return Array.Empty<TerminalCompletion>();
            if (canonicalCommand == "help") return Array.Empty<TerminalCompletion>();
            if (canonicalCommand == "answer")
            {
                // Typing the explicit command alone leaves the argument for the player.
                if (prefix.Length == 0 || Runtime.IsTerminalAnswerKey(prefix))
                    return Array.Empty<TerminalCompletion>();
                return CompleteAnswers(prefix, isComposing, enteredCommand + " ").ToArray();
            }
            if (canonicalCommand != "free")
                return CompleteValues(line, isComposing, linkObjects).ToArray();

            if (prefix.Any(char.IsWhiteSpace))
                return Array.Empty<TerminalCompletion>();

            prefix = ComparisonForm(prefix, isComposing);
            return Runtime.Data.Keys.Where(name => ComparisonForm(name, isComposing).StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(name => name, StringComparer.Ordinal)
                .Select(name => new TerminalCompletion(name, enteredCommand + " " + name)).ToArray();
        }

        private static string ComparisonForm(string value, bool isComposing)
        {
            // Compare composing Korean names as jamo: ㄷ / 다 / 단 can suggest 단서.
            // Keep committed text matching exact, including case and complete syllables.
            return isComposing ? value.Normalize(NormalizationForm.FormKD) : value;
        }

        private static string[] Tokenize(string line)
        {
            return line.Normalize(NormalizationForm.FormC)
                .Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        }
    }
}
