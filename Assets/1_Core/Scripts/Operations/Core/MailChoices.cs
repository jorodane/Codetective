using System;
using System.Linq;

namespace Codetective.Operations
{
    public enum MailChoiceResult { Selected, Approved, Declined }
    [Serializable] public sealed class MailChoice
    {
        public string id;
        public string label, labelKey = "";
        public string conversationId = "";
        public string[] discoveries = Array.Empty<string>();
        public ObservationDefinition[] reports = Array.Empty<ObservationDefinition>();
        public MailChoiceResult result;
        public bool approvesReservation;
        public StoryCondition condition = new StoryCondition();
        public string[] facts = Array.Empty<string>();
        public string[] authorities = Array.Empty<string>();
        public StoryEffects effects = new StoryEffects();
        public MailChoice Copy() => new MailChoice { id = id, label = label, labelKey = labelKey, result = result, approvesReservation = approvesReservation,
            conversationId = conversationId, discoveries = (discoveries ?? Array.Empty<string>()).ToArray(),
            reports = (reports ?? Array.Empty<ObservationDefinition>()).Select(report => report.Copy()).ToArray(),
            condition = condition?.Copy() ?? new StoryCondition(), facts = facts.ToArray(), authorities = authorities.ToArray(), effects = effects?.Copy() ?? new StoryEffects() };
    }

    public sealed partial class KernelRuntime
    {
        public string SelectedMailChoice(string id) => mailProgress.TryGetValue(id, out MailProgress state) ? state.choiceId : null;
        public string MailChoiceLabel(MailChoice choice) => Text(choice.labelKey, choice.label);
        public string SelectedMailChoiceLabel(string id)
        {
            if (!mailProgress.TryGetValue(id, out MailProgress state)) return null;
            MailChoice choice = mail.TryGetValue(id, out StoryMail message) ? message.choices.FirstOrDefault(item => item.id == state.choiceId) : null;
            return choice == null ? state.choiceLabel : MailChoiceLabel(choice);
        }
        public bool IsMailDeclined(string id) => mailProgress.TryGetValue(id, out MailProgress state) && !string.IsNullOrEmpty(state.choiceId) && state.choiceResult == MailChoiceResult.Declined;
        public string MailChoiceDenial(string mailId, string choiceId)
        {
            if (mailId == null || !mail.TryGetValue(mailId, out StoryMail message) || !MailAvailable(message)) return "아직 도착하지 않은 메일입니다.";
            MailChoice choice = message.choices.FirstOrDefault(c => c.id == choiceId);
            if (choice == null) return "존재하지 않는 선택지입니다.";
            if (!IsMailRead(mailId)) return "메일 내용을 먼저 확인하세요.";
            if (!string.IsNullOrEmpty(SelectedMailChoice(mailId))) return "이미 답변한 메일입니다.";
            if (!choice.condition.Matches(this)) return "현재는 선택할 수 없는 응답입니다.";
            if (!string.IsNullOrEmpty(choice.conversationId))
            {
                if (!terminalConversations.TryGetValue(choice.conversationId, out var definition) ||
                    terminalConversationProgress[choice.conversationId].phase != TerminalConversationPhase.Dormant ||
                    !ConversationScheduled(definition) || IsDayEnded)
                    return "현재 연결할 수 없는 대화입니다.";
                string read = definition.requiredMailRead, accepted = definition.requiredMailAccepted, requiredChoice = definition.requiredMailChoice;
                if ((!string.IsNullOrEmpty(read) && !IsMailRead(read)) ||
                    (!string.IsNullOrEmpty(accepted) && !IsMailAccepted(accepted) && (accepted != mailId || choice.result != MailChoiceResult.Approved)) ||
                    (!string.IsNullOrEmpty(requiredChoice) && (read == mailId ? choice.id : SelectedMailChoice(read)) != requiredChoice))
                    return "아직 이 대화의 연결 조건이 충족되지 않았습니다.";
                if (TerminalConversationActive || TerminalIncomingConnectionId != null) return "현재 터미널에서 다른 대화를 처리하고 있습니다.";
            }
            return choice.approvesReservation ? ReservationDenial(mailId, message.reservation) : null;
        }
        public void ChooseMail(string mailId, string choiceId)
        {
            StoryMail message = RequireMail(mailId);
            if (!string.IsNullOrEmpty(SelectedMailChoice(mailId)))
            {
                if (SelectedMailChoice(mailId) == choiceId) return;
                throw new CommandException("이미 답변한 메일입니다.");
            }
            string denial = MailChoiceDenial(mailId, choiceId); if (denial != null) throw new CommandException(denial);
            MailChoice choice = message.choices.First(c => c.id == choiceId);
            choice.effects.Validate(); // No effects or reply state are changed until the booking is valid.
            if (choice.approvesReservation) ConfirmReservation(mailId, message.reservation);
            MailProgress state = mailProgress[mailId];
            state.choiceId = choice.id; state.choiceLabel = MailChoiceLabel(choice); state.choiceResult = choice.result; state.accepted = choice.result == MailChoiceResult.Approved;
            Facts.UnionWith(choice.facts); Authorities.UnionWith(choice.authorities); ApplyStoryEffects(choice.effects);
            foreach (string id in choice.discoveries) Discover(id, "메일 / " + message.subject);
            foreach (ObservationDefinition report in choice.reports) Observe(report);
            if (!string.IsNullOrEmpty(choice.conversationId)) StartTerminalConversation(choice.conversationId);
            CheckCaseOutcomes();
            Report("메일 답변: " + message.subject + " / " + state.choiceLabel); NarrativeUpdated();
        }
        private void ValidateMailChoices(StoryMail message)
        {
            MailChoice[] choices = message.choices ?? Array.Empty<MailChoice>();
            if ((message.requiresAcceptance && choices.Length > 0) || choices.Any(c => c == null || !CommandParser.IsIdentifier(c.id) ||
                (string.IsNullOrWhiteSpace(c.label) && string.IsNullOrWhiteSpace(c.labelKey)) ||
                !Enum.IsDefined(typeof(MailChoiceResult), c.result) || (c.approvesReservation && (message.reservation == null || c.result != MailChoiceResult.Approved))) ||
                choices.Select(c => c.id).Distinct().Count() != choices.Length)
                throw new CommandException("메일 '" + message.id + "': 선택지의 ID/응답/예약 연결을 확인하세요.");
            foreach (MailChoice choice in choices)
            {
                choice.effects?.Validate();
                ValidateMailReports(choice.reports);
                if ((!string.IsNullOrEmpty(choice.conversationId) &&
                    (!terminalConversations.TryGetValue(choice.conversationId, out var conversation) || conversation.connectionMode != TerminalConnectionMode.Outgoing)) ||
                    (choice.discoveries ?? Array.Empty<string>()).Any(id => Entity(id) == null))
                    throw new CommandException("메일 선택지가 참조하는 대화나 자료가 없습니다: " + MailChoiceLabel(choice));
            }
            if (message.HasReservation && (message.reservation == null || message.reservation.day < message.day || !choices.Any(c => c.approvesReservation)))
                throw new CommandException("메일 '" + message.id + "': 예약 문의에는 도착일 이후의 예약 날짜와 승인 선택지가 필요합니다.");
        }
    }
}
