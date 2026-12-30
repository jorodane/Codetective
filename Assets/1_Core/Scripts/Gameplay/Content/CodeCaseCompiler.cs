using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    /// <summary>Compiles dependency wires into the same authorization and response rules used by the game.</summary>
    public sealed class CodeCaseCompiler
    {
        private readonly CodeCaseDocument document;
        private readonly Dictionary<string, CaseNode> nodes;
        private readonly ILookup<string, CaseNode> inputs, outputs;
        private readonly CaseNode entryMail;
        private readonly CaseNode[] reportNodes;
        private CodeCaseBranchPlan fieldPlan;
        private bool Flow => document.UsesActionFlow;

        public CodeCaseCompiler(CodeCaseDocument document)
        {
            this.document = document ?? throw new ArgumentNullException(nameof(document));
            if (!CodeCaseDocument.SupportsVersion(document.version) || !CommandParser.IsIdentifier(document.id))
                throw new CommandException("케이스 ID 또는 파일 버전이 유효하지 않습니다.");
            UniqueIds(document.objects.Select(item => item?.id), "자료");
            UniqueIds(document.nodes.Select(node => node?.id), "노드");
            entryMail = document.EntryMail;
            reportNodes = CodeCaseReportGraph.OrderedNodes(document);
            if (reportNodes.Length > 0)
            {
                if (document.report?.Enabled == true)
                    throw new CommandException("기존 보고서 페이지와 답안 노드를 함께 사용할 수 없습니다. 케이스 편집기에서 이전 페이지를 노드로 변환하세요.");
                if (!reportNodes.Select(node => node.reportOrder).SequenceEqual(Enumerable.Range(1, reportNodes.Length)))
                    throw new CommandException("답안 노드의 제출 순서는 1번부터 중복 없이 지정하세요.");
                UniqueIds(reportNodes.Select(node => node.reportPage?.id), "답안 페이지");
            }
            if (document.nodes.Count(node => node.kind == CaseNodeKind.Mail) > 1)
                throw new CommandException("시작 메일은 하나만 둘 수 있습니다.");
            if (Flow && entryMail == null) throw new CommandException("시작 메일 노드를 지정하세요.");
            if (!string.IsNullOrEmpty(entryMail?.mail?.returnedCaseId) &&
                (!document.HasReport || entryMail.mail.chapter <= 0 || !string.IsNullOrEmpty(entryMail.mail.profileId) ||
                 !CommandParser.IsIdentifier(entryMail.mail.returnedCaseId) || entryMail.mail.returnedCaseId == document.id))
                throw new CommandException("반려 통보에는 원본 케이스 ID, 수사기록 번호와 별도의 최종 보고서가 필요합니다.");
            if (entryMail != null && Commands()
                .GroupBy(node => (node.command?.targetId, node.command?.templateKey,
                    Flow ? string.Join("\n", node.command?.argumentIds ?? Array.Empty<string>()) : ""))
                .Any(group => group.Count() > 1))
                throw new CommandException(Flow ? "같은 자료 조합에는 명령 노드 하나를 두고 응답을 추가하세요." :
                    "같은 대상의 같은 행동은 하나의 권한 노드에서 해금하세요.");
            nodes = document.nodes.ToDictionary(node => node.id, StringComparer.Ordinal);
            string localReport = ReportFlag(document.id, "");
            foreach (CaseObject item in document.objects)
                foreach (InspectionFace face in item.inspection?.faces ?? Array.Empty<InspectionFace>())
                    if (face?.after?.StartsWith(localReport, StringComparison.Ordinal) == true &&
                        (!nodes.TryGetValue(face.after.Substring(localReport.Length), out var source) || source.kind != CaseNodeKind.Response))
                        throw new CommandException("조사 도면의 전환 조건에 연결된 응답이 없습니다. " + item.id + " / " + face.after);
            var wires = new HashSet<(string, string, string)>();
            CaseLink[] flowLinks = CodeCaseConversationGraph.Links(document).ToArray();
            foreach (CaseLink link in flowLinks)
            {
                if (link == null || !nodes.TryGetValue(link.from ?? "", out CaseNode from) ||
                    !nodes.TryGetValue(link.to ?? "", out CaseNode to) || !CanConnect(from, to) || !wires.Add((link.from, link.to, link.answerKey ?? "")))
                    throw new CommandException("유효하지 않거나 중복된 연결입니다. " + link?.from + " → " + link?.to);
            }
            inputs = flowLinks.ToLookup(link => link.to, link => nodes[link.from], StringComparer.Ordinal);
            outputs = flowLinks.ToLookup(link => link.from, link => nodes[link.to], StringComparer.Ordinal);
            foreach (CaseNode node in document.nodes) ValidateNode(node);
        }

        private IEnumerable<CaseNode> Commands() => document.nodes.Where(node => node.kind == CaseNodeKind.Command)
            .SelectMany(node => node.CommandDirections());

        public static bool CanConnect(CaseNode from, CaseNode to)
        {
            if (from == null || to == null || from == to || to.kind == CaseNodeKind.Mail || from.kind == CaseNodeKind.Outcome) return false;
            if (to.kind == CaseNodeKind.MailChoice) return from.kind == CaseNodeKind.Mail;
            if (to.kind == CaseNodeKind.Conversation) return from.kind == CaseNodeKind.MailChoice;
            if (to.kind == CaseNodeKind.Dialogue) return from.kind == CaseNodeKind.Conversation || from.kind == CaseNodeKind.Dialogue;
            if (to.kind == CaseNodeKind.Information) return from.kind == CaseNodeKind.Mail || from.kind == CaseNodeKind.Response ||
                from.kind == CaseNodeKind.MailChoice || from.kind == CaseNodeKind.Dialogue || from.kind == CaseNodeKind.Conversation ||
                from.kind == CaseNodeKind.Report;
            if (from.kind == CaseNodeKind.Command) return to.kind == CaseNodeKind.Response;
            if (to.kind == CaseNodeKind.Report) return true;
            return to.kind == CaseNodeKind.Command || to.kind == CaseNodeKind.Response ||
                to.kind == CaseNodeKind.All || to.kind == CaseNodeKind.Any || to.kind == CaseNodeKind.Outcome;
        }

        public static string MailId(string caseId) => "case." + caseId + ".mail";
        public static string EntryId(CodeCaseDocument doc) => string.IsNullOrWhiteSpace(doc.EntryMail?.mail?.deliveryId)
            ? MailId(doc.id) : doc.EntryMail.mail.deliveryId;
        public static string ConversationId(string caseId, string startId) => "case." + caseId + ".conversation." + startId;
        public static string ConversationCompletedFlag(string caseId, string startId) => ConversationId(caseId, startId) + ".complete";
        public static string ConversationCancelledFlag(string caseId, string startId) => ConversationId(caseId, startId) + ".cancelled";
        public static string ReportFlag(string caseId, string responseId) => "case." + caseId + ".response." + responseId;
        private string DialogueFlag(CaseNode node) => "case." + document.id + ".dialogue." + node.id;

        public StoryCondition Conditions(CaseNode node) => Conditions(node, false);

        private StoryCondition Conditions(CaseNode node, bool prerequisitesOnly)
        {
            var checks = new List<CaseCheck>();
            var indices = new Dictionary<string, int>(StringComparer.Ordinal);
            var visiting = new HashSet<string>(StringComparer.Ordinal);

            int Visit(CaseNode source)
            {
                if (indices.TryGetValue(source.id, out int index)) return index;
                if (!visiting.Add(source.id)) throw new CommandException("조건 연결이 순환합니다. " + source.DisplayName);
                CaseCheck check;
                if (source.kind == CaseNodeKind.Response)
                    check = new CaseCheck { kind = CaseCheckKind.Flag, subject = ReportFlag(document.id, source.id), label = source.DisplayName + " 보고 수신" };
                else if (source.kind == CaseNodeKind.Mail)
                    check = new CaseCheck { kind = string.IsNullOrWhiteSpace(source.mail.deliveryId) ? CaseCheckKind.MailRead : CaseCheckKind.MailReady,
                        subject = EntryId(document), label = source.DisplayName + " 확인" };
                else if (source.kind == CaseNodeKind.MailChoice)
                    check = new CaseCheck { kind = CaseCheckKind.MailChoice, subject = EntryId(document), field = source.id, label = source.DisplayName + " 선택" };
                else if (source.kind == CaseNodeKind.Conversation)
                    check = new CaseCheck { kind = CaseCheckKind.Flag, subject = ConversationCompletedFlag(document.id, source.id), label = source.DisplayName + " 완료" };
                else if (source.kind == CaseNodeKind.Dialogue)
                    check = new CaseCheck { kind = CaseCheckKind.Flag, subject = DialogueFlag(source), label = source.DisplayName + " 수신" };
                else if (source.kind == CaseNodeKind.Report)
                    check = new CaseCheck { kind = CaseCheckKind.ReportPageSubmitted, subject = document.id, field = source.reportPage.id,
                        label = source.DisplayName + " 답안 승인" };
                else if (source.kind == CaseNodeKind.Information)
                {
                    check = new CaseCheck { kind = CaseCheckKind.Discovered, subject = source.informationId, label = source.DisplayName + " 획득" };
                    if (Flow)
                    {
                        int[] producers = inputs[source.id].Select(Visit).Distinct().ToArray();
                        int completion = producers.Length == 1 ? producers[0] :
                            Append(new CaseCheck { kind = CaseCheckKind.Any, inputs = producers, label = source.DisplayName + " 전달" });
                        check = new CaseCheck { kind = CaseCheckKind.All, inputs = new[] { completion, Append(check) }, label = source.DisplayName + " 획득" };
                    }
                }
                else if (source.kind == CaseNodeKind.Condition)
                {
                    check = source.condition.Copy();
                    check.inputs = Array.Empty<int>();
                    check.label = source.DisplayName;
                }
                else
                    check = new CaseCheck { kind = source.kind == CaseNodeKind.All ? CaseCheckKind.All : CaseCheckKind.Any,
                        inputs = inputs[source.id].Select(Visit).ToArray(), label = source.DisplayName };
                visiting.Remove(source.id);
                return indices[source.id] = Append(check);
            }

            int Append(CaseCheck check) { checks.Add(check); return checks.Count - 1; }
            if (prerequisitesOnly || node.kind == CaseNodeKind.Command || node.kind == CaseNodeKind.Outcome || node.kind == CaseNodeKind.Response)
            {
                IEnumerable<CaseNode> sources = inputs[node.id].Where(parent => parent.kind != CaseNodeKind.Command);
                if (Flow && node.kind == CaseNodeKind.Response)
                    sources = sources.Concat(inputs[inputs[node.id].Single(parent => parent.kind == CaseNodeKind.Command).id]);
                if (entryMail != null && (node.kind == CaseNodeKind.Command || node.kind == CaseNodeKind.Outcome || Flow))
                    sources = sources.Append(entryMail);
                int[] prerequisites = sources.Distinct().Select(Visit).ToArray();
                if (prerequisites.Length > 1)
                    checks.Add(new CaseCheck { kind = CaseCheckKind.All, inputs = prerequisites, label = node.DisplayName + " 조건" });
            }
            else Visit(node);
            return new StoryCondition { checks = checks.ToArray() };
        }

        public CaseNode[] Responses(CaseNode command) => outputs[command.id]
            .OrderByDescending(node => node.priority).ThenBy(node => node.id, StringComparer.Ordinal).ToArray();

        private string[] InformationOutputs(CaseNode node) => outputs[node.id].Where(target => target.kind == CaseNodeKind.Information)
            .Select(target => target.informationId).Distinct(StringComparer.Ordinal).ToArray();

        private ObservationDefinition[] InformationReports(CaseNode producer, string source, string sourceId = "", string sourceKey = "")
        {
            if (fieldPlan == null) return Array.Empty<ObservationDefinition>();
            return outputs[producer.id].Where(node => node.kind == CaseNodeKind.Information)
                .SelectMany(info =>
                {
                    var alreadyKnown = new HashSet<string>(fieldPlan.RevealedBefore(producer, info.informationId), StringComparer.Ordinal);
                    return fieldPlan.SelectedInformationFields(info).Where(field => !alreadyKnown.Contains(field.Code))
                        .Select(field => new ObservationDefinition
                        {
                            subjectId = info.informationId, field = field.Code, useCurrentField = true,
                            source = source, sourceId = sourceId, sourceKey = sourceKey
                        });
                })
                .GroupBy(report => (report.subjectId, report.field)).Select(group => group.First()).ToArray();
        }

        private void ValidateNode(CaseNode node)
        {
            if (node.consultationNode) throw new CommandException("상담 그래프는 상담 에셋에서 편집하세요.");
            if (!Enum.IsDefined(typeof(CaseNodeKind), node.kind) || !CodeCaseGraphLayout.ValidPosition(node))
                throw new CommandException("노드가 유효하지 않습니다. " + node.id);
            if (!Flow && node.kind >= CaseNodeKind.MailChoice)
                throw new CommandException("메일 선택지와 대화에는 새 케이스 파일 형식이 필요합니다.");
            if (node.kind == CaseNodeKind.MailChoice && (inputs[node.id].Count() != 1 ||
                (string.IsNullOrWhiteSpace(node.title) && string.IsNullOrWhiteSpace(node.titleKey)) ||
                outputs[node.id].Count(output => output.kind == CaseNodeKind.Conversation) > 1))
                throw new CommandException("메일 선택지에는 버튼 문구 또는 번역 키와 메일을 지정하고 연결할 대화는 하나만 두세요. " + node.DisplayName);
            if (node.kind == CaseNodeKind.Conversation)
            {
                if (inputs[node.id].Distinct().Count() != 1)
                    throw new CommandException("대화 블럭에 메일 선택지를 연결하세요. " + node.DisplayName);
                CodeCaseConversationGraph.BuildDefinition(document, node);
            }
            if (node.kind == CaseNodeKind.Report && (!string.IsNullOrEmpty(node.conversationId) ||
                node.reportPage == null || !CommandParser.IsIdentifier(node.reportPage.id)))
                throw new CommandException("답안 노드는 상위 케이스 그래프에 페이지를 지정해야 합니다. " + node.DisplayName);
            if (node.kind == CaseNodeKind.Dialogue && string.IsNullOrEmpty(CodeCaseConversationGraph.OwnerId(document, node)))
                throw new CommandException("대사는 대화 블럭 안에 배치하세요. " + node.DisplayName);
            if (node.kind == CaseNodeKind.Condition && (node.condition == null ||
                node.condition.kind == CaseCheckKind.All || node.condition.kind == CaseCheckKind.Any || string.IsNullOrWhiteSpace(node.condition.subject)))
                throw new CommandException("조건 대상이 비어 있거나 형식이 잘못되었습니다. " + node.DisplayName);
            if ((node.kind == CaseNodeKind.All || node.kind == CaseNodeKind.Any || node.kind == CaseNodeKind.Outcome) && !inputs[node.id].Any())
                throw new CommandException("입력 조건을 연결하세요. " + node.DisplayName);
            if (node.kind == CaseNodeKind.Response && (node.response == null || inputs[node.id].Count(n => n.kind == CaseNodeKind.Command) != 1))
                throw new CommandException("실행안에는 명령 하나를 연결하세요. " + node.DisplayName);
            if (node.kind == CaseNodeKind.Mail && (node.mail == null || node.mail.day < 1 || string.IsNullOrWhiteSpace(node.mail.subject)))
                throw new CommandException("시작 메일의 제목과 수신일을 설정하세요. " + node.DisplayName);
            if (node.kind == CaseNodeKind.Information && (!CommandParser.IsIdentifier(node.informationId) || !inputs[node.id].Any()))
                throw new CommandException("획득할 자료를 지정하고 자료가 전달되는 지점을 연결하세요. " + node.DisplayName);
            if (node.kind == CaseNodeKind.Command)
            {
                if (node.command?.unordered == true && (!Flow || node.command.argumentIds?.Length != 1 ||
                    node.command.targetId == node.command.argumentIds[0] || node.command.templateKey?.StartsWith("compare(", StringComparison.Ordinal) != true))
                    throw new CommandException("입력 순서 무관은 서로 다른 두 자료의 대조에만 사용할 수 있습니다. " + node.DisplayName);
                if (entryMail == null && (node.command == null || !CommandParser.IsIdentifier(node.command.code) || Responses(node).Length == 0))
                    throw new CommandException("명령 이름과 실행안을 설정하세요. " + node.DisplayName);
                if (entryMail != null && (node.command == null || string.IsNullOrEmpty(node.command.templateKey) || !inputs[node.id].Any()))
                    throw new CommandException("명령에 필요한 자료 연결을 확인하세요. " + node.DisplayName);
            }
            Conditions(node);
        }

        public IReadOnlyList<string> Warnings()
        {
            var warnings = new List<string>();
            var owners = CodeCaseConversationGraph.Owners(document);
            foreach (CaseLink link in document.links)
            {
                string fromOwner = owners.TryGetValue(link.from, out string source) ? source : "";
                string toOwner = owners.TryGetValue(link.to, out string target) ? target : "";
                if (fromOwner != toOwner && link.from != toOwner && !CodeCaseConversationGraph.ExplicitParent(nodes[link.to]))
                    warnings.Add(nodes[link.from].DisplayName + " → " + nodes[link.to].DisplayName +
                        " · 여러 그래프에 걸친 기존 연결입니다. 대화 내부 조사 경로를 확인하세요.");
            }
            var reachable = new HashSet<string>(StringComparer.Ordinal);
            bool changed;
            do
            {
                changed = false;
                foreach (CaseNode node in document.nodes)
                {
                    bool available = node.kind == CaseNodeKind.Any || node.kind == CaseNodeKind.Information || node.kind == CaseNodeKind.Dialogue ? inputs[node.id].Any(parent => reachable.Contains(parent.id)) :
                        inputs[node.id].All(parent => reachable.Contains(parent.id));
                    if (node.kind == CaseNodeKind.Report)
                        available &= entryMail != null && reachable.Contains(entryMail.id) && reportNodes
                            .Where(previous => previous.reportOrder < node.reportOrder).All(previous => reachable.Contains(previous.id));
                    if (available && reachable.Add(node.id)) changed = true;
                }
            } while (changed);
            foreach (CaseNode node in document.nodes.Where(node => !reachable.Contains(node.id)))
                warnings.Add(node.DisplayName + " · 시작점에서 이어지는 조사 경로가 없습니다.");

            foreach (CaseNode command in document.nodes.Where(node => node.kind == CaseNodeKind.Command))
            {
                CaseNode[] responses = Responses(command);
                for (int i = 0; i + 1 < responses.Length; i++)
                {
                    CaseNode response = responses[i];
                    if (command.command?.templateKey == "examine()" &&
                        !responses.Skip(i + 1).Any(next => response.response.partId == next.response.partId)) continue;
                    if (command.command?.templateKey == "inspectPhoto()" &&
                        !responses.Skip(i + 1).Any(next => response.response.photoRegion.Covers(next.response.photoRegion))) continue;
                    if (!inputs[response.id].Any(node => node.kind != CaseNodeKind.Command) &&
                        !(response.response.argumentIds ?? Array.Empty<string>()).Any(id => !string.IsNullOrEmpty(id)))
                        warnings.Add(command.DisplayName + " · 우선순위가 높은 기본 실행안이 다음 실행안을 가립니다.");
                }
            }
            return warnings;
        }

        public static void Install(KernelRuntime runtime, IEnumerable<CodeCaseDocument> documents, bool evaluateOutcomes = true,
            IEnumerable<StoryMail> deliveries = null, Action beforeRules = null, bool isolatedPreview = false)
        {
            var cases = documents.Select(document => new CodeCaseCompiler(document)).ToArray();
            UniqueIds(cases.Select(plan => plan.document.id), "케이스");
            UniqueIds(cases.SelectMany(plan => plan.document.objects).Where(item => !item.shared).Select(item => item.id), "케이스 자료");
            runtime.Texts.Install(cases.SelectMany(plan => plan.document.translations ?? Array.Empty<TextTranslation>()));
            foreach (CodeCaseCompiler plan in cases) plan.DeclareObjects(runtime, false);
            foreach (CodeCaseCompiler plan in cases) plan.DeclareObjects(runtime, true,
                requireOriginal: !isolatedPreview && (deliveries != null || cases.Length > 1));
            foreach (CodeCaseCompiler plan in cases) plan.InstallFields(runtime);
            foreach (CodeCaseCompiler plan in cases)
                foreach (CaseObject item in plan.document.objects.Where(o => !plan.reused.Contains(o.id) && o.map?.enabled == true))
                    runtime.RegisterFieldRoom(item.id, plan.document.id, item.map);
            foreach (CodeCaseCompiler plan in cases) plan.InstallMap(runtime);
            runtime.ValidateFieldMap();
            beforeRules?.Invoke();
            foreach (CodeCaseCompiler plan in cases) plan.InstallRules(runtime, deliveries, isolatedPreview, cases);
            runtime.NotifySchemaChanged();
            foreach (CodeCaseCompiler plan in cases) plan.Seed(runtime);
            if (evaluateOutcomes) runtime.CheckCaseOutcomes();
        }

        private readonly HashSet<string> reused = new HashSet<string>(StringComparer.Ordinal);

        private void DeclareObjects(KernelRuntime runtime, bool shared, bool requireOriginal = false)
        {
            foreach (CaseObject item in document.objects.Where(item => item.shared == shared))
            {
                if (shared && runtime.Entity(item.id) is Entity existing)
                {
                    if (!existing.Schema.IsA(runtime.Schemas.Require(item.schema))) throw new CommandException("공유 자료의 형식이 다릅니다. " + item.id);
                    reused.Add(item.id);
                    continue;
                }
                if (runtime.Entity(item.id) != null) throw new CommandException("이미 존재하는 자료 ID입니다. " + item.id);
                if (requireOriginal) throw new CommandException("공유 자료의 원본을 찾을 수 없습니다. " + document.id + " / " + item.id);
                // Register once. The complete schema set is validated at the end of this batch.
                Entity target = new Entity(item.id, string.IsNullOrWhiteSpace(item.label) ? item.id : item.label, runtime.Schemas.Require(item.schema));
                target.LabelKey = item.labelKey ?? "";
                target.Names = item.names ?? Array.Empty<LocalizedCommandName>();
                target.CaseActionsOnly = entryMail != null;
                target.PhotoMirrored = item.photoMirrored;
                runtime.Register(target, false);
            }
        }

        private void InstallMap(KernelRuntime runtime)
        {
            foreach (CaseObject item in document.objects.Where(o => !reused.Contains(o.id)))
            {
                if (item.map?.enabled == true)
                    foreach (FieldPassage exit in item.map.passages ?? Array.Empty<FieldPassage>())
                        runtime.ConnectFieldRooms(item.id, exit?.otherId, exit?.meters ?? 0);
                if (!string.IsNullOrEmpty(item.placement?.placeId))
                    runtime.RegisterFieldObject(item.id, item.placement);
            }
        }

        private void InstallFields(KernelRuntime runtime)
        {
            foreach (CaseObject item in document.objects.Where(item => !reused.Contains(item.id)))
            {
                Entity target = RequireObject(runtime, item.id);
                if (LibraryFile.IsProgram(target.Schema) || LibraryFile.IsFile(target.Schema))
                    runtime.RegisterLibraryFile(item.id, item.diskKB, item.scratchKB, item.programDisk);
                if (item.inspection != null && (item.inspection.shape != EvidenceShape.Auto || item.inspection.faces?.Length > 0))
                    runtime.RegisterInspection(item.id, item.inspection);
                if (target.Schema.IsA(runtime.Schemas.Require("Recording")) || item.recording?.Length > 0)
                    runtime.RegisterRecording(item.id, item.recording);
                foreach (CaseField field in item.fields ?? Array.Empty<CaseField>())
                {
                    ValidateValue(runtime, field.value);
                    target.SetValue(field.code, field.value);
                }
            }
        }

        private CodeCaseCompiler OriginalReport(CodeCaseCompiler[] cases)
        {
            string id = entryMail?.mail?.returnedCaseId;
            if (string.IsNullOrEmpty(id)) return null;
            CodeCaseCompiler original = cases.FirstOrDefault(plan => plan.document.id == id);
            if (original == null || !original.document.HasReport || original.entryMail?.mail?.chapter != entryMail.mail.chapter ||
                !string.IsNullOrEmpty(original.entryMail.mail.profileId) || !string.IsNullOrEmpty(original.entryMail.mail.returnedCaseId))
                throw new CommandException("같은 수사기록 번호의 원본 최종 보고서를 찾을 수 없습니다. " + id);
            return original;
        }

        private void RequireFinalReceipt(StoryMail notice)
        {
            // Keep the authored delivery condition, including its last (root) check.
            // A story flag alone cannot stand in for the player's actual submission.
            notice.condition = notice.condition?.Copy() ?? new StoryCondition();
            var checks = notice.condition.checks.ToList();
            int receipt = checks.Count;
            checks.Add(new CaseCheck { kind = CaseCheckKind.ReportPageSubmitted, subject = document.id,
                field = reportNodes.Length > 0 ? reportNodes.Last().reportPage.id : document.report.pages.Last().id });
            if (receipt > 0) checks.Add(new CaseCheck { kind = CaseCheckKind.All, inputs = new[] { receipt - 1, receipt } });
            notice.condition.checks = checks.ToArray();
        }

        private void InstallRules(KernelRuntime runtime, IEnumerable<StoryMail> deliveries, bool isolatedPreview, CodeCaseCompiler[] cases)
        {
            CodeCaseCompiler original = isolatedPreview ? null : OriginalReport(cases);
            if (document.nodes.Any(node => node.kind == CaseNodeKind.Information && (node.informationFields?.Length ?? 0) > 0))
            {
                fieldPlan = new CodeCaseBranchPlan(document, runtime);
                foreach (CaseNode info in document.nodes.Where(node => node.kind == CaseNodeKind.Information))
                {
                    VariableDefinition[] fields = fieldPlan.InformationFields(info.informationId).ToArray();
                    foreach (string code in info.informationFields ?? Array.Empty<string>())
                        if (string.IsNullOrWhiteSpace(code) || !fields.Any(field => field.Matches(code)))
                            throw new CommandException("획득할 자료 속성이 없습니다. " + info.informationId + "." + code);
                }
            }
            foreach (CaseNode node in document.nodes)
            {
                StoryCondition condition = Conditions(node);
                foreach (CaseCheck check in condition.checks)
                {
                    if (check.kind == CaseCheckKind.Observation || check.kind == CaseCheckKind.WorldField)
                    {
                        Entity target = RequireObject(runtime, check.subject);
                        if (!string.IsNullOrEmpty(check.field) && target.GetVariableDefinition(check.field) == null)
                            throw new CommandException("조건의 자료 속성이 없습니다. " + check.subject + "." + check.field);
                        ValidateValue(runtime, check.expected);
                    }
                    if (check.kind == CaseCheckKind.Discovered) RequireObject(runtime, check.subject);
                    if ((check.kind == CaseCheckKind.AtHeadquarters || check.kind == CaseCheckKind.CarriedByThread) &&
                        RequireObject(runtime, check.subject).Kind != DataKind.Item)
                        throw new CommandException("소지 위치를 검사할 물건이나 도구를 선택하세요.");
                    if (check.kind == CaseCheckKind.ProgramRunning &&
                        (!LibraryFile.IsProgram(RequireObject(runtime, check.subject).Schema) ||
                        !string.IsNullOrEmpty(check.field) && !LibraryFile.IsFile(RequireObject(runtime, check.field).Schema)))
                        throw new CommandException("실행 중 조건의 프로그램과 입력 파일을 확인하세요.");
                }
                if (node.kind == CaseNodeKind.Outcome)
                    runtime.RegisterCaseOutcome(document.id, node.id, node.priority, condition, node.outcome ?? new StoryEffects());
            }
            foreach (var group in Commands().GroupBy(node => (node.command.targetId, Flow ? node.command.templateKey : node.id)))
                InstallCommand(runtime, group.ToArray());
            if (entryMail != null)
            {
                foreach (CaseNode start in document.nodes.Where(node => node.kind == CaseNodeKind.Conversation))
                    runtime.RegisterTerminalConversation(BuildConversation(runtime, start));
                CaseMail mail = entryMail.mail;
                // Keep the original delivery schedule and approval hooks when upgrading a scenario mail.
                StoryMail message = new StoryMail { id = EntryId(document), mailbox = Mailbox.Kernel, recipient = "Kernel" };
                if (!string.IsNullOrWhiteSpace(mail.deliveryId) && deliveries != null)
                    message = deliveries.FirstOrDefault(item => item.id == mail.deliveryId)?.Copy()
                        ?? throw new CommandException("연결된 발송 설정이 없습니다. " + mail.deliveryId);
                message.sender = mail.sender;
                message.subject = mail.subject;
                message.body = mail.body;
                message.day = mail.day;
                message.dateOnDelivery = mail.chapter > 0;
                if (string.IsNullOrWhiteSpace(mail.deliveryId) && !isolatedPreview) message.condition = mail.condition ?? new StoryCondition();
                original?.RequireFinalReceipt(message);
                message.readDiscoveries = InformationOutputs(entryMail);
                message.readReports = InformationReports(entryMail, "메일 / " + mail.subject);
                message.choices = outputs[entryMail.id].Where(node => node.kind == CaseNodeKind.MailChoice).Select(BuildMailChoice).ToArray();
                runtime.RegisterMail(message);
            }
            if (document.HasReport)
            {
                if (entryMail == null) throw new CommandException("조사 보고서는 시작 메일이 필요합니다.");
                runtime.RegisterCaseReport(new CaseReportDefinition
                {
                    caseId = document.id, mailId = EntryId(document), title = original?.document.title ?? document.title,
                    chapter = entryMail.mail.chapter, showInIndex = entryMail.mail.showInIndex && string.IsNullOrEmpty(entryMail.mail.returnedCaseId),
                    profileId = entryMail.mail.profileId, returnedCaseId = entryMail.mail.returnedCaseId,
                    objectIds = document.objects.Select(item => item.id).ToArray(),
                    start = ReportStart(), pages = reportNodes.Length == 0 ? document.report.pages : reportNodes.Select(BuildReportPage).ToArray(),
                    onComplete = document.report?.onComplete ?? new StoryEffects()
                });
            }
        }

        private CaseReportPage BuildReportPage(CaseNode node)
        {
            CaseReportPage page = node.reportPage.Copy();
            page.start = Conditions(node, prerequisitesOnly: true);
            page.discoveries = InformationOutputs(node);
            page.reports = InformationReports(node, "보고서 / " + page.title, sourceKey: page.titleKey);
            return page;
        }

        public static bool CanStartReport(CaseNode node) => node != null &&
            (node.kind == CaseNodeKind.Mail || node.kind == CaseNodeKind.MailChoice || node.kind == CaseNodeKind.Conversation ||
                node.kind == CaseNodeKind.Dialogue || node.kind == CaseNodeKind.Information || node.kind == CaseNodeKind.Response);

        private StoryCondition ReportStart()
        {
            string id = document.report?.startNodeId;
            if (!string.IsNullOrEmpty(id))
            {
                if (!nodes.TryGetValue(id, out CaseNode node) || !CanStartReport(node))
                    throw new CommandException("보고서가 열리는 조사 착수 지점을 확인하세요.");
                if (node.kind == CaseNodeKind.Response)
                    return new StoryCondition { triggersOn = new[] { ReportFlag(document.id, node.id) } };
                return Conditions(node);
            }

            CaseNode[] choices = outputs[entryMail.id].Where(node => node.kind == CaseNodeKind.MailChoice).ToArray();
            if (choices.Length == 0) return Conditions(entryMail);
            var checks = choices.Select(choice => new CaseCheck
            { kind = CaseCheckKind.MailChoice, subject = EntryId(document), field = choice.id }).ToList();
            if (checks.Count > 1) checks.Add(new CaseCheck { kind = CaseCheckKind.Any, inputs = Enumerable.Range(0, checks.Count).ToArray() });
            return new StoryCondition { checks = checks.ToArray() };
        }

        private MailChoice BuildMailChoice(CaseNode node)
        {
            CaseNode start = outputs[node.id].SingleOrDefault(child => child.kind == CaseNodeKind.Conversation);
            return new MailChoice
            {
                id = node.id, label = node.title, labelKey = node.titleKey, discoveries = InformationOutputs(node),
                reports = InformationReports(node, "메일 / " + entryMail.mail.subject),
                conversationId = start == null ? "" : ConversationId(document.id, start.id)
            };
        }

        private TerminalConversationDefinition BuildConversation(KernelRuntime runtime, CaseNode start)
        {
            CaseNode choice = inputs[start.id].Single();
            Entity contact = string.IsNullOrEmpty(start.contactId) ? null : RequireObject(runtime, start.contactId);
            TerminalConversationDefinition definition = CodeCaseConversationGraph.BuildDefinition(document, start);
            definition.id = ConversationId(document.id, start.id);
            definition.contactId = contact?.Id ?? "";
            definition.speaker = contact?.Label ?? start.DisplayName;
            definition.speakerKey = contact?.LabelKey ?? "";
            definition.firstDay = entryMail.mail.day;
            definition.requiredMailRead = EntryId(document);
            definition.requiredMailChoice = choice.id;
            definition.connectionMode = TerminalConnectionMode.Outgoing;
            definition.useSpeakerPrompt = true;
            foreach (TerminalConversationStep step in definition.steps)
            {
                CaseNode line = nodes[step.id];
                step.discoveries = step.discoveries.Concat(InformationOutputs(line)).Distinct(StringComparer.Ordinal).ToArray();
                step.reports = step.reports.Concat(InformationReports(line, definition.speaker, definition.contactId, definition.speakerKey)).ToArray();
                step.onComplete.triggers = step.onComplete.triggers.Append(new TriggerValue { id = DialogueFlag(line), value = true }).ToArray();
            }
            definition.completionDiscoveries = InformationOutputs(start);
            definition.completionReports = InformationReports(start, definition.speaker, definition.contactId, definition.speakerKey);
            definition.onComplete.triggers = definition.onComplete.triggers.Append(new TriggerValue { id = ConversationCompletedFlag(document.id, start.id), value = true }).ToArray();
            definition.onCancel.triggers = definition.onCancel.triggers.Append(new TriggerValue { id = ConversationCancelledFlag(document.id, start.id), value = true }).ToArray();
            return definition;
        }

        private void InstallCommand(KernelRuntime runtime, CaseNode[] commands)
        {
            CaseNode first = commands[0];
            CaseCommand command = first.command;
            Entity owner = RequireObject(runtime, command.targetId);
            Operation template = entryMail == null ? null : CodeCaseBranchPlan.FindTemplate(owner.Schema, command.templateKey)
                ?? throw new CommandException("이 대상의 자료형에 해당 행동이 없습니다. " + first.DisplayName);
            OperationInput[] parameters = template == null ? command.parameters ?? Array.Empty<OperationInput>() :
                template.Parameters.Select(parameter => new OperationInput
                {
                    Name = parameter.Name, Kind = parameter.Kind, SchemaId = parameter.SchemaId
                }).ToArray();
            if (Flow)
                foreach (CaseNode trigger in commands)
                {
                    ValidateArguments(runtime, trigger.command.argumentIds ?? Array.Empty<string>(), parameters, trigger.DisplayName);
                    if (template.IsProgramRun)
                    {
                        runtime.ValidateProgramInputs(owner.Id, trigger.command.argumentIds);
                        runtime.RequiredProgramRam(owner.Id, trigger.command.workRamKB);
                    }
                }

            owner.AddCaseFunction(new OperationDefinition
            {
                Code = template?.Code ?? command.code, Label = Flow ? template.Label : first.DisplayName,
                CaseNodeId = document.id + "." + (Flow ? "command." + owner.Id + "." + template.Key : first.id),
                Aliases = template?.Aliases ?? Array.Empty<string>(), Names = template?.Names ?? command.names ?? Array.Empty<LocalizedCommandName>(),
                Parameters = parameters, Overrides = template != null || command.overrides,
                DispatchToThread = Flow ? template.DispatchToThread : command.dispatchToThread,
                Minutes = Flow ? template.Minutes : command.minutes,
                ReturnKind = template?.ReturnKind ?? DataKind.Any, ReturnSchemaId = template?.ReturnSchemaId ?? "",
                CaseArgumentsOnly = template != null, Access = new AccessRule { Story = Flow ? new StoryCondition() : Conditions(first) },
                Responses = commands.SelectMany(trigger => Responses(trigger).Select(response => BuildResponse(runtime, owner, trigger, response, parameters))).ToArray()
            }, Flow ? template.Key : null);
        }

        private ActionResponseDefinition BuildResponse(KernelRuntime runtime, Entity owner, CaseNode trigger, CaseNode node, OperationInput[] parameters)
        {
            CaseResponse authored = node.response;
            if (trigger.command.workMinutes < 0 || float.IsNaN(trigger.command.workMinutes) || float.IsInfinity(trigger.command.workMinutes))
                throw new CommandException("작업 시간은 0 이상의 분 단위입니다. " + trigger.DisplayName);
            StoryEffects onReport = authored.onReport?.Copy() ?? new StoryEffects();
            onReport.triggers = onReport.triggers.Concat(new[] { new TriggerValue { id = ReportFlag(document.id, node.id), value = true } }).ToArray();
            var response = new ActionResponseDefinition
            {
                variantId = document.id + "." + node.id, condition = Conditions(node),
                workMinutes = Flow ? trigger.command.workMinutes : 0,
                workRamKB = Flow ? trigger.command.workRamKB : 0,
                programStep = Flow ? trigger.command.programStep : "",
                caseCommandNodeId = Flow ? document.id + "." + trigger.id : "",
                argumentIds = (Flow ? trigger.command.argumentIds : authored.argumentIds) ?? Array.Empty<string>(),
                discoveries = (authored.discoveries ?? Array.Empty<string>()).Concat(InformationOutputs(node)).Distinct(StringComparer.Ordinal).ToArray(),
                reports = (authored.reports ?? Array.Empty<ObservationDefinition>())
                    .Concat(InformationReports(node, owner.Label, owner.Id, owner.LabelKey)).ToArray(),
                writes = authored.writes ?? Array.Empty<OperationFieldWrite>(),
                memberChanges = authored.memberChanges ?? Array.Empty<MemberToggle>(),
                result = authored.result ?? Datum.Empty, effects = authored.onExecute ?? new StoryEffects(), onReport = onReport
            };
            if (entryMail?.mail.closeCommandsOnCompletion == true && document.HasReport)
                response.condition.triggersOff = new[] { "case." + document.id + ".resolved" };
            // This binding advertises the reversed spelling only. Action resolution
            // re-enters the original command before dispatching any work or writes.
            if (trigger != nodes[trigger.id])
                return new ActionResponseDefinition
                {
                    reverseComparison = true, caseCommandNodeId = response.caseCommandNodeId,
                    argumentIds = response.argumentIds, condition = response.condition, variantId = response.variantId,
                    workMinutes = response.workMinutes
                };
            foreach (string id in response.argumentIds.Where(id => !string.IsNullOrEmpty(id)).Concat(response.discoveries))
                RequireObject(runtime, id);
            var template = Flow ? CodeCaseBranchPlan.FindTemplate(owner.Schema, trigger.command.templateKey) : null;
            string code = template?.Code;
            if (code == "combine")
            {
                string[] products = response.discoveries.Where(id => id != owner.Id && !response.argumentIds.Contains(id) &&
                    runtime.Entity(id).Kind == DataKind.Item).ToArray();
                string product = authored.productId;
                if (string.IsNullOrEmpty(product) && products.Length == 1) product = products[0];
                if ((!string.IsNullOrEmpty(product) && !products.Contains(product)) ||
                    (string.IsNullOrEmpty(product) && products.Length > 1))
                    throw new CommandException("조합 응답의 정보 획득 노드에서 완성품을 하나 선택하세요. " + node.DisplayName);
                if (!string.IsNullOrEmpty(product))
                {
                    if (response.result.kind != DataKind.Text && response.result.kind != DataKind.Empty && response.result.id != product)
                        throw new CommandException("조합 응답을 설명 문구 또는 완성품으로 설정하세요. " + node.DisplayName);
                    Datum item = runtime.Reference(runtime.Entity(product));
                    item.text = response.result.text;
                    item.textKey = response.result.textKey;
                    item.authoredNarrative = !string.IsNullOrEmpty(item.text) || !string.IsNullOrEmpty(item.textKey);
                    response.result = item;
                }
            }
            if (!string.IsNullOrEmpty(trigger.command.toolPartId))
            {
                if (!CodeCaseBranchPlan.CanTargetPart(template) || response.argumentIds.Length != 1 ||
                    runtime.Entity(response.argumentIds[0])?.Kind != DataKind.Item)
                    throw new CommandException("부위 조작에는 물건 또는 도구 하나를 받는 현장 명령이 필요합니다. " + trigger.DisplayName);
                runtime.BindInspectionTool(owner.Id, trigger.command.toolPartId, response);
            }
            if (code == "examine")
            {
                if (!runtime.HasInspectionPart(owner.Id, authored.partId))
                    throw new CommandException("조사할 면과 부위를 지정하세요. " + node.DisplayName);
                response.partId = authored.partId;
                response.inspectedFlag = ReportFlag(document.id, node.id);
            }
            if (code == "inspectPhoto")
            {
                if (!authored.photoRegion.Valid)
                    throw new CommandException("사진에서 조사할 영역을 지정하세요. " + node.DisplayName);
                response.photoRegion = authored.photoRegion;
                response.inspectedFlag = ReportFlag(document.id, node.id);
            }
            if (entryMail != null && !Flow) ValidateArguments(runtime, response.argumentIds, parameters, node.DisplayName);
            foreach (ObservationDefinition report in response.reports) ValidateReport(runtime, owner, report);
            foreach (OperationFieldWrite write in response.writes)
            {
                ValidateValue(runtime, write.Value);
                if (write.TargetArgumentIndex >= parameters.Length || write.ArgumentIndex >= parameters.Length ||
                    (write.TargetArgumentIndex >= 0 && !string.IsNullOrEmpty(write.TargetEntityId)))
                    throw new CommandException("변경에 사용할 인자가 없습니다. " + node.DisplayName);
                if (write.TargetArgumentIndex >= 0) continue;
                Entity target = string.IsNullOrEmpty(write.TargetEntityId) ? owner : RequireObject(runtime, write.TargetEntityId);
                VariableDefinition field = target.GetVariableDefinition(write.Field);
                if (field == null || field.Getter != null || (write.ArgumentIndex < 0 && write.Value.kind != DataKind.Empty &&
                    !runtime.Schemas.Accepts(field.Kind, field.SchemaId, write.Value, runtime.Entity)))
                    throw new CommandException("변경 대상 속성이나 자료형이 잘못되었습니다. " + target.Id + "." + write.Field);
            }
            ValidateValue(runtime, response.result);
            return response;
        }

        private static void ValidateArguments(KernelRuntime runtime, string[] arguments, OperationInput[] parameters, string name)
        {
            if (arguments.Length != parameters.Length || parameters.Where((parameter, index) =>
                string.IsNullOrEmpty(arguments[index]) || !runtime.Schemas.Accepts(parameter.Kind, parameter.SchemaId,
                    runtime.Reference(RequireObject(runtime, arguments[index])), runtime.Entity)).Any())
                throw new CommandException("명령의 자료 조합이 행동의 매개변수와 일치하지 않습니다. " + name);
        }

        private void Seed(KernelRuntime runtime)
        {
            runtime.ApplyStoryEffects(document.initialState);
            foreach (CaseObject item in document.objects.Where(item => item.knownAtStart)) runtime.Discover(item.id, "초기 작전망", true, false);
            foreach (ObservationDefinition report in document.initialObservations ?? Array.Empty<ObservationDefinition>())
            { ValidateReport(runtime, null, report); runtime.Observe(report); }
        }

        private static void ValidateReport(KernelRuntime runtime, Entity owner, ObservationDefinition report)
        {
            Entity subject = string.IsNullOrEmpty(report.subjectId) ? owner : RequireObject(runtime, report.subjectId);
            if (!string.IsNullOrEmpty(report.keywordId)) RequireObject(runtime, report.keywordId);
            if (!string.IsNullOrEmpty(report.sourceId)) RequireObject(runtime, report.sourceId);
            if (report.useCurrentField && subject?.GetVariableDefinition(report.field) == null)
                throw new CommandException("보고에 사용할 세계 변수가 없습니다. " + report.field);
            ValidateValue(runtime, report.value);
        }

        private static void ValidateValue(KernelRuntime runtime, Datum value)
        {
            if (value == null) throw new CommandException("자료 값이 비어 있습니다.");
            if (value.kind == DataKind.Array || value.kind == DataKind.Dictionary)
                foreach (Datum entry in value.Elements) ValidateValue(runtime, entry);
            else if (value.CanReferenceEntity && !string.IsNullOrEmpty(value.id)) RequireObject(runtime, value.id);
        }

        private static Entity RequireObject(KernelRuntime runtime, string id) =>
            runtime.Entity(id) ?? throw new CommandException("케이스에서 참조한 자료가 없습니다. " + id);

        private static void UniqueIds(IEnumerable<string> ids, string kind)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in ids)
                if (!CommandParser.IsIdentifier(id) || !seen.Add(id))
                    throw new CommandException(kind + " ID가 비어 있거나 중복됩니다. " + id);
        }
    }
}
