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

        public TerminalCompletion(string displayText, string replacementText, bool previouslyCompleted = false)
        {
            DisplayText = displayText;
            ReplacementText = replacementText;
            PreviouslyCompleted = previouslyCompleted;
        }
    }

    /// <summary>One play session. Allocations and completion candidates share the same source of truth.</summary>
    public sealed class TerminalSession
    {
        private static readonly string[] Commands = { "free", "help", "answer" };
        public const string HelpText = KernelRuntime.Help;
        private readonly Dictionary<int, MemorySlot> wrappers = new Dictionary<int, MemorySlot>();
        public KernelRuntime Runtime { get; }
        public TerminalSession(KernelRuntime runtime = null) { Runtime = runtime ?? new KernelRuntime(); }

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
            ExecutionResult result = Runtime.ExecuteLinkedInput(source, displayedSource);
            return new CommandResult(result.Success, result.Message, result.LinkedContent);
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
                return Commands.Where(Runtime.CanUseTerminalKeyword)
                    .Select(command => new { Code = command, Name = CommandVocabulary.Match(CommandVocabulary.KeywordName(command, Runtime.Language),
                        CommandVocabulary.KeywordNames(command), line, isComposing) }).Where(c => c.Name != null)
                    .Select(command => new TerminalCompletion(command.Name, command.Code == "help" ? command.Name : command.Name + " "))
                    .Concat(Runtime.Complete(line, isComposing, linkObjects).Select(c => new TerminalCompletion(c.Label, c.Replacement, c.PreviouslyCompleted))).ToArray();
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
                // The question lists all options. An empty argument must not select one by default.
                if (prefix.Length == 0 || Runtime.IsTerminalAnswerKey(prefix))
                    return Array.Empty<TerminalCompletion>();
                return Runtime.TerminalAnswerKeys.Where(key => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    .Select(key => new TerminalCompletion("[" + key + "]", enteredCommand + " " + key)).ToArray();
            }
            if (canonicalCommand != "free")
                return Runtime.Complete(line, isComposing, linkObjects).Select(c => new TerminalCompletion(c.Label, c.Replacement, c.PreviouslyCompleted)).ToArray();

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
