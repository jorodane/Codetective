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
        private readonly ILookup<string, CaseNode> inputs;
        private readonly CaseNode entryMail;

        public CodeCaseCompiler(CodeCaseDocument document)
        {
            this.document = document ?? throw new ArgumentNullException(nameof(document));
            if (document.version != CodeCaseDocument.CurrentVersion || !CommandParser.IsIdentifier(document.id))
                throw new CommandException("케이스 ID 또는 파일 버전이 유효하지 않습니다.");
            UniqueIds(document.objects.Select(item => item?.id), "자료");
            UniqueIds(document.nodes.Select(node => node?.id), "노드");
            entryMail = document.EntryMail;
            if (document.nodes.Count(node => node.kind == CaseNodeKind.Mail) > 1)
                throw new CommandException("시작 메일은 하나만 둘 수 있습니다.");
            if (entryMail != null && document.nodes.Where(node => node.kind == CaseNodeKind.Command)
                .GroupBy(node => (node.command?.targetId, node.command?.templateKey)).Any(group => group.Count() > 1))
                throw new CommandException("같은 대상의 같은 행동은 하나의 권한 노드에서 해금하세요.");
            nodes = document.nodes.ToDictionary(node => node.id, StringComparer.Ordinal);
            var wires = new HashSet<(string, string)>();
            foreach (CaseLink link in document.links)
            {
                if (link == null || !nodes.TryGetValue(link.from ?? "", out CaseNode from) ||
                    !nodes.TryGetValue(link.to ?? "", out CaseNode to) || !CanConnect(from, to) || !wires.Add((link.from, link.to)))
                    throw new CommandException("유효하지 않거나 중복된 연결입니다. " + link?.from + " → " + link?.to);
            }
            inputs = document.links.ToLookup(link => link.to, link => nodes[link.from], StringComparer.Ordinal);
            foreach (CaseNode node in document.nodes) ValidateNode(node);
        }

        public static bool CanConnect(CaseNode from, CaseNode to)
        {
            if (from == null || to == null || from == to || to.kind == CaseNodeKind.Mail || from.kind == CaseNodeKind.Outcome) return false;
            if (to.kind == CaseNodeKind.Information) return from.kind == CaseNodeKind.Mail || from.kind == CaseNodeKind.Response;
            if (from.kind == CaseNodeKind.Command) return to.kind == CaseNodeKind.Response;
            return to.kind == CaseNodeKind.Command || to.kind == CaseNodeKind.Response ||
                to.kind == CaseNodeKind.All || to.kind == CaseNodeKind.Any || to.kind == CaseNodeKind.Outcome;
        }

        public static string MailId(string caseId) => "case." + caseId + ".mail";
        public static string ReportFlag(string caseId, string responseId) => "case." + caseId + ".response." + responseId;

        public StoryCondition Conditions(CaseNode node)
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
                    check = new CaseCheck { kind = CaseCheckKind.MailRead, subject = MailId(document.id), label = source.DisplayName + " 확인" };
                else if (source.kind == CaseNodeKind.Information)
                    check = new CaseCheck { kind = CaseCheckKind.Discovered, subject = source.informationId, label = source.DisplayName + " 획득" };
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
                indices[source.id] = checks.Count;
                checks.Add(check);
                return checks.Count - 1;
            }

            if (node.kind == CaseNodeKind.Command || node.kind == CaseNodeKind.Outcome || node.kind == CaseNodeKind.Response)
            {
                IEnumerable<CaseNode> sources = inputs[node.id].Where(parent => parent.kind != CaseNodeKind.Command);
                if (entryMail != null && (node.kind == CaseNodeKind.Command || node.kind == CaseNodeKind.Outcome))
                    sources = sources.Append(entryMail);
                int[] prerequisites = sources.Distinct().Select(Visit).ToArray();
                if (prerequisites.Length > 1)
                    checks.Add(new CaseCheck { kind = CaseCheckKind.All, inputs = prerequisites, label = node.DisplayName + " 조건" });
            }
            else Visit(node);
            return new StoryCondition { checks = checks.ToArray() };
        }

        public CaseNode[] Responses(CaseNode command) => document.links.Where(link => link.from == command.id)
            .Select(link => nodes[link.to]).OrderByDescending(node => node.priority).ThenBy(node => node.id, StringComparer.Ordinal).ToArray();

        private IEnumerable<string> InformationOutputs(CaseNode node) => document.links.Where(link => link.from == node.id)
            .Select(link => nodes[link.to]).Where(target => target.kind == CaseNodeKind.Information).Select(target => target.informationId);

        private void ValidateNode(CaseNode node)
        {
            if (!Enum.IsDefined(typeof(CaseNodeKind), node.kind) || float.IsNaN(node.x) || float.IsNaN(node.y) ||
                float.IsInfinity(node.x) || float.IsInfinity(node.y))
                throw new CommandException("노드가 유효하지 않습니다. " + node.id);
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
                throw new CommandException("획득할 자료를 지정하고 어떤 메일이나 실행에서 얻는지 연결하세요. " + node.DisplayName);
            if (node.kind == CaseNodeKind.Command)
            {
                if (entryMail == null && (node.command == null || !CommandParser.IsIdentifier(node.command.code) || Responses(node).Length == 0))
                    throw new CommandException("명령 이름과 실행안을 설정하세요. " + node.DisplayName);
                if (entryMail != null && (node.command == null || string.IsNullOrEmpty(node.command.templateKey) || !inputs[node.id].Any()))
                    throw new CommandException("대상의 행동을 선택하고 권한을 해금할 조건을 연결하세요. " + node.DisplayName);
            }
            Conditions(node);
        }

        public IReadOnlyList<string> Warnings()
        {
            var warnings = new List<string>();
            var reachable = new HashSet<string>(StringComparer.Ordinal);
            bool changed;
            do
            {
                changed = false;
                foreach (CaseNode node in document.nodes)
                {
                    bool available = node.kind == CaseNodeKind.Any || node.kind == CaseNodeKind.Information ? inputs[node.id].Any(parent => reachable.Contains(parent.id)) :
                        inputs[node.id].All(parent => reachable.Contains(parent.id));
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
                    if (!inputs[response.id].Any(node => node.kind != CaseNodeKind.Command) &&
                        !(response.response.argumentIds ?? Array.Empty<string>()).Any(id => !string.IsNullOrEmpty(id)))
                        warnings.Add(command.DisplayName + " · 우선순위가 높은 기본 실행안이 다음 실행안을 가립니다.");
                }
            }
            return warnings;
        }

        public static void Install(KernelRuntime runtime, IEnumerable<CodeCaseDocument> documents, bool evaluateOutcomes = true)
        {
            var cases = documents.Select(document => new CodeCaseCompiler(document)).ToArray();
            UniqueIds(cases.Select(plan => plan.document.id), "케이스");
            UniqueIds(cases.SelectMany(plan => plan.document.objects).Select(item => item.id), "케이스 자료");
            runtime.Texts.Install(cases.SelectMany(plan => plan.document.translations ?? Array.Empty<TextTranslation>()));
            foreach (CodeCaseCompiler plan in cases) plan.DeclareObjects(runtime);
            foreach (CodeCaseCompiler plan in cases) plan.InstallRules(runtime);
            runtime.NotifySchemaChanged();
            foreach (CodeCaseCompiler plan in cases) plan.Seed(runtime);
            if (evaluateOutcomes) runtime.CheckCaseOutcomes();
        }

        private void DeclareObjects(KernelRuntime runtime)
        {
            foreach (CaseObject item in document.objects)
            {
                if (runtime.Entity(item.id) != null) throw new CommandException("이미 존재하는 자료 ID입니다. " + item.id);
                Entity target = runtime.CreateInstance(item.schema, item.id, string.IsNullOrWhiteSpace(item.label) ? item.id : item.label, false);
                target.LabelKey = item.labelKey ?? "";
                target.Names = item.names ?? Array.Empty<LocalizedCommandName>();
                target.CaseActionsOnly = entryMail != null;
                runtime.Register(target, false);
            }
        }

        private void InstallRules(KernelRuntime runtime)
        {
            foreach (CaseObject item in document.objects)
            {
                Entity target = RequireObject(runtime, item.id);
                foreach (CaseField field in item.fields ?? Array.Empty<CaseField>())
                {
                    ValidateValue(runtime, field.value);
                    target.SetValue(field.code, field.value);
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
                }
                if (node.kind == CaseNodeKind.Outcome)
                    runtime.RegisterCaseOutcome(document.id, node.id, node.priority, condition, node.outcome ?? new StoryEffects());
                if (node.kind != CaseNodeKind.Command) continue;
                CaseCommand command = node.command;
                Entity owner = RequireObject(runtime, command.targetId);
                Operation template = entryMail == null ? null : CodeCaseBranchPlan.FindTemplate(owner.Schema, command.templateKey)
                    ?? throw new CommandException("이 대상의 자료형에 해당 행동이 없습니다. " + node.DisplayName);
                OperationInput[] parameters = template == null ? command.parameters ?? Array.Empty<OperationInput>() :
                    template.Parameters.Select(parameter => new OperationInput
                    {
                        Name = parameter.Name, Kind = parameter.Kind, SchemaId = parameter.SchemaId
                    }).ToArray();
                owner.AddFunction(new OperationDefinition
                {
                    Code = template?.Code ?? command.code, Label = node.DisplayName, CaseNodeId = document.id + "." + node.id,
                    Aliases = template?.Aliases ?? Array.Empty<string>(), Names = template?.Names ?? command.names ?? Array.Empty<LocalizedCommandName>(),
                    Parameters = parameters, Overrides = template != null || command.overrides,
                    DispatchToThread = command.dispatchToThread, Minutes = command.minutes,
                    ReturnKind = template?.ReturnKind ?? DataKind.Any, ReturnSchemaId = template?.ReturnSchemaId ?? "",
                    CaseArgumentsOnly = template != null, Access = new AccessRule { Story = condition },
                    Responses = Responses(node).Select(response => BuildResponse(runtime, owner, response, parameters)).ToArray()
                });
            }
            if (entryMail != null)
            {
                CaseMail mail = entryMail.mail;
                runtime.RegisterMail(new StoryMail
                {
                    id = MailId(document.id), mailbox = Mailbox.Kernel, sender = mail.sender, recipient = "Kernel",
                    subject = mail.subject, body = mail.body, day = mail.day,
                    readDiscoveries = InformationOutputs(entryMail).Distinct(StringComparer.Ordinal).ToArray()
                });
            }
        }

        private ActionResponseDefinition BuildResponse(KernelRuntime runtime, Entity owner, CaseNode node, OperationInput[] parameters)
        {
            CaseResponse authored = node.response;
            StoryEffects onReport = authored.onReport?.Copy() ?? new StoryEffects();
            onReport.triggers = onReport.triggers.Concat(new[] { new TriggerValue { id = ReportFlag(document.id, node.id), value = true } }).ToArray();
            var response = new ActionResponseDefinition
            {
                variantId = document.id + "." + node.id, condition = Conditions(node),
                argumentIds = authored.argumentIds ?? Array.Empty<string>(),
                discoveries = (authored.discoveries ?? Array.Empty<string>()).Concat(InformationOutputs(node)).Distinct(StringComparer.Ordinal).ToArray(),
                reports = authored.reports ?? Array.Empty<ObservationDefinition>(),
                writes = authored.writes ?? Array.Empty<OperationFieldWrite>(),
                memberChanges = authored.memberChanges ?? Array.Empty<MemberToggle>(),
                result = authored.result ?? Datum.Empty, effects = authored.onExecute ?? new StoryEffects(), onReport = onReport
            };
            foreach (string id in response.argumentIds.Where(id => !string.IsNullOrEmpty(id)).Concat(response.discoveries))
                RequireObject(runtime, id);
            if (entryMail != null && (response.argumentIds.Length != parameters.Length || parameters.Where((parameter, index) =>
                string.IsNullOrEmpty(response.argumentIds[index]) || !runtime.Schemas.Accepts(parameter.Kind, parameter.SchemaId,
                    runtime.Reference(RequireObject(runtime, response.argumentIds[index])), runtime.Entity)).Any()))
                throw new CommandException("실행안의 자료 조합이 행동의 매개변수와 일치하지 않습니다. " + node.DisplayName);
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
