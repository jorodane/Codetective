using System.Globalization;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    public enum CaseCardField
    {
        None, Sender, Recipient, Subject, Day, MailBody, Speaker, Dialogue, Choice, Contact, ResponseText, ResponseValue,
        ConsultationChoice, ConsultationChoiceOverflow, ConsultationMotion
    }

    /// <summary>Card text is a direct view of the same authored fields compiled
    /// into the case. No parallel preview string is persisted.</summary>
    public static class CodeCaseCardContent
    {
        public static bool IsLinkedText(CaseCardField field) =>
            field == CaseCardField.MailBody || field == CaseCardField.Dialogue || field == CaseCardField.ResponseText;

        public static string Read(CaseNode node, CaseCardField field, int index = -1)
        {
            switch (field)
            {
                case CaseCardField.Sender: return node.mail?.sender ?? "";
                case CaseCardField.Subject: return node.mail?.subject ?? "";
                case CaseCardField.Day: return (node.mail?.day ?? 1).ToString(CultureInfo.InvariantCulture);
                case CaseCardField.MailBody: return node.mail?.body ?? "";
                case CaseCardField.Speaker: return CodeCaseConversationGraph.PrimaryLine(node)?.speaker ?? "";
                case CaseCardField.Dialogue: return CodeCaseConversationGraph.PrimaryLine(node)?.text ?? "";
                case CaseCardField.Choice: return node.title ?? "";
                case CaseCardField.ResponseText: return node.response?.result?.text ?? "";
                case CaseCardField.ConsultationMotion: return node.consultationLine?.motionId ?? "";
                case CaseCardField.ConsultationChoice:
                    return index >= 0 && index < (node.consultationLine?.ResponseCount ?? 0) ? node.consultationLine.responses[index] : "";
                default: return "";
            }
        }

        public static bool CanWrite(CaseNode node, CaseCardField field, string source, int index = -1)
        {
            if (node == null || source == null) return false;
            switch (field)
            {
                case CaseCardField.Sender:
                case CaseCardField.Subject:
                case CaseCardField.MailBody: return node.kind == CaseNodeKind.Mail;
                case CaseCardField.Day: return node.kind == CaseNodeKind.Mail &&
                    int.TryParse(source, NumberStyles.Integer, CultureInfo.InvariantCulture, out int day) && day > 0;
                case CaseCardField.Speaker:
                case CaseCardField.Dialogue: return node.kind == CaseNodeKind.Dialogue;
                case CaseCardField.Choice: return node.kind == CaseNodeKind.MailChoice;
                case CaseCardField.ResponseText: return node.kind == CaseNodeKind.Response && node.response?.result?.kind == DataKind.Text;
                case CaseCardField.ConsultationMotion: return node.consultationNode && node.kind == CaseNodeKind.Dialogue;
                case CaseCardField.ConsultationChoice:
                    return node.consultationNode && node.kind == CaseNodeKind.Dialogue && index >= 0 &&
                        index < (node.consultationLine?.ResponseCount ?? 0);
                default: return false;
            }
        }

        public static bool Write(CaseNode node, CaseCardField field, string source, int index = -1)
        {
            if (!CanWrite(node, field, source, index)) return false;
            switch (field)
            {
                case CaseCardField.Sender: (node.mail ??= new CaseMail()).sender = source; break;
                case CaseCardField.Subject: (node.mail ??= new CaseMail()).subject = source; break;
                case CaseCardField.Day: (node.mail ??= new CaseMail()).day = int.Parse(source, CultureInfo.InvariantCulture); break;
                case CaseCardField.MailBody: (node.mail ??= new CaseMail()).body = source; break;
                case CaseCardField.Speaker: CodeCaseConversationGraph.EditPrimaryLine(node).speaker = source; break;
                case CaseCardField.Dialogue: CodeCaseConversationGraph.EditPrimaryLine(node).text = source; break;
                case CaseCardField.Choice: node.title = source; break;
                case CaseCardField.ResponseText: node.response.result.text = node.response.result.label = source; break;
                case CaseCardField.ConsultationMotion: (node.consultationLine ??= new ConsultationLine()).motionId = source; break;
                case CaseCardField.ConsultationChoice:
                    node.consultationLine.responses[index] = source; break;
            }
            return true;
        }

        public static string ReplaceVisibleText(string source, CaseCardField field, string edited, int editStart) =>
            IsLinkedText(field) ? ObjectReferenceText.Parse(source).WithText(edited, editStart).ToSource() : edited;
    }
}
