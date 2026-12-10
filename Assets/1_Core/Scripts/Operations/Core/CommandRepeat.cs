using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Codetective.Operations
{
    [Serializable]
    public sealed class CommandExecutionRecord
    {
        public string targetId, operation, arguments, conditions;
        public bool completed;
        internal (string Target, string Operation, string Arguments) Identity => (targetId, operation, arguments);
        internal CommandExecutionRecord Copy() => (CommandExecutionRecord)MemberwiseClone();
    }

    internal sealed class CommandExecutionHistory
    {
        private sealed class CommandRecords
        {
            // Keep the selected record separate from completed variants. A new
            // condition can become current without modifying an earlier record.
            internal CommandExecutionRecord Current;
            internal readonly Dictionary<string, CommandExecutionRecord> Completed =
                new Dictionary<string, CommandExecutionRecord>(StringComparer.Ordinal);

            internal CommandExecutionRecord Select((string Target, string Operation, string Arguments) key, string conditions)
            {
                if (Current != null && Current.conditions == conditions) return Current;
                if (!Completed.TryGetValue(conditions, out CommandExecutionRecord record))
                    record = new CommandExecutionRecord { targetId = key.Target, operation = key.Operation, arguments = key.Arguments, conditions = conditions };
                return Current = record;
            }
        }

        private readonly Dictionary<(string Target, string Operation, string Arguments), CommandRecords> commands =
            new Dictionary<(string, string, string), CommandRecords>();
        internal bool Any => commands.Count > 0;
        internal bool Contains((string Target, string Operation, string Arguments) key) => commands.ContainsKey(key);
        private IEnumerable<CommandExecutionRecord> Records => commands.Values.SelectMany(command => command.Completed.Values);

        internal CommandExecutionRecord Select((string Target, string Operation, string Arguments) key, string conditions) =>
            commands.TryGetValue(key, out CommandRecords command) ? command.Select(key, conditions) : null;

        internal void Complete((string Target, string Operation, string Arguments) key, string conditions)
        {
            if (!commands.TryGetValue(key, out CommandRecords command))
                commands.Add(key, command = new CommandRecords());
            CommandExecutionRecord record = command.Select(key, conditions);
            record.completed = true;
            command.Completed[conditions] = record;
        }

        internal void Clear() => commands.Clear();

        internal void PublishTo(CommandExecutionHistory history)
        {
            foreach (CommandExecutionRecord record in Records) history.Complete(record.Identity, record.conditions);
            Clear();
        }

        internal CommandExecutionRecord[] Capture() => Records.Select(record => record.Copy()).ToArray();

        internal void Restore(CommandExecutionRecord[] saved)
        {
            Clear();
            foreach (CommandExecutionRecord record in saved ?? Array.Empty<CommandExecutionRecord>())
                if (record?.completed == true && !string.IsNullOrEmpty(record.targetId) && !string.IsNullOrEmpty(record.operation) &&
                    record.arguments?.Length == 44 && record.conditions?.Length == 44)
                    Complete(record.Identity, record.conditions);
        }
    }

    // Length prefixes keep text, object IDs and collection boundaries unambiguous.
    internal sealed class CommandFingerprint
    {
        private readonly StringBuilder parts = new StringBuilder();

        internal void Add(string value)
        {
            value = value ?? "";
            parts.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value);
        }

        internal void Add(double value) => Add((value == 0 ? 0 : value).ToString("R", CultureInfo.InvariantCulture));

        internal void Add(Datum value, bool referenceIdentity = false)
        {
            Add((int)value.kind);
            if (value.kind == DataKind.Array || value.kind == DataKind.Dictionary)
            {
                Datum[] elements = value.Elements;
                Add(elements.Length);
                foreach (Datum element in elements) Add(element, referenceIdentity);
                return;
            }
            if (referenceIdentity && !string.IsNullOrEmpty(value.id) &&
                (value.CanReferenceEntity || value.kind == DataKind.Protocol || value.kind == DataKind.Task))
            {
                Add("reference"); Add(value.id);
                return;
            }

            Add(value.id);
            Add(value.number);
            Add(value.text); Add(value.textKey);
            if (referenceIdentity) return;
            Add(value.schemaId); Add(value.label); Add(value.labelKey);
        }

        internal string Finish()
        {
            using (var hash = SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(parts.ToString())));
        }

        internal static string Value(Datum value)
        {
            var fingerprint = new CommandFingerprint();
            fingerprint.Add(value);
            return fingerprint.Finish();
        }
    }

    public sealed partial class KernelRuntime
    {
        private readonly CommandExecutionHistory commandExecutions = new CommandExecutionHistory();

        private static (string Target, string Operation, string Arguments) CommandIdentity(Entity target, string member, Datum[] arguments)
        {
            var key = new CommandFingerprint();
            key.Add(arguments.Length);
            foreach (Datum argument in arguments) key.Add(argument, referenceIdentity: true);
            return (target.Id, member, key.Finish());
        }

        private void RememberCommand((string Target, string Operation, string Arguments) identity, string conditions, string agent)
        {
            if (string.IsNullOrEmpty(conditions)) return;
            CommandExecutionHistory history = Agent(agent)?.CommandExecutions ?? commandExecutions;
            history.Complete(identity, conditions);
        }

        private void RememberAction(Operation operation, Invocation invocation)
        {
            try
            {
                string content = invocation.CompletedContent?.Invoke() ?? ActionContent(operation, invocation);
                RememberCommand(CommandIdentity(invocation.Target, operation.HistoryKey, invocation.Arguments), content, invocation.AgentId);
            }
            catch (CommandException) { /* An unavailable comparison does not undo a completed action. */ }
        }

        // Legacy callbacks have no authored response definition. Compare the state they can
        // read without calling a potentially state-changing delegate during completion.
        private string ActionContent(Operation operation, Invocation call)
        {
            if (operation.RepeatContent != null) return operation.RepeatContent(call);
            if (operation.ReadOnly) return CommandFingerprint.Value(operation.Invoke(call) ?? Datum.Empty);

            var state = new CommandFingerprint();
            state.Add(operation.Key);
            AddObjectState(state, call.Target);
            foreach (Datum value in call.Arguments) AddArgumentState(state, value);
            foreach (string fact in Facts.OrderBy(f => f, StringComparer.Ordinal)) { state.Add("fact"); state.Add(fact); }
            foreach (string authority in Authorities.OrderBy(a => a, StringComparer.Ordinal)) { state.Add("authority"); state.Add(authority); }
            foreach (var trigger in triggers.OrderBy(p => p.Key, StringComparer.Ordinal))
            { state.Add("trigger"); state.Add(trigger.Key); state.Add(trigger.Value ? 1 : 0); }
            foreach (var quest in quests.OrderBy(p => p.Key, StringComparer.Ordinal))
            { state.Add("quest"); state.Add(quest.Key); state.Add(quest.Value.stage); state.Add((int)quest.Value.status); }
            return state.Finish();
        }

        private void AddArgumentState(CommandFingerprint state, Datum value)
        {
            if (value.kind == DataKind.Array || value.kind == DataKind.Dictionary)
            {
                foreach (Datum element in value.Elements) AddArgumentState(state, element);
            }
            else if (ReferenceTarget(value) is Entity target) AddObjectState(state, target);
        }

        internal void AddObjectState(CommandFingerprint state, Entity target)
        {
            state.Add(target.Id); state.Add(target.Schema.Id);
            foreach (VariableDefinition field in target.Variables.OrderBy(field => field.Code, StringComparer.Ordinal))
            {
                if (VariableDenial(target, field, null) != null) continue;
                state.Add(field.Code); state.Add(target.GetValue(field.Code));
            }
            foreach (var child in target.Children.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                state.Add("child"); state.Add(child.Key); state.Add(child.Value.Id);
            }
        }

        public bool IsCompletedCommand(string source, bool linkObjects = false, IReadOnlyList<DisplayedObjectReference> displayedReferences = null) =>
            FindCommandExecution(source, linkObjects, displayedReferences)?.completed == true;

        private CommandExecutionRecord FindCommandExecution(string source, bool linkObjects, IReadOnlyList<DisplayedObjectReference> displayedReferences = null)
        {
            if (!commandExecutions.Any || TerminalInputLocked || string.IsNullOrWhiteSpace(source) ||
                !source.Contains(".") || source.IndexOfAny(new[] { '\r', '\n' }) >= 0) return null;
            try
            {
                string command = Normalize(source.Trim()).TrimEnd(';').TrimEnd();
                if (linkObjects) command = EncodeDisplayedReferences(command, displayedReferences);
                Statement statement = new CommandParser(command).ReadSingle();
                Expression action = statement.Value;
                if (action.Path == null || action.Path.Length < 2) return null;
                if (linkObjects)
                {
                    if (statement.AssignPath != null) RequireLinkedObject(statement.AssignPath[0]);
                    RequireLinkedObjects(action);
                }
                RequireTutorialStatementPermission(statement);
                if (statement.Assign != null) CheckName(statement.Assign);
                if (statement.AssignPath != null)
                    CheckVariableWrite(ResolveEntity(statement.AssignPath.Take(statement.AssignPath.Length - 1).ToArray(), null),
                        statement.AssignPath.Last(), null);

                Entity target = ResolveEntity(action.Path.Take(action.Path.Length - 1).ToArray(), null);
                string member = action.Path.Last();
                Datum[] arguments = Array.Empty<Datum>();
                Operation operation;
                if (action.IsCall)
                {
                    if (IsDayEnded) return null;
                    arguments = action.Arguments.Select(argument => Evaluate(argument, null, null, inspectOnly: true)).ToArray();
                    operation = ResolveOperation(target, member, arguments, null);
                }
                else
                {
                    if (KnownChildren(target).Any(child => child.Key == member || child.Value.AllNames.Contains(member))) return null;
                    VariableDefinition field = target.FindVariable(member);
                    if (field != null)
                    {
                        if (VariableDenial(target, field, null) != null) return null;
                        var identity = CommandIdentity(target, field.Code + ":field", arguments);
                        return commandExecutions.Contains(identity)
                            ? commandExecutions.Select(identity, CommandFingerprint.Value(ReadPlayerField(target, field))) : null;
                    }
                    operation = target.Find(member);
                    if (operation == null || !operation.Property || OperationDenial(target, operation, null) != null) return null;
                }

                var call = new Invocation { Runtime = this, Target = target, Arguments = arguments };
                if (operation.RepeatRedirect != null)
                {
                    (operation, call) = operation.RepeatRedirect(call);
                    if (operation == null) return null;
                }
                var invocation = CommandIdentity(call.Target, operation.HistoryKey, call.Arguments);
                return commandExecutions.Contains(invocation) ? commandExecutions.Select(invocation, ActionContent(operation, call)) : null;
            }
            catch (CommandException) { return null; }
        }
    }
}
