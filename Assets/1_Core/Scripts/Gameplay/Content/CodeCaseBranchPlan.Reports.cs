using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    public sealed class CaseReportSource
    {
        public string nodeId, label;
    }

    public sealed partial class CodeCaseBranchPlan
    {
        private sealed class ReportDelivery
        {
            public CaseReportSource source;
            public Datum value;
        }

        private List<Dictionary<(string Id, string Field), List<ReportDelivery>>> reportRoutes;
        private readonly Dictionary<string, List<Dictionary<(string Id, string Field), List<ReportDelivery>>>> checkpointRoutes =
            new Dictionary<string, List<Dictionary<(string Id, string Field), List<ReportDelivery>>>>(StringComparer.Ordinal);
        private bool truncatedDialoguePaths;

        /// <summary>Potential providers in reachable authored investigation routes. World
        /// data alone is not a provider. Submission checks actual player observations.</summary>
        public CaseReportSource[] ReportSources(string id, CaseReportField requirement = null) => ReportSources(null, id, requirement);

        public CaseReportSource[] ReportSources(CaseNode checkpoint, string id, CaseReportField requirement = null)
        {
            return Routes(checkpoint).SelectMany(route => Sources(route, id, requirement))
                .GroupBy(source => source.nodeId ?? "", StringComparer.Ordinal).Select(group => group.First()).ToArray();
        }

        private IEnumerable<CaseReportSource> Sources(Dictionary<(string Id, string Field), List<ReportDelivery>> route,
            string id, CaseReportField requirement)
        {
            if (string.IsNullOrEmpty(id) || !objects.ContainsKey(id)) return Array.Empty<CaseReportSource>();
            string code = requirement == null ? "name" : InformationFields(id).FirstOrDefault(field => field.Matches(requirement.code))?.Code;
            if (code == null || !route.TryGetValue((id, code), out List<ReportDelivery> deliveries))
                return Array.Empty<CaseReportSource>();
            return deliveries.Where(delivery => requirement == null || Matches(requirement, delivery.value)).Select(delivery => delivery.source);
        }

        public bool ReportAnswerCovered(CaseReportAnswer answer) => ReportAnswerCovered(null, answer);

        public bool ReportAnswerCovered(CaseNode checkpoint, CaseReportAnswer answer) =>
            Routes(checkpoint).Any(route => AnswerCoveredIn(route, answer));

        private IEnumerable<Dictionary<(string Id, string Field), List<ReportDelivery>>> Routes(CaseNode checkpoint)
        {
            EnsureReportRoutes();
            if (checkpoint == null) return reportRoutes;
            return checkpointRoutes.TryGetValue(checkpoint.id, out var routes) ? routes :
                Enumerable.Empty<Dictionary<(string Id, string Field), List<ReportDelivery>>>();
        }

        private bool PageCoveredIn(Dictionary<(string Id, string Field), List<ReportDelivery>> route, CaseReportPage page) =>
            page?.questions != null && page.questions.Length > 0 &&
            page.questions.All(question => question?.slots != null && question.slots.Length > 0 &&
                question.slots.All(slot => slot != null && (slot.alternatives ?? Array.Empty<CaseReportAnswer>()).Any(answer => AnswerCoveredIn(route, answer))));

        private bool AnswerCoveredIn(Dictionary<(string Id, string Field), List<ReportDelivery>> route, CaseReportAnswer answer) =>
            answer != null && Sources(route, answer.entityId, null).Any() &&
                (answer.fields ?? Array.Empty<CaseReportField>()).All(field => field != null && Sources(route, answer.entityId, field).Any());

        private void EnsureReportRoutes()
        {
            if (reportRoutes != null) return;
            reportRoutes = new List<Dictionary<(string Id, string Field), List<ReportDelivery>>>();
            CaseNode mail = document.EntryMail;
            string[] choices = mail == null ? Array.Empty<string>() : outputs[mail.id]
                .Where(node => node.kind == CaseNodeKind.MailChoice).Select(node => node.id).ToArray();
            string start = document.report?.startNodeId;
            CaseNode[] checkpoints = CodeCaseReportGraph.OrderedNodes(document);
            foreach (CaseNode checkpoint in checkpoints)
                checkpointRoutes[checkpoint.id] = new List<Dictionary<(string Id, string Field), List<ReportDelivery>>>();
            foreach (string choice in choices.Length == 0 ? new string[] { null } : choices)
                foreach (IReadOnlyDictionary<string, string> path in ReportDialoguePaths(choice))
                {
                    var route = new HashSet<string>(StringComparer.Ordinal);
                    var discovered = new HashSet<string>(initial, StringComparer.Ordinal);
                    if (checkpoints.Length == 0)
                    {
                        ProjectDiscoveries(route, discovered, choice, path);
                        if (!string.IsNullOrEmpty(start) && !route.Contains(start)) continue;
                        reportRoutes.Add(ProjectReportDeliveries(route, path));
                        continue;
                    }
                    // Explore each stage using only prior approved pages. A clue
                    // delivered by this page (or a later page) cannot justify
                    // its own submission, even if it is reachable in the full graph.
                    foreach (CaseNode checkpoint in checkpoints)
                    {
                        ProjectDiscoveries(route, discovered, choice, path, includeUnsubmittedReports: false);
                        if ((!string.IsNullOrEmpty(start) && !route.Contains(start)) || !CanReach(checkpoint, route, discovered)) break;
                        var deliveries = ProjectReportDeliveries(route, path);
                        checkpointRoutes[checkpoint.id].Add(deliveries);
                        reportRoutes.Add(deliveries);
                        if (!PageCoveredIn(deliveries, checkpoint.reportPage)) break;
                        route.Add(checkpoint.id);
                        discovered.UnionWith(DiscoveriesFrom(checkpoint, path).Where(id => id != null && objects.ContainsKey(id)));
                    }
                }
        }

        private IEnumerable<IReadOnlyDictionary<string, string>> ReportDialoguePaths(string mailChoice)
        {
            CaseNode root = mailChoice == null ? null : outputs[mailChoice].FirstOrDefault(node => node.kind == CaseNodeKind.Conversation);
            TerminalConversationDefinition definition = null;
            if (root != null)
                try { definition = CodeCaseConversationGraph.BuildDefinition(document, root); }
                catch (CommandException) { /* Unfinished graphs can still be inspected. */ }
            if (definition == null) { yield return null; yield break; }
            const int limit = 256;
            int count = 0;
            var path = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var result in Visit(definition.EntryStep))
            {
                if (count++ >= limit) { truncatedDialoguePaths = true; yield break; }
                yield return result;
            }

            IEnumerable<IReadOnlyDictionary<string, string>> Visit(TerminalConversationStep step)
            {
                if (step == null) { yield return new Dictionary<string, string>(path, StringComparer.Ordinal); yield break; }
                string[] keys = step.answers.Length == 0 ? new[] { "" } : step.answers.Select(answer => answer.key).ToArray();
                foreach (string key in keys)
                {
                    path[step.id] = key;
                    foreach (var next in Visit(definition.NextStep(step, key))) yield return next;
                    path.Remove(step.id);
                }
            }
        }

        public IReadOnlyList<string> ReportWarnings()
        {
            var warnings = new List<string>();
            if (!document.HasReport) return warnings;
            EnsureReportRoutes();
            CaseNode[] checkpoints = CodeCaseReportGraph.OrderedNodes(document);
            if (checkpoints.Length > 0) return CheckpointWarnings(checkpoints);
            if (document.EntryMail == null) warnings.Add("보고서 · 시작 메일이 필요합니다.");
            if (reportRoutes.Count == 0) warnings.Add("보고서 · 조사 착수 지점에 도달할 수 없습니다.");
            if (truncatedDialoguePaths) warnings.Add("보고서 · 대화 분기가 많아 처음 256개 경로만 검사했습니다.");
            var slots = new List<CaseReportSlot>();
            foreach (CaseReportPage page in document.report.pages)
            {
                if (page?.questions == null || page.questions.Length == 0)
                {
                    warnings.Add("보고서 · 질문이 없는 페이지가 있습니다.");
                    continue;
                }
                foreach (CaseReportQuestion question in page.questions)
                {
                    if (question?.slots == null || question.slots.Length == 0)
                    {
                        warnings.Add("보고서 · 제출칸이 없는 질문이 있습니다.");
                        continue;
                    }
                    foreach (CaseReportSlot slot in question.slots)
                    {
                        if (slot == null) continue;
                        slots.Add(slot);
                        if (!(slot.alternatives ?? Array.Empty<CaseReportAnswer>()).Any(ReportAnswerCovered))
                            warnings.Add("보고서 · " + Text(question.promptKey, question.prompt) +
                                (string.IsNullOrEmpty(slot.label) ? "" : " / " + Text(slot.labelKey, slot.label)) +
                                " · 인정할 자료와 필수 속성을 모두 제공하는 경로가 없습니다.");
                    }
                }
            }
            if (warnings.Count == 0 && !reportRoutes.Any(route => slots.All(slot =>
                (slot.alternatives ?? Array.Empty<CaseReportAnswer>()).Any(answer => AnswerCoveredIn(route, answer)))))
                warnings.Add("보고서 · 서로 다른 메일 선택지 또는 대화 분기에서만 확보되는 자료가 섞여 한 조사 경로에서 모든 제출칸을 채울 수 없습니다.");
            return warnings;
        }

        private IReadOnlyList<string> CheckpointWarnings(CaseNode[] checkpoints)
        {
            var warnings = new List<string>();
            if (document.EntryMail == null) warnings.Add("답안 노드 · 시작 메일이 필요합니다.");
            if (truncatedDialoguePaths) warnings.Add("답안 노드 · 대화 분기가 많아 처음 256개 경로만 검사했습니다.");
            foreach (CaseNode checkpoint in checkpoints)
            {
                string label = "답안 " + checkpoint.reportOrder + " · " + checkpoint.DisplayName;
                var routes = Routes(checkpoint).ToArray();
                if (routes.Any(route => PageCoveredIn(route, checkpoint.reportPage))) continue;
                warnings.AddRange(Blockers(checkpoint, routes.Length > 0).Select(blocker => label + " · " + blocker));
            }
            return warnings;
        }

        private IEnumerable<string> Blockers(CaseNode checkpoint, bool reachable)
        {
            if (!reachable)
            {
                yield return "이전 답안 또는 연결된 조건을 충족하는 경로가 없습니다.";
                yield break;
            }
            CaseReportQuestion[] questions = checkpoint.reportPage?.questions ?? Array.Empty<CaseReportQuestion>();
            if (questions.Length == 0 || questions.Any(question => question?.slots == null || question.slots.Length == 0))
            {
                yield return "질문과 제출칸을 지정하세요.";
                yield break;
            }
            var missing = questions.SelectMany(question => question.slots.Select(slot => (Question: question, Slot: slot)))
                .Where(item => item.Slot == null || !(item.Slot.alternatives ?? Array.Empty<CaseReportAnswer>()).Any(answer => ReportAnswerCovered(checkpoint, answer))).ToArray();
            if (missing.Length == 0)
                yield return "한 조사 경로에서 모든 제출칸을 채울 수 없습니다.";
            else
                foreach (var item in missing)
                    yield return Text(item.Question.promptKey, item.Question.prompt) +
                        (string.IsNullOrEmpty(item.Slot?.label) ? "" : " / " + Text(item.Slot.labelKey, item.Slot.label)) +
                        " · 이 답안 제출 전에 자료와 필수 속성을 제공하는 경로가 없습니다.";
        }

        private static bool Matches(CaseReportField requirement, Datum value)
        {
            try { return requirement.Accepts(value); }
            catch (CommandException) { return false; }
        }

        private Dictionary<(string Id, string Field), List<ReportDelivery>> ProjectReportDeliveries(HashSet<string> reachable, IReadOnlyDictionary<string, string> dialoguePath)
        {
            var reportDeliveries = new Dictionary<(string Id, string Field), List<ReportDelivery>>();
            var initialSource = new CaseReportSource { label = "초기 정보" };
            CaseNode[] responses = nodes.Values.Where(node => node.kind == CaseNodeKind.Response && node.response != null && reachable.Contains(node.id)).ToArray();
            // A field read can sample its initial value or a value set by a reachable
            // response. This is a possibility projection, not a simulation of event order.
            var writes = new Dictionary<(string Id, string Field), List<Datum>>();
            foreach (CaseNode response in responses)
            {
                CaseNode command = Grant(response);
                if (command == null) continue;
                string[] arguments = (document.UsesActionFlow ? command.command.argumentIds : response.response.argumentIds) ?? Array.Empty<string>();
                foreach (OperationFieldWrite write in response.response.writes ?? Array.Empty<OperationFieldWrite>())
                {
                    if (write == null) continue;
                    string subject = write.TargetArgumentIndex >= 0 ? At(arguments, write.TargetArgumentIndex) :
                        string.IsNullOrEmpty(write.TargetEntityId) ? command.command.targetId : write.TargetEntityId;
                    VariableDefinition field = InformationFields(subject).FirstOrDefault(item => item.Matches(write.Field));
                    Datum value = write.ArgumentIndex >= 0 ? Object(At(arguments, write.ArgumentIndex)) : write.Value;
                    if (field == null || value == null) continue;
                    var key = (subject, field.Code);
                    if (!writes.TryGetValue(key, out List<Datum> values)) writes[key] = values = new List<Datum>();
                    values.Add(value);
                    // A changed field is also observed by an executing operation.
                    AddField(Source(response), subject, field.Code, value);
                }
            }

            foreach (string id in initial) AddIdentity(initialSource, id);
            foreach (ObservationRecord record in catalog.Observations)
                AddField(initialSource, record.subjectId, record.field, record.value);
            foreach (CaseObject item in document.objects.Where(item => item?.knownAtStart == true))
                foreach (VariableDefinition field in InformationFields(item.id).Where(field => field.Code != "name" && initialFields.Contains((item.id, field.Code))))
                    AddField(initialSource, item.id, field.Code, InformationValue(item.id, field.Code));
            foreach (ObservationDefinition report in document.initialObservations ?? Array.Empty<ObservationDefinition>())
                AddObservation(initialSource, report, "", false);

            foreach (CaseNode node in nodes.Values.Where(node => reachable.Contains(node.id)))
            {
                CaseReportSource narrativeSource = Source(node);
                if (node.kind == CaseNodeKind.Mail) AddHints(narrativeSource, NarrativeReferences("", node.mail?.body));
                if (node.kind == CaseNodeKind.Response && node.response?.result?.kind == DataKind.Text)
                    AddHints(narrativeSource, NarrativeReferences(node.response.result.textKey, node.response.result.text));
                if (node.kind == CaseNodeKind.Dialogue)
                {
                    TerminalConversationStep step = CodeCaseConversationGraph.Step(node);
                    IEnumerable<TerminalDialogueLine> lines = step.lines ?? Array.Empty<TerminalDialogueLine>();
                    if (dialoguePath != null && dialoguePath.TryGetValue(node.id, out string selected))
                        lines = lines.Concat(step.answers.FirstOrDefault(answer => answer.key == selected)?.reply ?? Array.Empty<TerminalDialogueLine>());
                    foreach (TerminalDialogueLine line in lines.Where(line => line != null))
                    {
                        AddHints(narrativeSource, NarrativeReferences(line.textKey, line.text));
                        AddHints(narrativeSource, NarrativeReferences(line.speakerKey, line.speaker));
                    }
                    foreach (string id in step.discoveries ?? Array.Empty<string>()) AddIdentity(narrativeSource, id);
                    foreach (ObservationDefinition report in step.reports ?? Array.Empty<ObservationDefinition>())
                        AddObservation(narrativeSource, report, "", true);
                }
                if (node.kind == CaseNodeKind.Information)
                {
                    CaseReportSource source = Source(node);
                    AddIdentity(source, node.informationId);
                    foreach (VariableDefinition field in SelectedInformationFields(node))
                        foreach (Datum value in CurrentValues(node.informationId, field.Code, true))
                            AddField(source, node.informationId, field.Code, value);
                }
                if (node.kind == CaseNodeKind.Response && node.response != null)
                {
                    CaseReportSource source = Source(node);
                    foreach (string id in node.response.discoveries ?? Array.Empty<string>()) AddIdentity(source, id);
                    string owner = Grant(node)?.command.targetId;
                    foreach (ObservationDefinition report in node.response.reports ?? Array.Empty<ObservationDefinition>())
                        AddObservation(source, report, owner, true);
                }
            }

            return reportDeliveries;

            string At(string[] values, int index) => index >= 0 && index < values.Length ? values[index] : null;
            CaseReportSource Source(CaseNode node) => new CaseReportSource
            {
                nodeId = node.id, label = node.kind == CaseNodeKind.Information ?
                    "정보 획득 · " + Label(node.informationId) + " (" + string.Join(", ", inputs[node.id]
                        .Where(parent => reachable.Contains(parent.id)).Select(parent => parent.DisplayName)) + ")" : node.DisplayName
            };
            IEnumerable<Datum> CurrentValues(string id, string code, bool dynamic)
            {
                yield return InformationValue(id, code);
                if (dynamic && id != null && code != null && writes.TryGetValue((id, code), out List<Datum> values))
                    foreach (Datum value in values) yield return value;
            }

            void AddObservation(CaseReportSource source, ObservationDefinition report, string owner, bool dynamic)
            {
                if (report == null) return;
                string subject = string.IsNullOrEmpty(report.subjectId) ? owner : report.subjectId;
                if (report.useCurrentField)
                    foreach (Datum value in CurrentValues(subject, report.field, dynamic)) AddField(source, subject, report.field, value);
                else AddField(source, subject, report.field, report.value);
            }

            void AddHints(CaseReportSource source, ObjectReferenceText text)
            {
                foreach (ObjectReferenceSpan span in text.Spans)
                {
                    if (!objects.ContainsKey(span.Id)) continue;
                    Add(source, span.Id, "id", Datum.Text(span.Id));
                    Add(source, span.Id, "name", Datum.Text(text.Text.Substring(span.Start, span.Length)));
                }
            }

            void AddIdentity(CaseReportSource source, string id)
            {
                if (string.IsNullOrEmpty(id) || !objects.ContainsKey(id)) return;
                Add(source, id, "name", InformationValue(id, "name"));
                Add(source, id, "id", Datum.Text(id));
            }

            void AddField(CaseReportSource source, string id, string code, Datum value)
            {
                AddIdentity(source, id);
                VariableDefinition field = InformationFields(id).FirstOrDefault(item => item.Matches(code));
                if (field != null && value != null && CanObserve(field, value)) Add(source, id, field.Code, value);
                foreach (string related in ReferenceIds(value)) AddIdentity(source, related);
            }

            bool CanObserve(VariableDefinition field, Datum value)
            {
                try
                {
                    return value.kind != DataKind.Empty && ReferenceIds(value).All(objects.ContainsKey) &&
                        catalog.Schemas.Accepts(field.Kind, field.SchemaId, value, ResolveReferenceType);
                }
                catch (CommandException) { return false; }
            }

            Entity ResolveReferenceType(string id)
            {
                Entity existing = catalog.Entity(id);
                if (existing != null) return existing;
                EntitySchema schema = Schema(id);
                return schema == null ? null : new Entity(id, Label(id), schema);
            }

            void Add(CaseReportSource source, string id, string code, Datum value)
            {
                var key = (id, code);
                if (!reportDeliveries.TryGetValue(key, out List<ReportDelivery> deliveries))
                    reportDeliveries.Add(key, deliveries = new List<ReportDelivery>());
                deliveries.Add(new ReportDelivery { source = source, value = value });
            }
        }
    }
}
