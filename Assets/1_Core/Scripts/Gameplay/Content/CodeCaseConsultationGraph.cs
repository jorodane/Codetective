using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    /// <summary>Author the existing appointment/episode assets in the same
    /// nested graph as terminal calls. The draft is compiled back into the
    /// consultation's own lines and routes, not a terminal conversation.</summary>
    public static class CodeCaseConsultationGraph
    {
        public static CodeCaseDocument CreateDraft(ConsultationEpisode[] episodes, string title, CaseCardLayout[] layout = null)
        {
            var document = Draft(title);
            foreach (ConsultationEpisode episode in episodes ?? Array.Empty<ConsultationEpisode>())
                AddSession(document, episode.id, episode.id, episode.lines, episode.entryLineId);
            CodeCaseGraphLayout.Restore(document, layout);
            return document;
        }

        public static CodeCaseDocument CreateDraft(PatientAppointment[] appointments, string title, CaseCardLayout[] layout = null)
        {
            var document = Draft(title);
            foreach (PatientAppointment appointment in appointments ?? Array.Empty<PatientAppointment>())
            {
                CaseNode root = AddSession(document, appointment.id,
                    appointment.patientName + " · " + appointment.title, appointment.dialogue, appointment.entryLineId);
                SetBooking(root, appointment);
            }
            CodeCaseGraphLayout.Restore(document, layout);
            return document;
        }

        private static void SetBooking(CaseNode root, PatientAppointment appointment)
        {
            root.title = appointment.patientName + " · " + appointment.title;
            root.consultationPoolId = appointment.episodePoolId ?? "";
            root.consultationGreeting = appointment.greeting;
            root.consultationArrivalDelaySeconds = appointment.arrivalDelaySeconds;
            root.consultationFarewell = appointment.farewell;
            root.visitRules = new CaseVisitRules
            {
                profileId = appointment.profileId, patientName = appointment.patientName,
                title = appointment.title, description = appointment.description,
                startMinute = appointment.startMinute, endMinute = appointment.endMinute,
                condition = appointment.condition?.Copy() ?? new StoryCondition(),
                onArrival = appointment.onArrival?.Copy() ?? new StoryEffects(),
                onCompleted = appointment.onCompleted?.Copy() ?? new StoryEffects(),
                onTimeLimit = appointment.onTimeLimit?.Copy() ?? new StoryEffects(),
                wishes = GuestWish.CopyAll(appointment.wishes), coffeeReply = appointment.coffeeReply, declineReply = appointment.declineReply,
                secondCupReply = appointment.secondCupReply, repeatDeclineReply = appointment.repeatDeclineReply,
                securityIntervention = appointment.securityIntervention
            };
        }

        public static CaseNode AddAppointment(CodeCaseDocument document, string id, int start, float x, float y)
        {
            var root = AddEpisode(document, id, x, y);
            SetBooking(root, new PatientAppointment { id = id, startMinute = start, title = "새 상담" });
            return root;
        }

        private static CodeCaseDocument Draft(string title) => new CodeCaseDocument
        { id = "consultationDraft", title = title, graphLayoutVersion = CodeCaseGraphLayout.CurrentVersion };

        public static CaseNode AddEpisode(CodeCaseDocument document, string id, float x, float y)
        {
            CaseNode root = AddSession(document, id, id, new[] { new ConsultationLine { sentence = "새 상담 대사" } }, "");
            float dx = x - root.x, dy = y - root.y;
            foreach (CaseNode node in document.nodes.Where(node => node == root || node.conversationId == root.id))
                CodeCaseGraphLayout.Move(node, dx, dy);
            return root;
        }

        private static CaseNode AddSession(CodeCaseDocument document, string key, string title, ConsultationLine[] lines, string entry)
        {
            lines ??= Array.Empty<ConsultationLine>();
            ConsultationFlow.Validate(lines, entry);
            var used = new HashSet<string>(document.nodes.Select(node => node.id), StringComparer.Ordinal);
            string Unique(string proposed)
            {
                string id = proposed;
                for (int suffix = 2; !used.Add(id); suffix++) id = proposed + "_" + suffix;
                return id;
            }
            var root = new CaseNode { id = Unique("session_" + key), title = title, kind = CaseNodeKind.Conversation,
                consultationNode = true, consultationKey = key, y = document.nodes.Count(node => node.kind == CaseNodeKind.Conversation) * 180f };
            document.nodes.Add(root);
            string[] ids = lines.Select((line, index) => Unique(CommandParser.IsIdentifier(line.id) ?
                line.id : root.id + "_line" + (index + 1))).ToArray();
            string Target(int index) => index < ids.Length ? ids[index] : "";
            for (int i = 0; i < lines.Length; i++)
            {
                ConsultationLine line = lines[i];
                var node = new CaseNode { id = ids[i], title = "상담 대사", kind = CaseNodeKind.Dialogue,
                    consultationNode = true, consultationLine = line.Copy(), conversationId = root.id,
                    x = root.x + 380f + i * 410f, y = root.y };
                // Keep one editable outcome per button, including on legacy sequential lines.
                node.consultationLine.responseRoutes = Enumerable.Range(0, line.ResponseCount)
                    .Select(index => ConsultationFlow.Route(line, index)?.Copy() ?? new ConsultationResponseRoute()).ToArray();
                node.dialogueStep = new TerminalConversationStep
                {
                    id = node.id,
                    lines = new[] { new TerminalDialogueLine { text = line.sentence ?? "", speaker = line.speaker ?? "" } },
                    answers = Enumerable.Range(0, line.ResponseCount).Select(index =>
                    {
                        ConsultationResponseRoute route = !string.IsNullOrEmpty(entry) && index < (line.responseRoutes?.Length ?? 0) ?
                            line.responseRoutes[index] : null;
                        return new TerminalAnswer
                        {
                            key = "a" + (index + 1),
                            endConversation = route?.endConsultation == true,
                            nextStepId = !string.IsNullOrEmpty(route?.nextLineId) ?
                                Target(ConsultationFlow.Next(lines, entry, i, index)) : ""
                        };
                    }).ToArray()
                };
                document.nodes.Add(node);
                string next = Target(ConsultationFlow.Next(lines, entry, i));
                if (!string.IsNullOrEmpty(next)) document.links.Add(new CaseLink { from = node.id, to = next });
            }
            if (lines.Length > 0) document.links.Add(new CaseLink { from = root.id, to = Target(ConsultationFlow.Entry(lines, entry)) });
            return root;
        }

        public static string AnswerLabel(CaseNode node, string key)
        {
            if (node?.consultationNode != true || node.kind != CaseNodeKind.Dialogue) return key;
            int index = Array.FindIndex(CodeCaseConversationGraph.Step(node).answers, answer => answer.key == key);
            string[] labels = node.consultationLine?.responses ?? Array.Empty<string>();
            return index >= 0 && index < labels.Length ? labels[index] : key;
        }

        private static CaseNode[] Roots(CodeCaseDocument document)
        {
            CaseNode[] roots = document.nodes.Where(node => node?.kind == CaseNodeKind.Conversation && node.consultationNode).ToArray();
            var owners = CodeCaseConversationGraph.Owners(document);
            if (document.nodes.Any(node => node == null || !node.consultationNode ||
                node.kind != CaseNodeKind.Conversation && (node.kind != CaseNodeKind.Dialogue || !owners.ContainsKey(node.id))) ||
                roots.Any(node => !CommandParser.IsIdentifier(node.consultationKey)) ||
                roots.Select(node => node.consultationKey).Distinct(StringComparer.Ordinal).Count() != roots.Length)
                throw new CommandException("상담 에피소드 ID 또는 대사 소속을 확인하세요.");
            return roots;
        }

        public static ConsultationEpisode BuildEpisode(CodeCaseDocument document, CaseNode root, bool allowEmpty = false, bool allowClues = false)
        {
            CaseNode[] members = CodeCaseConversationGraph.Members(document, root.id);
            if (members.Any(node => node.kind != CaseNodeKind.Dialogue || !node.consultationNode))
                throw new CommandException("상담에는 상담 대사만 연결하세요.");
            var ids = new HashSet<string>(members.Select(node => node.id), StringComparer.Ordinal);
            foreach (CaseLink link in CodeCaseConversationGraph.Links(document))
                if (link != null && ids.Contains(link.to) && link.from != root.id && !ids.Contains(link.from))
                    throw new CommandException("다른 상담의 대사에는 연결할 수 없습니다.");
            string Next(CaseNode source)
            {
                string[] targets = document.links.Where(link => link?.from == source.id).Select(link => link.to).ToArray();
                if (targets.Length > 1 || targets.Any(id => !ids.Contains(id)))
                    throw new CommandException("공통 다음 대사는 같은 상담에서 하나만 연결하세요: " + source.DisplayName);
                return targets.FirstOrDefault() ?? "";
            }
            string entry = Next(root);
            if (members.Length > 0 && string.IsNullOrEmpty(entry) || !allowEmpty && members.Length == 0)
                throw new CommandException("상담 시작 노드에 첫 대사를 연결하세요: " + root.DisplayName);
            var episode = new ConsultationEpisode { id = root.consultationKey, entryLineId = entry, lines = members.Select(node =>
            {
                ConsultationLine line = node.consultationLine?.Copy() ?? new ConsultationLine();
                TerminalConversationStep step = CodeCaseConversationGraph.Step(node);
                if (step.lines.Length != 1 || step.answers.Length != line.ResponseCount)
                    throw new CommandException("상담 대사 또는 응답 분기를 확인하세요: " + node.DisplayName);
                line.id = node.id;
                line.sentence = step.lines[0].text;
                line.speaker = step.lines[0].speaker;
                line.nextLineId = Next(node);
                line.responseRoutes = step.answers.Select((answer, i) =>
                {
                    var route = ConsultationFlow.Route(line, i)?.Copy() ?? new ConsultationResponseRoute();
                    route.nextLineId = answer.nextStepId;
                    route.endConsultation = answer.endConversation;
                    return route;
                }).ToArray();
                if (!allowClues && line.responseRoutes.Any(route => route.ChangesStory))
                    throw new CommandException("무작위 일상 상담에서는 물건 전달과 기억 조건을 설정할 수 없습니다.");
                if (!allowClues && (!string.IsNullOrWhiteSpace(line.keyword) || !string.IsNullOrWhiteSpace(line.fact)))
                    throw new CommandException("일상 상담 에피소드에서는 수사 단서를 생성할 수 없습니다.");
                return line;
            }).ToArray() };
            ConsultationFlow.Validate(episode.lines, episode.entryLineId);
            return episode;
        }

        // Play the draft in a disposable clinic. Skip only the external prerequisites
        // (case, phone call and real-time arrival delay) which are outside this graph.
        public static KernelRuntime Preview(PatientAppointment source, Func<string, string> itemLabel)
        {
            var visit = source.Copy();
            visit.condition = new StoryCondition();
            visit.beforeAssignment = true;
            visit.afterConversation = "";
            visit.arrivalDelaySeconds = 0;
            var preview = ClinicScenario.Create();
            foreach (var wish in visit.wishes) preview.RegisterClinicSupply(wish.itemId, itemLabel(wish.itemId));
            foreach (var group in visit.dialogue.SelectMany(line => line.responseRoutes ?? Array.Empty<ConsultationResponseRoute>())
                .Where(r => r != null && r.exchange != ConsultationExchange.None).GroupBy(r => r.itemId))
            {
                string id = group.Key;
                if (group.First().exchange == ConsultationExchange.Keepsake) preview.RegisterKeepsake(id, itemLabel(id));
                else if (preview.Entity(id) == null) preview.CreateInstance("Item", id, itemLabel(id), false);
            }
            preview.RegisterClinicDay(new ClinicDayPlan { appointments = new[] { visit } });
            preview.ValidateConsultationItems();
            preview.InitializeClinicDay();
            preview.WaitForNextAppointment();
            return preview;
        }

        public static ConsultationEpisode[] BuildPool(CodeCaseDocument document)
        {
            CaseNode[] roots = Roots(document);
            if (roots.Length == 0) throw new CommandException("일상 상담 에피소드를 하나 이상 작성하세요.");
            return roots.Select(root => BuildEpisode(document, root)).ToArray();
        }

        public static PatientAppointment[] BuildAppointments(CodeCaseDocument document, PatientAppointment[] original,
            bool scheduled = false)
        {
            var existing = original.ToDictionary(a => a.id, StringComparer.Ordinal);
            var result = Roots(document).Select(root =>
            {
                if (!existing.TryGetValue(root.consultationKey, out var appointment))
                    appointment = new PatientAppointment { id = root.consultationKey };
                ConsultationEpisode graph = BuildEpisode(document, root, allowEmpty: true, allowClues: true);
                if (!string.IsNullOrEmpty(appointment.episodePoolId) && graph.lines.Length != 0)
                    throw new CommandException("에피소드 모음을 사용하는 상담은 해당 모음에서 대사를 수정하세요.");
                PatientAppointment copy = appointment.Copy();
                copy.dialogue = graph.lines; copy.entryLineId = graph.entryLineId;
                copy.greeting = root.consultationGreeting; copy.farewell = root.consultationFarewell;
                copy.arrivalDelaySeconds = root.consultationArrivalDelaySeconds;
                if (root.visitRules is CaseVisitRules rules)
                {
                    copy.profileId = rules.profileId; copy.patientName = rules.patientName;
                    copy.title = rules.title; copy.description = rules.description;
                    copy.startMinute = rules.startMinute; copy.endMinute = rules.endMinute;
                    copy.condition = rules.condition?.Copy() ?? new StoryCondition();
                    copy.onArrival = rules.onArrival?.Copy() ?? new StoryEffects();
                    copy.onCompleted = rules.onCompleted?.Copy() ?? new StoryEffects();
                    copy.onTimeLimit = rules.onTimeLimit?.Copy() ?? new StoryEffects();
                    copy.securityIntervention = rules.securityIntervention;
                    GuestWish.Validate(rules.wishes);
                    copy.wishes = GuestWish.CopyAll(rules.wishes);
                    copy.coffeeReply = rules.coffeeReply; copy.declineReply = rules.declineReply;
                    copy.secondCupReply = rules.secondCupReply; copy.repeatDeclineReply = rules.repeatDeclineReply;
                }
                if (string.IsNullOrWhiteSpace(copy.profileId) || string.IsNullOrWhiteSpace(copy.patientName))
                    throw new CommandException("상담 손님의 프로필과 이름을 확인하세요. " + copy.id);
                if (!ClinicHours.ContainsBooking(copy.startMinute, copy.BookingEndMinute) ||
                    copy.arrivalDelaySeconds < 0 || double.IsNaN(copy.arrivalDelaySeconds) || double.IsInfinity(copy.arrivalDelaySeconds))
                    throw new CommandException("상담 시간과 입실 대기 시간을 확인하세요. " + copy.id);
                return copy;
            }).ToArray();
            if (scheduled)
            {
                var slots = result.OrderBy(a => a.startMinute).ToArray();
                for (int i = 1; i < slots.Length; i++)
                    if (slots[i - 1].BookingEndMinute > slots[i].startMinute)
                        throw new CommandException("예약 시간이 겹칩니다. " + slots[i - 1].patientName + " / " + slots[i].patientName);
            }
            return result;
        }
    }
}
