using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    [DisallowMultipleComponent, RequireComponent(typeof(MonitorPage))]
    public sealed class MailMonitorPage : MonoBehaviour, IMonitorPageContent
    {
        private static readonly CultureInfo KoreanDateCulture = CultureInfo.GetCultureInfo("ko-KR");
        [SerializeField] private Mailbox initialMailbox = Mailbox.Kernel;
        private KernelRuntime runtime;
        private Font font;
        private Mailbox mailbox;
        private string selectedId, displayedId;
        private RectTransform list;
        private Text detail, sender, recipient, title, date, feedback;
        private ObjectReferenceTextView bodyLinks;
        private ScrollRect bodyScroll;
        private Button clinicTab, kernelTab, accept, reportButton;
        private CaseReportMonitorView reportView;
        private FinalReportReview returnNotice;
        private string listSignature;
        private RectTransform choiceList;
        private readonly List<Button> choiceButtons = new List<Button>();
        private readonly List<ConsoleGlyph> choiceChecks = new List<ConsoleGlyph>();
        private string choiceSignature;
        private float nextRefresh;
        private const float InboxWidth = 368, InboxHeight = 458, RowHeight = 76;
        private const float DateWidth = 100, ConfirmationWidth = 44, SubjectWidth = InboxWidth - DateWidth - ConfirmationWidth;
        private const float DetailLeft = 418, DetailWidth = 674, BodyTop = 252;
        private bool Interactive => gameObject.activeInHierarchy && (GetComponentInParent<TerminalController>()?.InteractionEnabled ?? true);
        public void Initialize(KernelRuntime value, Font font)
        {
            if (runtime != value) reportView?.Close(false);
            runtime = value; this.font = font;
            if (detail == null) { mailbox = initialMailbox; Build(); }
            Refresh(gameObject.activeInHierarchy);
        }
        private void OnEnable() { if (runtime != null && detail != null) Refresh(true); }
        private void Update()
        {
            if (runtime == null || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.2f; Refresh(true);
        }
        private void Build()
        {
            clinicTab = MonitorWidgets.Button(transform, font, new Vector2(28, -90), new Vector2(178, 44), "상담소 메일", () => ChangeMailbox(Mailbox.Clinic));
            kernelTab = MonitorWidgets.Button(transform, font, new Vector2(218, -90), new Vector2(178, 44), "Kernel 메일", () => ChangeMailbox(Mailbox.Kernel));
            MonitorWidgets.Rule(transform, 406, 90, 2, 538);
            RectTransform headings = MonitorWidgets.Rect("InboxHeadings", transform, new Vector2(28, -140), new Vector2(InboxWidth, 26));
            ListField(headings, 0, DateWidth, 26, "날짜", 20);
            ListField(headings, DateWidth, SubjectWidth, 26, "제목", 20);
            ListField(headings, DateWidth + SubjectWidth, ConfirmationWidth, 26, "확인", 16);
            list = MonitorWidgets.ScrollList("Inbox", "Messages", transform, new Vector2(28, -170), new Vector2(InboxWidth, InboxHeight));
            RectTransform header = MonitorWidgets.Rect("MailHeader", transform, new Vector2(DetailLeft, -90), new Vector2(DetailWidth, 150));
            Image background = header.gameObject.AddComponent<Image>();
            background.color = ConsoleSurface.Panel; background.raycastTarget = false;
            header.gameObject.AddComponent<CrtMeshEffect>();
            MonitorWidgets.Rule(header, 0, 148, DetailWidth, 2);
            sender = HeaderField(header, "보낸 사람", -8, 23);
            recipient = HeaderField(header, "받는 사람", -40, 24);
            title = HeaderField(header, "제목", -72, 26);
            title.color = ConsoleSurface.Mint;
            date = HeaderField(header, "날짜", -104, 22);
            date.color = ConsoleSurface.Muted;
            returnNotice = new FinalReportReview(transform, font, new Vector2(DetailLeft, -BodyTop), DetailWidth, returned: true);
            detail = MonitorWidgets.ScrollText(transform, font, new Vector2(DetailLeft, -BodyTop), new Vector2(DetailWidth, 624 - BodyTop));
            bodyLinks = ObjectReferenceTextView.Attach(detail, (id, label) =>
            {
                if (Interactive) GetComponentInParent<TerminalController>()?.TryInsertObjectReference(id, label);
            });
            bodyScroll = detail.transform.parent.GetComponent<ScrollRect>();
            accept = MonitorWidgets.Button(transform, font, new Vector2(DetailLeft, -578), new Vector2(DetailWidth, 46), "확인", Accept);
            choiceList = MonitorWidgets.ScrollList("MailChoices", "Responses", transform, new Vector2(DetailLeft, -480), new Vector2(DetailWidth, 144));
            feedback = MonitorWidgets.Label(transform, font, new Vector2(28, -648), new Vector2(1064, 36), "", 22);
            reportButton = MonitorWidgets.Button(transform, font, new Vector2(DetailLeft, -578), new Vector2(DetailWidth, 46), "결과물 제출", OpenReport);
            ConsoleTypography.Fit(accept.GetComponentInChildren<Text>(true), 17);
            ConsoleTypography.Fit(reportButton.GetComponentInChildren<Text>(true), 17);
            ConsoleTypography.Fit(feedback, 17);
            feedback.color = ConsoleSurface.Amber;
            reportButton.image.color = MonitorWidgets.SelectedButtonColor;
            returnNotice.DelayUntilVerdict(bodyScroll.transform, accept.transform, choiceList.parent, reportButton.transform);
            reportView = new CaseReportMonitorView(transform, font, () => Interactive, () => Refresh(false));
        }
        private Text ListField(Transform row, float left, float width, float height, string value, int fontSize)
        {
            Text field = MonitorWidgets.Label(row, font, new Vector2(left + 5, 0), new Vector2(width - 10, height), value, fontSize);
            field.alignment = TextAnchor.MiddleCenter;
            field.color = ConsoleSurface.Muted;
            return field;
        }

        private string DisplayDate(int day, bool showWeekday = false) =>
            runtime.DateAt(day, 0).Value.ToString(showWeekday ? "yy.MM.dd (ddd)" : "yy.MM.dd", KoreanDateCulture);

        private Text HeaderField(Transform header, string caption, float top, int fontSize)
        {
            Text label = MonitorWidgets.Label(header, font, new Vector2(12, top), new Vector2(122, 34), caption, 20);
            label.alignment = TextAnchor.MiddleLeft;
            label.color = ConsoleSurface.Muted;
            Text value = MonitorWidgets.Label(header, font, new Vector2(138, top), new Vector2(DetailWidth - 150, 34), "", fontSize);
            value.alignment = TextAnchor.MiddleLeft;
            value.resizeTextForBestFit = true; value.resizeTextMinSize = 16; value.resizeTextMaxSize = fontSize;
            return value;
        }
        private void ChangeMailbox(Mailbox value) { reportView?.Close(false); mailbox = value; selectedId = null; listSignature = null; feedback.text = ""; Refresh(true); }
        public void ShowMailbox(Mailbox value) => ChangeMailbox(value);
        public bool ShowMessage(string id)
        {
            if (runtime == null || string.IsNullOrEmpty(id)) return false;
            StoryMail message = runtime.Inbox(Mailbox.Clinic).Concat(runtime.Inbox(Mailbox.Kernel)).FirstOrDefault(m => m.id == id);
            if (message == null) return false;
            reportView?.Close(false);
            mailbox = message.mailbox; selectedId = id; listSignature = null; feedback.text = ""; Refresh(Interactive);
            return true;
        }
        private void Refresh(bool openFirst)
        {
            if (reportView?.IsOpen == true)
            {
                reportView.Refresh();
                if (reportView.IsOpen) return;
            }
            StoryMail[] messages = runtime.Inbox(mailbox).ToArray();
            if (selectedId != null && !messages.Any(m => m.id == selectedId)) selectedId = null;
            if (selectedId == null && messages.Length > 0) selectedId = messages[0].id;
            if (openFirst && selectedId != null && Interactive && (GetComponentInParent<MonitorPageHost>()?.AutoReadMailAllowed?.Invoke() ?? true)) runtime.ReadMail(selectedId);
            string signature = string.Join("|", messages.Select(m =>
                $"{m.id}:{DisplayDate(m.day)}:{runtime.IsMailRead(m.id)}")) + selectedId;
            if (signature != listSignature)
            {
                listSignature = signature;
                MonitorWidgets.ClearRows(list);
                for (int i = 0; i < messages.Length; i++) AddMessageRow(messages[i], i);
                list.sizeDelta = new Vector2(InboxWidth, Math.Max(InboxHeight, messages.Length * RowHeight));
            }
            clinicTab.image.color = mailbox == Mailbox.Clinic ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
            kernelTab.image.color = mailbox == Mailbox.Kernel ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
            StoryMail selected = messages.FirstOrDefault(m => m.id == selectedId);
            sender.text = string.IsNullOrWhiteSpace(selected?.sender) ? "—" : selected.sender;
            recipient.text = string.IsNullOrWhiteSpace(selected?.recipient) ? (mailbox == Mailbox.Kernel ? "Kernel" : "상담소") : selected.recipient;
            title.text = string.IsNullOrWhiteSpace(selected?.subject) ? "—" : selected.subject;
            date.text = selected != null ? DisplayDate(selected.day, showWeekday: true) : "—";
            string body = selected == null ? "도착한 메일이 없습니다." : selected.body ?? "";
            if (selected != null && runtime.EnclosedDisk(selected.id) is FloppyDisk disk)
                body += $"\n\n[동봉]  {disk.Code}   5.25인치 사건 디스켓\n책상 서랍이나 자료실에서 A 드라이브에 넣을 수 있습니다.";
            if (selected?.HasReservation == true)
            {
                ReservationRequest request = selected.reservation;
                body += "\n\n예약 문의: " + DisplayDate(request.day) + " / " + KernelRuntime.TimeOfDay(request.appointment.startMinute) +
                    " ~ " + KernelRuntime.TimeOfDay(request.appointment.BookingEndMinute) + "\n" + request.appointment.patientName;
            }
            if (selected != null && !string.IsNullOrEmpty(runtime.SelectedMailChoice(selected.id))) body += "\n\n답변: " + runtime.SelectedMailChoiceLabel(selected.id);
            CaseReportView report = selected == null ? null : runtime.ReportForMail(selected.id);
            bool hasReport = report != null && (!report.waiting || report.pageNumber > 1);
            bool english = runtime.DisplayLanguage == "en";
            bool returned = report?.additional == true;
            returnNotice.Show(returned, english, selectedId, Interactive && runtime.IsMailRead(selectedId));
            reportButton.gameObject.SetActive(hasReport);
            if (hasReport)
            {
                reportButton.interactable = Interactive;
                reportButton.GetComponentInChildren<Text>(true).text = ReportCaption(report, english);
            }
            float top = BodyTop + (returned ? FinalReportReview.Height + 8 : 0);
            bodyLinks.Show(ObjectReferenceText.Parse(RefreshChoices(selected, body, hasReport, top)), runtime.CanLinkObject);
            // Retain the last actually opened mail while switching to Kernel to
            // enter its references; background inbox refreshes must not reveal names.
            if (Interactive)
                GetComponentInParent<TerminalController>()?.SetDisplayedReferences("mail", !returnNotice.Pending && selected != null && runtime.IsMailRead(selected.id)
                    ? bodyLinks.DisplayedReferences : Array.Empty<DisplayedObjectReference>());
            if (displayedId != selectedId)
            {
                displayedId = selectedId;
                bodyScroll.StopMovement();
                detail.rectTransform.anchoredPosition = Vector2.zero;
            }
            accept.gameObject.SetActive(selected != null && selected.requiresAcceptance);
            ((RectTransform)accept.transform).anchoredPosition = new Vector2(DetailLeft, hasReport ? -524 : -578);
            if (selected != null)
            {
                accept.interactable = !runtime.IsMailAccepted(selected.id);
                accept.image.color = accept.interactable ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
                accept.GetComponentInChildren<Text>(true).text = runtime.IsMailAccepted(selected.id) ? selected.acceptLabel + " 완료" : selected.acceptLabel;
            }
        }
        private void AddMessageRow(StoryMail message, int index)
        {
            const float height = RowHeight - 6;
            Button button = MonitorWidgets.Button(list, font, new Vector2(0, -index * RowHeight), new Vector2(InboxWidth, height), message.subject, () =>
            {
                if (!Interactive) return;
                selectedId = message.id; runtime.ReadMail(selectedId); feedback.text = ""; Refresh(false);
            });
            button.name = "Mail_" + message.id;
            if (message.id == selectedId) button.image.color = MonitorWidgets.SelectedButtonColor;

            Text subject = button.GetComponentInChildren<Text>(true);
            subject.name = "Subject";
            subject.rectTransform.anchoredPosition = new Vector2(DateWidth + 8, -4);
            subject.rectTransform.sizeDelta = new Vector2(SubjectWidth - 16, height - 8);
            subject.alignment = TextAnchor.MiddleLeft;
            subject.resizeTextForBestFit = true;
            subject.resizeTextMinSize = 16;
            subject.resizeTextMaxSize = 22;
            Text sentDate = ListField(button.transform, 0, DateWidth, height, DisplayDate(message.day), 20);
            sentDate.name = "Date";
            sentDate.resizeTextForBestFit = true;
            sentDate.resizeTextMinSize = 16; sentDate.resizeTextMaxSize = 20;

            if (runtime.IsMailRead(message.id)) AddReadCheck(button.transform, height);
            else
            {
                subject.color = ConsoleSurface.Mint;
                MonitorWidgets.Rule(button.transform, InboxWidth - 26, height / 2 - 4, 8, 8, ConsoleSurface.Amber);
            }
        }

        private static void AddReadCheck(Transform row, float height)
        {
            Vector2 size = MonitorWidgets.CheckmarkSize;
            MonitorWidgets.Checkmark("ReadCheck", row,
                new Vector2(InboxWidth - (ConfirmationWidth + size.x) * 0.5f, (size.y - height) * 0.5f));
        }
        private void Accept()
        {
            if (!Interactive) return;
            try
            {
                StoryMail message = runtime.Inbox(mailbox).FirstOrDefault(item => item.id == selectedId);
                string previousConnection = runtime.TerminalIncomingConnectionId;
                runtime.ReadMail(selectedId);
                runtime.AcceptMail(selectedId);
                if (!string.IsNullOrEmpty(message?.pageOnAccept) &&
                    (GetComponentInParent<MonitorPageHost>()?.TryNavigate(message.pageOnAccept) ?? false)) return;
                string connection = runtime.TerminalIncomingConnectionId;
                feedback.text = connection != null && connection != previousConnection ? "커널에 연결 요청이 도착했습니다." : "확인했습니다.";
                Refresh(false);
            }
            catch (CommandException error) { feedback.text = error.Message; }
        }
        private void OpenReport()
        {
            if (!Interactive) return;
            CaseReportView report = runtime.ReportForMail(selectedId);
            if (report != null) reportView.Open(runtime, report.caseId);
        }

        private static string ReportCaption(CaseReportView report, bool english)
        {
            if (report.personal) return english ? "Personal record" : "개인 기록";
            if (report.waiting) return english ? "Submitted · Review" : "제출 완료 · 기록 열람";
            if (report.completed)
            {
                if (report.additional) return english ? "Final report · Supplement submitted" : "최종 보고서 · 추가 제출 완료";
                return english ? "Case solved · Final report" : "조사 완료 · 최종 보고서";
            }
            if (!report.IsFinal) return english ? "Submit investigation report" : "결과물 제출";
            if (report.additional) return english ? "Final report · Additional submission required" : "최종 보고서 · 추가 제출 (필수)";
            return english ? "Final report" : "최종 보고서";
        }

        private string RefreshChoices(StoryMail selected, string body, bool hasReport, float top)
        {
            MailChoice[] choices = selected?.choices ?? Array.Empty<MailChoice>();
            choiceList.parent.gameObject.SetActive(choices.Length > 0);
            // Stack every active action from the bottom. A single reply should
            // leave the other two rows to the message, even on a returned report.
            float bottom = 624 - (hasReport ? 54 : 0) - (selected?.requiresAcceptance == true ? 54 : 0);
            if (choices.Length > 0)
            {
                float rows = Math.Min(choices.Length, 3) * 48;
                var viewport = (RectTransform)choiceList.parent;
                viewport.anchoredPosition = new Vector2(DetailLeft, rows - bottom);
                viewport.sizeDelta = new Vector2(DetailWidth, rows);
                bottom -= rows + 10;
            }
            bodyScroll.viewport.anchoredPosition = new Vector2(DetailLeft + 12, -top);
            bodyScroll.viewport.sizeDelta = new Vector2(DetailWidth - 12, bottom - top);
            string signature = selected?.id + "|" + string.Join("|", choices.Select(c => c.id));
            if (choiceSignature != signature)
            {
                choiceSignature = signature;
                MonitorWidgets.ClearRows(choiceList);
                choiceButtons.Clear();
                choiceChecks.Clear();
                for (int i = 0; i < choices.Length; i++)
                {
                    string choiceId = choices[i].id;
                    var option = MonitorWidgets.Button(choiceList, font, new Vector2(0, -i * 48), new Vector2(DetailWidth, 42),
                        runtime.MailChoiceLabel(choices[i]), () => Choose(choiceId));
                    var caption = option.GetComponentInChildren<Text>(true);
                    caption.rectTransform.anchoredPosition = new Vector2(42, -4);
                    caption.rectTransform.sizeDelta = new Vector2(DetailWidth - 84, 34);
                    ConsoleTypography.Fit(caption, 16);
                    choiceChecks.Add(ConsoleGlyph.Add(option.transform, ConsoleSymbol.Check, new Vector2(14, -10), 22, ConsoleSurface.Mint));
                    choiceButtons.Add(option);
                }
                choiceList.sizeDelta = new Vector2(DetailWidth, choices.Length * 48);
                choiceList.anchoredPosition = Vector2.zero;
            }
            for (int i = 0; i < choices.Length; i++)
            {
                string denial = runtime.MailChoiceDenial(selected.id, choices[i].id);
                choiceButtons[i].interactable = Interactive && denial == null;
                bool chosen = runtime.SelectedMailChoice(selected.id) == choices[i].id;
                choiceChecks[i].gameObject.SetActive(chosen);
                choiceButtons[i].GetComponentInChildren<Text>(true).text = runtime.MailChoiceLabel(choices[i]) + (chosen ? " [답변 완료]" : "");
                if (string.IsNullOrEmpty(runtime.SelectedMailChoice(selected.id)) && denial != null && runtime.IsMailRead(selected.id))
                {
                    if (choices[i].approvesReservation) body += "\n\n승인 불가: " + denial;
                    else if (!string.IsNullOrEmpty(choices[i].conversationId)) body += "\n\n연결 대기: " + denial;
                }
            }
            return body;
        }
        private void Choose(string choiceId)
        {
            if (!Interactive) return;
            try
            {
                runtime.ChooseMail(selectedId, choiceId);
                StoryMail selected = runtime.Inbox(mailbox).First(m => m.id == selectedId);
                if (!string.IsNullOrEmpty(selected.choices.First(choice => choice.id == choiceId).conversationId) &&
                    (GetComponentInParent<MonitorPageHost>()?.TryNavigate("kernel") ?? false)) return;
                if (selected.HasReservation && runtime.IsMailAccepted(selectedId))
                {
                    MonitorPageHost host = GetComponentInParent<MonitorPageHost>();
                    if (host != null) host.SelectedScheduleDay = selected.reservation.day;
                    feedback.text = "예약을 승인했습니다. 상담소 → 스케쥴에서 확인하세요.";
                }
                else feedback.text = "답변을 기록했습니다: " + runtime.SelectedMailChoiceLabel(selectedId);
                Refresh(false);
            }
            catch (CommandException error) { feedback.text = error.Message; }
        }
    }
}
