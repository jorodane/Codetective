using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    /// <summary>Projects possible discoveries and typed calls while a case is being authored.</summary>
    public sealed partial class CodeCaseBranchPlan
    {
        private readonly CodeCaseDocument document;
        private readonly KernelRuntime catalog;
        private readonly ContentTextCatalog caseText = new ContentTextCatalog();
        private readonly Dictionary<string, Datum> objects = new Dictionary<string, Datum>(StringComparer.Ordinal);
        private readonly Dictionary<string, CaseNode> nodes = new Dictionary<string, CaseNode>(StringComparer.Ordinal);
        private readonly ILookup<string, CaseNode> inputs, outputs;
        private readonly HashSet<string> initial = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> known = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> reached = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, BigInteger> uncreatedBranchCounts = new Dictionary<string, BigInteger>(StringComparer.Ordinal);

        private readonly HashSet<string> excludedActions;
        private readonly ILookup<(string, string), CaseCommand> boundCommands;

        public CodeCaseBranchPlan(CodeCaseDocument document, KernelRuntime catalog) : this(document, catalog, null) { }

        private CodeCaseBranchPlan(CodeCaseDocument document, KernelRuntime catalog, HashSet<string> excludedActions)
        {
            this.document = document;
            this.catalog = catalog;
            this.excludedActions = excludedActions;
            try { caseText.Install(document.translations); }
            catch (CommandException) { /* An unfinished translation table should not disable graph editing. */ }
            foreach (Entity shared in catalog.Entities.Values)
            {
                objects[shared.Id] = catalog.Reference(shared);
                if (catalog.IsPlayerVisible(shared)) initial.Add(shared.Id);
            }
            foreach (CaseObject item in document.objects.Where(item => !string.IsNullOrEmpty(item?.id)))
            {
                EntitySchema schema = catalog.Schemas.Find(item.schema);
                if (schema == null) continue;
                string fallback = string.IsNullOrWhiteSpace(item.label) ? item.id : item.label;
                Datum value = Datum.Ref(schema.Kind, item.id, Text(item.labelKey, fallback));
                value.schemaId = schema.Id;
                objects[item.id] = value;
                if (item.knownAtStart) initial.Add(item.id);
            }
            foreach (CaseNode node in document.nodes.Where(node => !string.IsNullOrEmpty(node?.id)))
                nodes.TryAdd(node.id, node);
            CaseLink[] links = CodeCaseConversationGraph.Links(document).Where(link => link?.from != null && link.to != null &&
                nodes.ContainsKey(link.from) && nodes.ContainsKey(link.to)).ToArray();
            inputs = links.ToLookup(link => link.to, link => nodes[link.from], StringComparer.Ordinal);
            outputs = links.ToLookup(link => link.from, link => nodes[link.to], StringComparer.Ordinal);
            boundCommands = nodes.Values.Where(n => n.kind == CaseNodeKind.Command && n.command != null)
                .SelectMany(n => n.CommandDirections()).Select(n => n.command).ToLookup(c => (c.targetId, c.templateKey));
            initialFields = InitialFieldKnowledge();
            initial.UnionWith(initialFields.Select(field => field.Id));
            known.UnionWith(initial);
            ProjectDiscoveries();
        }

        public static IEnumerable<Operation> Templates(EntitySchema schema) =>
            schema?.EffectiveOperations.Where(operation => !operation.Property && !operation.Variadic &&
                !(operation.Code == "play" && schema.Lineage().Any(parent => parent.Id == "Recording")) &&
                (operation.Code != "examine" || EvidenceLayout.Supports(schema)) &&
                operation.Parameters.All(parameter => CanBindObject(parameter)) && (schema.Kind != DataKind.Thread || !operation.DispatchToThread))
            ?? Enumerable.Empty<Operation>();

        public static bool CanTargetPart(Operation operation) => operation != null && operation.DispatchToThread &&
            operation.Code != "combine" && operation.Parameters.Length == 1 &&
            (operation.Parameters[0].Kind == DataKind.Item || operation.Parameters[0].SchemaId == "Item" || operation.Parameters[0].SchemaId == "Tool");

        public static Operation FindTemplate(EntitySchema schema, string key) => Templates(schema).FirstOrDefault(operation => operation.Key == key);

        private static bool CanBindObject(Parameter parameter) =>
            !DataTypes.IsArray(parameter.SchemaId) && DataTypes.DictionaryTypes(parameter.SchemaId) == null &&
            Datum.Ref(parameter.Kind == DataKind.Any ? DataKind.Entity : parameter.Kind, "", "").CanReferenceEntity;

        public IEnumerable<Datum> Objects => objects.Values.OrderBy(value => value.label, StringComparer.Ordinal).Select(value => value.Copy());
        public SchemaRegistry Schemas => catalog.Schemas;
        public Datum Object(string id) => id != null && objects.TryGetValue(id, out Datum value) ? value.Copy() : null;
        public EntitySchema Schema(string id) => id != null && objects.TryGetValue(id, out Datum value) ? catalog.Schemas.Find(value.schemaId) : null;
        public string SchemaName(string schemaId)
        {
            EntitySchema schema = Schemas.Find(schemaId);
            return schema == null ? schemaId : catalog.Text(schema.LabelKey,
                string.IsNullOrWhiteSpace(schema.Label) ? schema.NameFor(CommandLocale.Korean) : schema.Label);
        }
        public string Label(string id) => id != null && objects.TryGetValue(id, out Datum value) ? value.label : id;
        public string Text(string key, string fallback) => ObjectReferenceText.PlainText(
            caseText.Resolve(key, catalog.Text(key, fallback), catalog.DisplayLanguage));
        public Operation Template(CaseNode grant) => Template(grant.command);
        public Operation Template(CaseCommand command) => FindTemplate(Schema(command.targetId), command.templateKey);
        public string CommandCaption(CaseCommand command, string[] arguments, bool useIds = false)
        {
            string Name(string id) => useIds ? id : Label(id);
            Operation template = Template(command);
            if (template?.Code == "combine" && template.Parameters.Length == 1 && arguments?.Length == 1 &&
                Schema(command.targetId)?.Kind == DataKind.Item && Schema(arguments[0])?.Kind == DataKind.Item)
                return "조합(" + Name(command.targetId) + ", " + Name(arguments[0]) + ")";
            return Name(command.targetId) + "." + (template?.NameFor(CommandLocale.Korean) ?? command.code) + "(" +
                string.Join(", ", (arguments ?? Array.Empty<string>()).Select(Name)) + ")";
        }

        public IEnumerable<CaseNode> Children(CaseNode node) => outputs[node.id];
        public IEnumerable<CaseNode> Responses(CaseNode grant) => outputs[grant.id].Where(node => node.kind == CaseNodeKind.Response);
        public CaseNode Grant(CaseNode response) => inputs[response.id].FirstOrDefault(node => node.kind == CaseNodeKind.Command);

        public CaseNode ConversationFor(CaseNode dialogue)
        {
            string id = CodeCaseConversationGraph.OwnerId(document, dialogue);
            return !string.IsNullOrEmpty(id) && nodes.TryGetValue(id, out CaseNode owner) ? owner : null;
        }

        public string MailDateLabel(int day)
        {
            try { return day > 0 ? catalog.DateAt(day, 0).Value.ToString("yy.MM.dd (ddd)", System.Globalization.CultureInfo.GetCultureInfo("ko-KR")) : ""; }
            catch (ArgumentOutOfRangeException) { return ""; }
        }

        public IEnumerable<Datum> KnownAt(CaseNode source)
        {
            var result = new HashSet<string>(initial, StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<CaseNode>();
            pending.Push(source);
            while (pending.Count > 0)
            {
                CaseNode node = pending.Pop();
                if (!reached.Contains(node.id) || !visited.Add(node.id)) continue;
                if (node.kind == CaseNodeKind.Dialogue || node.kind == CaseNodeKind.Conversation)
                {
                    if (fieldsAfter == null) ProjectFieldKnowledge();
                    if (fieldsAfter.TryGetValue(node.id, out var delivered))
                        result.UnionWith(delivered.Where(field => field.Field == "name").Select(field => field.Id));
                    continue;
                }
                result.UnionWith(DiscoveriesFrom(node));
                if (node.kind == CaseNodeKind.Information) result.Add(node.informationId);
                if (node.kind == CaseNodeKind.Condition && node.condition?.kind == CaseCheckKind.Discovered && !node.condition.negate)
                    result.Add(node.condition.subject);
                if (node.kind == CaseNodeKind.Command && document.UsesActionFlow)
                {
                    result.Add(node.command.targetId);
                    result.UnionWith(node.command.argumentIds ?? Array.Empty<string>());
                }
                if (node.kind == CaseNodeKind.Response && !document.UsesActionFlow)
                    result.UnionWith(node.response?.argumentIds ?? Array.Empty<string>());
                if (node.kind == CaseNodeKind.Report)
                {
                    // A successfully submitted page proves the submitted answer
                    // was known; previous checkpoints are implicit prerequisites.
                    foreach (CaseReportAnswer answer in (node.reportPage?.questions ?? Array.Empty<CaseReportQuestion>())
                        .Where(question => question != null).SelectMany(question => question.slots ?? Array.Empty<CaseReportSlot>())
                        .Where(slot => slot != null).SelectMany(slot => slot.alternatives ?? Array.Empty<CaseReportAnswer>()).Where(answer => answer != null))
                        result.Add(answer.entityId);
                    foreach (CaseNode previous in CodeCaseReportGraph.OrderedNodes(document).Where(item => item.reportOrder < node.reportOrder))
                        pending.Push(previous);
                    if (document.EntryMail != null) pending.Push(document.EntryMail);
                }
                foreach (CaseNode parent in inputs[node.id]) pending.Push(parent);
            }
            return result.Where(id => id != null && objects.ContainsKey(id)).Select(Object).OrderBy(value => value.label, StringComparer.Ordinal);
        }

        public IEnumerable<string[]> Candidates(CaseNode grant, KernelRuntime state = null)
        {
            var options = CallOptions(grant, state);
            if (!options.HasValue) yield break;
            foreach (string[] arguments in Bindings(options.Value.Choices))
                if (!options.Value.Existing.Any(existing => existing != null && existing.SequenceEqual(arguments))) yield return arguments;
        }

        public IEnumerable<CaseCommand> UnlockedCommands(CaseNode source, KernelRuntime state = null) =>
            UnlockedCommands(new[] { source }, state);

        public IEnumerable<CaseCommand> UnlockedCommands(IReadOnlyList<CaseNode> sources, KernelRuntime state = null)
        {
            if (!CanUnlockCommands(sources)) yield break;
            string[][] discoveries = sources.Select(UnlockObjects).Where(ids => ids != null && ids.Length > 0).ToArray();
            foreach (var (target, template, choices, existing) in CommandOptions(sources, state))
            {
                foreach (string[] arguments in Bindings(choices))
                {
                    if (discoveries.Any(group => !group.Contains(target.id) && !group.Intersect(arguments).Any())) continue;
                    if (existing.Any(bound => bound.SequenceEqual(arguments))) continue;
                    yield return new CaseCommand { targetId = target.id, code = template.Code, templateKey = template.Key,
                        argumentIds = arguments, dispatchToThread = template.DispatchToThread, minutes = (float)template.Minutes };
                }
            }
        }

        public BigInteger? UncreatedBranchCount(CaseNode source)
        {
            if (document.EntryMail == null || source == null || string.IsNullOrEmpty(source.id)) return null;
            bool eligible = document.UsesActionFlow ? CanOfferCommands(source) :
                source.kind == CaseNodeKind.Command;
            if (!eligible) return null;
            if (uncreatedBranchCounts.TryGetValue(source.id, out BigInteger count)) return count;

            if (document.UsesActionFlow)
            {
                CaseNode[] sources = { source };
                if (CanUnlockCommands(sources))
                {
                    string[] ids = UnlockObjects(source);
                    var required = ids == null || ids.Length == 0 ? null : new HashSet<string>(ids, StringComparer.Ordinal);
                    foreach (var (target, _, choices, existing) in CommandOptions(sources, null))
                        count += CountMissingBindings(choices, existing, required != null && !required.Contains(target.id) ? required : null);
                }
            }
            else
            {
                var options = CallOptions(source, null);
                if (options.HasValue) count = CountMissingBindings(options.Value.Choices, options.Value.Existing, null);
            }
            uncreatedBranchCounts[source.id] = count;
            return count;
        }

        private (string[][] Choices, string[][] Existing)? CallOptions(CaseNode grant, KernelRuntime state)
        {
            Operation template = Template(grant);
            if (template == null || (state == null ? !reached.Contains(grant.id) :
                !state.IsPlayerVisible(state.Entity(grant.command.targetId)))) return null;
            string[][] bound = Responses(grant).Where(node => node.response != null).Select(node => node.response.argumentIds).ToArray();
            Datum[] available = (state == null ? known.Select(Object) : state.Discoveries.Select(record => Object(record.entityId)))
                .Where(value => value != null && value.CanReferenceEntity).OrderBy(value => value.label, StringComparer.Ordinal).ToArray();
            return (ArgumentChoices(template, available, grant.command.targetId), bound);
        }

        public bool CanOfferCommands(CaseNode source) => source != null && (source.kind == CaseNodeKind.Information ||
            source.kind == CaseNodeKind.Report || source.kind == CaseNodeKind.All || (UnlockObjects(source)?.Length ?? 0) > 0);

        private string[] UnlockObjects(CaseNode source)
        {
            if (source == null || source.kind == CaseNodeKind.All || source.kind == CaseNodeKind.Report) return null;
            IEnumerable<string> ids = source.kind == CaseNodeKind.Information ? InformationObjects(source) :
                source.kind == CaseNodeKind.Condition ? DiscoveriesFrom(source) : MentionedObjects(source);
            return ids.Where(id => id != null && objects.ContainsKey(id)).Distinct(StringComparer.Ordinal).ToArray();
        }

        private bool CanUnlockCommands(IReadOnlyList<CaseNode> sources) =>
            document.UsesActionFlow && sources.Count > 0 && sources.All(source => source != null && IsReachable(source) && CanOfferCommands(source));

        private IEnumerable<(Datum Target, Operation Template, string[][] Choices, string[][] Existing)> CommandOptions(
            IReadOnlyList<CaseNode> sources, KernelRuntime state)
        {
            Datum[] available = sources.SelectMany(KnownAt).GroupBy(value => value.id, StringComparer.Ordinal).Select(group => group.First())
                .Where(value => state == null || state.IsPlayerVisible(state.Entity(value.id))).ToArray();
            foreach (Datum target in available)
                foreach (Operation template in Templates(Schema(target.id)))
                {
                    if (template.Code == "examine" && !document.objects.Any(item => item.id == target.id &&
                        item.inspection?.faces?.Any(face => face?.parts?.Length > 0) == true)) continue;
                    string[][] existing = boundCommands[(target.id, template.Key)]
                        .Select(command => command.argumentIds ?? Array.Empty<string>()).ToArray();
                    string[][] choices = ArgumentChoices(template, available, target.id);
                    // Exclude a file paired with itself from both the menu and the missing branch count.
                    if (template.IsProgramRun && choices.Length == 2)
                        existing = existing.Concat(choices[0].Select(id => new[] { id, id })).ToArray();
                    if (target.kind == DataKind.Item && template.Code == "combine" && choices.Length == 1)
                    {
                        // A two-item recipe works in both orders. Count and offer it only once,
                        // even when the file already contains the other orientation.
                        var reverse = new HashSet<string>(nodes.Values.Where(node => node.kind == CaseNodeKind.Command &&
                            node.command?.templateKey == template.Key && node.command.argumentIds?.Length == 1 &&
                            node.command.argumentIds[0] == target.id).Select(node => node.command.targetId), StringComparer.Ordinal);
                        choices[0] = choices[0].Where(id => Schema(id)?.Kind != DataKind.Item ||
                            (string.CompareOrdinal(target.id, id) < 0 && !reverse.Contains(id))).ToArray();
                    }
                    yield return (target, template, choices, existing);
                }
        }

        private string[][] ArgumentChoices(Operation template, Datum[] available, string owner) =>
            template.Parameters.Select(parameter => available.Where(value =>
                (value.id != owner || template.Code != "ask" && template.Code != "compare" && template.Code != "combine" &&
                    template.Code != "open" && template.Code != "disassemble" && template.Code != "use") &&
                catalog.Schemas.Accepts(parameter.Kind, parameter.SchemaId, value, catalog.Entity)).Select(value => value.id).ToArray()).ToArray();

        private static BigInteger CountMissingBindings(string[][] choices, string[][] existing, HashSet<string> required)
        {
            // Count combinations directly, including multi-argument actions, without walking every possible invocation.
            BigInteger count = Product(choices.Select(options => options.Length));
            if (required != null) count -= Product(choices.Select(options => options.Count(id => !required.Contains(id))));
            var authored = new HashSet<string>(StringComparer.Ordinal);
            foreach (string[] arguments in existing)
            {
                if (arguments == null || arguments.Length != choices.Length ||
                    required != null && !arguments.Any(required.Contains) ||
                    !choices.Select((options, index) => options.Contains(arguments[index])).All(matches => matches)) continue;
                authored.Add(string.Join("\n", arguments));
            }
            return count - authored.Count;

            static BigInteger Product(IEnumerable<int> factors) => factors.Aggregate(BigInteger.One, (value, factor) => value * factor);
        }

        private static IEnumerable<string[]> Bindings(string[][] choices)
        {
            var combination = new string[choices.Length];
            return Combine(0);
            IEnumerable<string[]> Combine(int index)
            {
                if (index == choices.Length) { yield return combination.ToArray(); yield break; }
                foreach (string value in choices[index])
                {
                    combination[index] = value;
                    foreach (string[] next in Combine(index + 1)) yield return next;
                }
            }
        }

        public bool IsReachable(CaseNode node) => reached.Contains(node.id);

        private void ProjectDiscoveries() => ProjectDiscoveries(reached, known, null);

        // Use the same discovery projection for the full editor graph and for
        // each mutually exclusive starting-mail choice in the report verifier.
        private void ProjectDiscoveries(HashSet<string> reachable, HashSet<string> discovered, string mailChoice,
            IReadOnlyDictionary<string, string> dialoguePath = null, bool includeUnsubmittedReports = true)
        {
            bool changed;
            do
            {
                changed = false;
                foreach (CaseNode node in nodes.Values)
                {
                    if (!includeUnsubmittedReports && node.kind == CaseNodeKind.Report) continue;
                    if (mailChoice != null && node.kind == CaseNodeKind.MailChoice && node.id != mailChoice) continue;
                    if (dialoguePath != null && node.kind == CaseNodeKind.Dialogue && !dialoguePath.ContainsKey(node.id)) continue;
                    if (reachable.Contains(node.id) || !CanReach(node, reachable, discovered)) continue;
                    reachable.Add(node.id);
                    changed = true;
                    discovered.UnionWith(DiscoveriesFrom(node, dialoguePath).Where(id => id != null && objects.ContainsKey(id)));
                }
            } while (changed);
        }

        private bool CanReach(CaseNode node, HashSet<string> reachable, HashSet<string> discovered)
        {
            if (excludedActions?.Contains(node.id) == true) return false;
            IEnumerable<CaseNode> parents = inputs[node.id];
            bool all = parents.Any() && parents.All(parent => reachable.Contains(parent.id));
            switch (node.kind)
            {
                case CaseNodeKind.Mail: return node == document.EntryMail;
                case CaseNodeKind.Information:
                    return discovered.Contains(node.informationId) && (!document.UsesActionFlow || parents.Any(parent => reachable.Contains(parent.id)));
                case CaseNodeKind.Condition:
                    if (node.condition?.kind == CaseCheckKind.Flag && !node.condition.negate && node.condition.subject != null)
                    {
                        string prefix = CodeCaseCompiler.ReportFlag(document.id, "");
                        if (node.condition.subject.StartsWith(prefix, StringComparison.Ordinal))
                            return reachable.Contains(node.condition.subject.Substring(prefix.Length));
                    }
                    if (node.condition?.kind == CaseCheckKind.ReportPageSubmitted && node.condition.subject == document.id)
                    {
                        CaseNode checkpoint = CodeCaseReportGraph.OrderedNodes(document).FirstOrDefault(item => item.reportPage?.id == node.condition.field);
                        return checkpoint != null && (node.condition.negate != reachable.Contains(checkpoint.id));
                    }
                    return node.condition != null && (node.condition.negate || node.condition.kind != CaseCheckKind.Discovered ||
                        discovered.Contains(node.condition.subject));
                case CaseNodeKind.Dialogue:
                case CaseNodeKind.Any: return parents.Any(parent => reachable.Contains(parent.id));
                case CaseNodeKind.Report:
                    return document.EntryMail != null && reachable.Contains(document.EntryMail.id) &&
                        parents.All(parent => reachable.Contains(parent.id)) &&
                        CodeCaseReportGraph.OrderedNodes(document).Where(previous => previous.reportOrder < node.reportOrder)
                            .All(previous => reachable.Contains(previous.id));
                case CaseNodeKind.Command:
                    return all && node.command != null && discovered.Contains(node.command.targetId) && Template(node) is Operation template &&
                        (!document.UsesActionFlow || BindingKnown(template, node.command.argumentIds, discovered));
                case CaseNodeKind.Response:
                    CaseNode grant = Grant(node);
                    return all && grant != null && node.response != null &&
                        (document.UsesActionFlow || BindingKnown(Template(grant), node.response.argumentIds, discovered));
                default: return all;
            }
        }

        private bool BindingKnown(Operation template, string[] ids, HashSet<string> discovered) =>
            template != null && ids != null && template.Parameters.Length == ids.Length &&
            template.Parameters.Select((parameter, i) => discovered.Contains(ids[i]) && objects.TryGetValue(ids[i], out Datum value) &&
                catalog.Schemas.Accepts(parameter.Kind, parameter.SchemaId, value, catalog.Entity)).All(match => match);

        // A recorded clue or an item handed over in consultation can establish an
        // identity before this graph opens. This grants no unobserved fields.
        private static bool ConfirmsIdentity(CaseCheckKind kind) =>
            kind == CaseCheckKind.Evidence || kind == CaseCheckKind.AtHeadquarters || kind == CaseCheckKind.CarriedByThread;

        private IEnumerable<string> DiscoveriesFrom(CaseNode node, IReadOnlyDictionary<string, string> dialoguePath = null)
        {
            if (node.kind == CaseNodeKind.Condition && node.condition != null && !node.condition.negate &&
                ConfirmsIdentity(node.condition.kind))
                yield return node.condition.subject;
            if (node.kind != CaseNodeKind.Mail && node.kind != CaseNodeKind.Response &&
                node.kind != CaseNodeKind.MailChoice && node.kind != CaseNodeKind.Dialogue && node.kind != CaseNodeKind.Conversation &&
                node.kind != CaseNodeKind.Report) yield break;
            foreach (string id in MentionedObjects(node)) yield return id;
            if (node.kind == CaseNodeKind.Dialogue)
            {
                TerminalConversationStep step = CodeCaseConversationGraph.Step(node);
                foreach (TerminalAnswer answer in step.answers ?? Array.Empty<TerminalAnswer>())
                    if (answer != null && (dialoguePath == null || dialoguePath.TryGetValue(node.id, out string selected) && selected == answer.key))
                        foreach (string id in AnswerMentions(answer)) yield return id;
                foreach (string id in step.discoveries ?? Array.Empty<string>()) yield return id;
                foreach (ObservationDefinition report in step.reports ?? Array.Empty<ObservationDefinition>())
                    if (report != null) { yield return report.subjectId; foreach (string id in ReferenceIds(report.useCurrentField ? InformationValue(report.subjectId, report.field) : report.value)) yield return id; }
            }
            foreach (CaseNode output in outputs[node.id].Where(output => output.kind == CaseNodeKind.Information))
                foreach (string id in InformationObjects(output))
                    yield return id;
            if (node.kind != CaseNodeKind.Response || node.response == null) yield break;
            foreach (string id in node.response.discoveries ?? Array.Empty<string>()) yield return id;
            foreach (ObservationDefinition report in node.response.reports ?? Array.Empty<ObservationDefinition>())
            {
                if (report == null) continue;
                string subject = string.IsNullOrEmpty(report.subjectId) ? Grant(node)?.command.targetId : report.subjectId;
                yield return subject;
                foreach (string id in ReferenceIds(report.useCurrentField ? InformationValue(subject, report.field) : report.value))
                    yield return id;
            }
        }
        private ObjectReferenceText NarrativeReferences(string key, string fallback) =>
            ObjectReferenceText.Parse(caseText.Resolve(key, catalog.Texts.Resolve(key, fallback, catalog.DisplayLanguage), catalog.DisplayLanguage));
        private IEnumerable<string> Mentions(string key, string fallback) => NarrativeReferences(key, fallback).Spans.Select(span => span.Id);

        public IEnumerable<string> MentionedObjects(CaseNode node)
        {
            if (node == null) yield break;
            if (node.kind == CaseNodeKind.Conversation)
                foreach (var field in ConversationCompletionFields(node))
                    if (field.Field == "name") yield return field.Id;
            if (node.kind == CaseNodeKind.Mail)
                foreach (string id in Mentions("", node.mail?.body)) yield return id;
            else if (node.kind == CaseNodeKind.Response && node.response?.result?.kind == DataKind.Text)
                foreach (string id in Mentions(node.response.result.textKey, node.response.result.text)) yield return id;
            else if (node.kind == CaseNodeKind.Dialogue)
            {
                TerminalConversationStep step = CodeCaseConversationGraph.Step(node);
                foreach (TerminalDialogueLine line in step.lines ?? Array.Empty<TerminalDialogueLine>())
                    if (line != null)
                        foreach (string id in Mentions(line.textKey, line.text).Concat(Mentions(line.speakerKey, line.speaker))) yield return id;
                // A shared step may finish through any selected answer. Only
                // identities present in every possible reply are guaranteed here.
                var replies = (step.answers ?? Array.Empty<TerminalAnswer>()).Where(answer => answer != null)
                    .Select(answer => new HashSet<string>(AnswerMentions(answer), StringComparer.Ordinal)).ToArray();
                if (replies.Length > 0)
                {
                    var common = replies[0];
                    foreach (var reply in replies.Skip(1)) common.IntersectWith(reply);
                    foreach (string id in common) yield return id;
                }
            }
        }
        private IEnumerable<string> AnswerMentions(TerminalAnswer answer) =>
            (answer?.reply ?? Array.Empty<TerminalDialogueLine>()).Where(line => line != null)
                .SelectMany(line => Mentions(line.textKey, line.text).Concat(Mentions(line.speakerKey, line.speaker)));
    }
}
