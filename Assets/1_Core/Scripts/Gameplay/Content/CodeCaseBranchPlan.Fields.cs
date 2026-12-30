using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    public sealed partial class CodeCaseBranchPlan
    {
        private readonly HashSet<(string Id, string Field)> initialFields;
        private Dictionary<string, HashSet<(string Id, string Field)>> fieldsBefore, fieldsAfter;
        private readonly Dictionary<string, HashSet<(string Id, string Field)>> conversationCompletionFields =
            new Dictionary<string, HashSet<(string Id, string Field)>>(StringComparer.Ordinal);

        public IEnumerable<VariableDefinition> InformationFields(string id) =>
            (catalog.Entity(id)?.Variables ?? Schema(id)?.EffectiveVariables ?? Enumerable.Empty<VariableDefinition>())
            .Where(field => field.Code != "id" && field.Access?.PlayerAccess != PlayerAccess.Internal);

        public IEnumerable<VariableDefinition> SelectedInformationFields(CaseNode node) =>
            InformationFields(node.informationId).Where(field => field.Code != "name" &&
                (node.informationFields ?? Array.Empty<string>()).Any(field.Matches));

        public Datum InformationValue(string id, string code)
        {
            VariableDefinition field = InformationFields(id).FirstOrDefault(candidate => candidate.Matches(code));
            if (field == null) return Datum.Empty;
            if (field.Code == "name") return Datum.Text(Label(id) ?? "");
            try
            {
                CaseObject item = document.objects.LastOrDefault(candidate => candidate?.id == id);
                Datum value;
                if (item != null)
                {
                    CaseField binding = (item.fields ?? Array.Empty<CaseField>()).LastOrDefault(entry => entry != null && field.Matches(entry.code));
                    value = binding?.value ?? field.DefaultValue ?? Datum.Empty;
                }
                else value = catalog.Entity(id)?.GetValue(field.Code) ?? field.DefaultValue ?? Datum.Empty;
                if (value.kind == DataKind.Array || value.kind == DataKind.Dictionary)
                {
                    if (value.collection?.nodes == null) return Datum.Empty;
                    value.collection.Validate();
                }
                return value.Copy();
            }
            catch (CommandException) { return Datum.Empty; }
        }

        public IReadOnlyCollection<string> RevealedBefore(CaseNode node, string id)
        {
            if (fieldsBefore == null) ProjectFieldKnowledge();
            if (!fieldsBefore.TryGetValue(node.id ?? "", out var fields)) fields = initialFields;
            return InformationFields(id).Where(field => fields.Contains((id, field.Code))).Select(field => field.Code).ToArray();
        }

        private IEnumerable<string> InformationObjects(CaseNode node)
        {
            yield return node.informationId;
            foreach (VariableDefinition field in SelectedInformationFields(node))
                foreach (string id in ReferenceIds(InformationValue(node.informationId, field.Code)))
                    yield return id;
        }

        private static IEnumerable<string> ReferenceIds(Datum value)
        {
            if (value == null) return Enumerable.Empty<string>();
            if (value.kind == DataKind.Array || value.kind == DataKind.Dictionary)
            {
                try { return value.Elements.SelectMany(ReferenceIds); }
                catch (CommandException) { return Enumerable.Empty<string>(); }
            }
            return value.CanReferenceEntity && !string.IsNullOrEmpty(value.id) ? new[] { value.id } : Enumerable.Empty<string>();
        }

        private void AddIdentity(HashSet<(string Id, string Field)> fields, string id)
        {
            if (string.IsNullOrEmpty(id) || !objects.ContainsKey(id)) return;
            fields.Add((id, "id"));
            fields.Add((id, "name"));
        }

        private void AddField(HashSet<(string Id, string Field)> fields, string id, string code, Datum value)
        {
            AddIdentity(fields, id);
            if (!string.IsNullOrEmpty(id) && objects.ContainsKey(id) && !string.IsNullOrEmpty(code))
                fields.Add((id, code));
            foreach (string related in ReferenceIds(value)) AddIdentity(fields, related);
        }

        private void AddReport(HashSet<(string Id, string Field)> fields, ObservationDefinition report, string owner = "")
        {
            if (report == null) return;
            string subject = string.IsNullOrEmpty(report.subjectId) ? owner : report.subjectId;
            AddField(fields, subject, report.field, report.useCurrentField ? InformationValue(subject, report.field) : report.value);
        }

        private HashSet<(string Id, string Field)> InitialFieldKnowledge()
        {
            var fields = new HashSet<(string Id, string Field)>();
            foreach (string id in initial) AddIdentity(fields, id);
            foreach (ObservationRecord report in catalog.Observations)
                AddField(fields, report.subjectId, report.field, report.value);
            foreach (CaseObject item in document.objects.Where(item => item?.knownAtStart == true))
                foreach (VariableDefinition field in InformationFields(item.id).Where(field => field.Code != "name" &&
                    field.Access?.Denial(catalog, target: catalog.Entity(item.id)) == null))
                    AddField(fields, item.id, field.Code, InformationValue(item.id, field.Code));
            foreach (ObservationDefinition report in document.initialObservations ?? Array.Empty<ObservationDefinition>())
                AddReport(fields, report);
            return fields;
        }

        private HashSet<(string Id, string Field)> DeliveredFields(CaseNode node)
        {
            var fields = new HashSet<(string Id, string Field)>();
            if (node.kind == CaseNodeKind.Information) AddInformation(node);
            else if (node.kind == CaseNodeKind.Mail || node.kind == CaseNodeKind.MailChoice ||
                node.kind == CaseNodeKind.Dialogue || node.kind == CaseNodeKind.Response || node.kind == CaseNodeKind.Conversation || node.kind == CaseNodeKind.Report)
                foreach (CaseNode child in outputs[node.id].Where(child => child.kind == CaseNodeKind.Information))
                    AddInformation(child);

            if (node.kind == CaseNodeKind.Conversation) fields.UnionWith(ConversationCompletionFields(node));
            foreach (string id in MentionedObjects(node)) AddIdentity(fields, id);
            if (node.kind == CaseNodeKind.Dialogue)
            {
                TerminalConversationStep step = CodeCaseConversationGraph.Step(node);
                foreach (string id in step.discoveries ?? Array.Empty<string>()) AddIdentity(fields, id);
                foreach (ObservationDefinition report in step.reports ?? Array.Empty<ObservationDefinition>()) AddReport(fields, report);
            }
            if (node.kind == CaseNodeKind.Response && node.response != null)
            {
                foreach (string id in node.response.discoveries ?? Array.Empty<string>()) AddIdentity(fields, id);
                string owner = Grant(node)?.command.targetId;
                foreach (ObservationDefinition report in node.response.reports ?? Array.Empty<ObservationDefinition>())
                    AddReport(fields, report, owner);
            }
            if (node.kind == CaseNodeKind.Condition && node.condition != null && !node.condition.negate)
            {
                if (node.condition.kind == CaseCheckKind.Discovered || node.condition.kind == CaseCheckKind.AtHeadquarters ||
                    node.condition.kind == CaseCheckKind.CarriedByThread) AddIdentity(fields, node.condition.subject);
                if (node.condition.kind == CaseCheckKind.Observation)
                    AddField(fields, node.condition.subject, node.condition.field, node.condition.expected);
            }
            if (node.kind == CaseNodeKind.Command && node.command != null)
            {
                AddIdentity(fields, node.command.targetId);
                foreach (string id in node.command.argumentIds ?? Array.Empty<string>()) AddIdentity(fields, id);
            }
            return fields;

            void AddInformation(CaseNode info)
            {
                AddIdentity(fields, info.informationId);
                foreach (VariableDefinition field in SelectedInformationFields(info))
                    AddField(fields, info.informationId, field.Code, InformationValue(info.informationId, field.Code));
            }
        }

        private void ProjectFieldKnowledge()
        {
            var beforeFields = nodes.Keys.ToDictionary(id => id, id => new HashSet<(string Id, string Field)>(initialFields), StringComparer.Ordinal);
            var afterFields = nodes.Keys.ToDictionary(id => id, id => new HashSet<(string Id, string Field)>(initialFields), StringComparer.Ordinal);
            var deliveries = nodes.Values.ToDictionary(node => node.id, DeliveredFields, StringComparer.Ordinal);
            CaseNode mail = document.EntryMail;
            bool changed;
            do
            {
                changed = false;
                foreach (CaseNode node in nodes.Values)
                {
                    var before = beforeFields[node.id];
                    var after = afterFields[node.id];
                    int previousBefore = before.Count, previousAfter = after.Count;
                    IEnumerable<CaseNode> parents = inputs[node.id];
                    if (node.kind == CaseNodeKind.Report)
                        parents = parents.Concat(CodeCaseReportGraph.OrderedNodes(document).Where(previous => previous.reportOrder < node.reportOrder));
                    bool information = node.kind == CaseNodeKind.Information;
                    bool alternatives = information || node.kind == CaseNodeKind.Any || node.kind == CaseNodeKind.Dialogue;
                    // An information node delivers with its producer, so its own delivery is not prior knowledge.
                    MergeFields(before, parents.Select(parent => information ? beforeFields[parent.id] :
                        node.kind == CaseNodeKind.Dialogue && parent.kind == CaseNodeKind.Conversation ? beforeFields[parent.id] :
                        FieldsAlongRoute(parent, node, afterFields[parent.id])), alternatives);
                    if (mail != null && (node.kind == CaseNodeKind.Command || node.kind == CaseNodeKind.Outcome ||
                        document.UsesActionFlow && node.kind == CaseNodeKind.Response))
                        before.UnionWith(afterFields[mail.id]);
                    after.UnionWith(before);
                    if (information) MergeFields(after, parents.Select(parent => afterFields[parent.id]), alternatives: true);
                    after.UnionWith(deliveries[node.id]);
                    changed |= before.Count != previousBefore || after.Count != previousAfter;
                }
            } while (changed);
            fieldsBefore = beforeFields;
            fieldsAfter = afterFields;
        }

        private HashSet<(string Id, string Field)> ConversationCompletionFields(CaseNode root)
        {
            if (conversationCompletionFields.TryGetValue(root.id, out var cached)) return cached;
            var empty = new HashSet<(string Id, string Field)>();
            // Drafts with unconnected steps should remain editable.
            conversationCompletionFields[root.id] = empty;
            TerminalConversationDefinition definition;
            try { definition = CodeCaseConversationGraph.BuildDefinition(document, root); }
            catch (CommandException) { return empty; }
            var memo = new Dictionary<string, HashSet<(string Id, string Field)>>(StringComparer.Ordinal);
            HashSet<(string Id, string Field)> Visit(TerminalConversationStep step)
            {
                if (step == null) return new HashSet<(string Id, string Field)>();
                if (memo.TryGetValue(step.id, out var known)) return new HashSet<(string Id, string Field)>(known);
                var delivered = DeliveredFields(nodes[step.id]);
                var paths = new List<HashSet<(string Id, string Field)>>();
                if (step.answers.Length == 0) paths.Add(Visit(definition.NextStep(step)));
                else
                    foreach (TerminalAnswer answer in step.answers)
                    {
                        var path = Visit(definition.NextStep(step, answer.key));
                        foreach (string id in AnswerMentions(answer)) AddIdentity(path, id);
                        paths.Add(path);
                    }
                MergeFields(delivered, paths, alternatives: true);
                memo[step.id] = delivered;
                return new HashSet<(string Id, string Field)>(delivered);
            }
            return conversationCompletionFields[root.id] = Visit(definition.EntryStep);
        }

        private HashSet<(string Id, string Field)> FieldsAlongRoute(CaseNode source, CaseNode destination,
            HashSet<(string Id, string Field)> prior)
        {
            if (source.kind != CaseNodeKind.Dialogue || destination.kind != CaseNodeKind.Dialogue) return prior;
            TerminalAnswer[] answers = CodeCaseConversationGraph.Step(source).answers ?? Array.Empty<TerminalAnswer>();
            if (answers.Length == 0) return prior;
            bool isDefault = document.links.Any(link => link?.from == source.id && link.to == destination.id);
            var alternatives = answers.Where(answer => answer != null && !answer.endConversation &&
                (answer.nextStepId == destination.id || string.IsNullOrEmpty(answer.nextStepId) && isDefault))
                .Select(answer =>
                {
                    var fields = new HashSet<(string Id, string Field)>();
                    foreach (string id in AnswerMentions(answer)) AddIdentity(fields, id);
                    return fields;
                }).ToArray();
            if (alternatives.Length == 0) return prior;
            var result = new HashSet<(string Id, string Field)>(prior);
            MergeFields(result, alternatives, alternatives: true);
            return result;
        }

        private static void MergeFields(HashSet<(string Id, string Field)> target,
            IEnumerable<HashSet<(string Id, string Field)>> paths, bool alternatives)
        {
            if (!alternatives)
            {
                foreach (var path in paths) target.UnionWith(path);
                return;
            }
            using var iterator = paths.GetEnumerator();
            if (!iterator.MoveNext()) return;
            var common = new HashSet<(string Id, string Field)>(iterator.Current);
            while (iterator.MoveNext()) common.IntersectWith(iterator.Current);
            target.UnionWith(common);
        }
    }
}
