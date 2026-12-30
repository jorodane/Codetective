using Codetective.Presentation;
using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    internal sealed class ReviewSkip : MonoBehaviour, IPointerClickHandler
    {
        public void OnPointerClick(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left) GetComponent<MotionCue>()?.Finish();
        }
    }

    // The bureau repeats the very same completed checks on a returned final.
    // Only the disposition changes. The original receipt stays on file.
    internal sealed class FinalReportReview
    {
        public const float Height = 68;
        private readonly RectTransform strip;
        private readonly Text[] labels = new Text[3], results = new Text[3];
        private readonly Text verdict;
        private readonly bool returned;
        private readonly Image seal;
        private readonly CanvasGroup[] marks = new CanvasGroup[3];
        private readonly ReportReviewTiming timing = new ReportReviewTiming();
        private CanvasGroup[] delayed;
        private string disposition;
        public bool Pending { get; private set; }

        public FinalReportReview(Transform parent, Font font, Vector2 position, float width, bool returned)
        {
            this.returned = returned;
            strip = MonitorWidgets.Rect("FinalReportReview", parent, position, new Vector2(width, Height));
            strip.gameObject.AddComponent<ReviewSkip>();
            float cellWidth = width / 4;
            for (int i = 0; i < 4; ++i)
            {
                RectTransform cell = MonitorWidgets.Rect(i < 3 ? "Check" : "Verdict", strip,
                    new Vector2(cellWidth * i, 0), new Vector2(cellWidth - 4, Height));
                Image background = cell.gameObject.AddComponent<Image>();
                background.raycastTarget = true;
                background.color = i < 3 ? MonitorWidgets.ButtonColor :
                    returned ? new Color(0.32f, 0.13f, 0.065f) : MonitorWidgets.SelectedButtonColor;
                cell.gameObject.AddComponent<CrtMeshEffect>();
                if (i < 3)
                {
                    labels[i] = Caption(cell, 4, -3, 30, 19);
                    marks[i] = MonitorWidgets.Checkmark("Met", cell, new Vector2(cellWidth / 2 - 38, -41))
                        .gameObject.AddComponent<CanvasGroup>();
                    results[i] = Caption(cell, 18, -33, 30, 20);
                }
                else
                {
                    seal = background;
                    verdict = Caption(cell, 4, 0, Height, 24);
                    if (returned) verdict.color = new Color(1, 0.78f, 0.52f);
                }
            }
            strip.gameObject.SetActive(false);

            Text Caption(Transform parentCell, float x, float y, float height, int size)
            {
                Text text = MonitorWidgets.Label(parentCell, font, new Vector2(x, y), new Vector2(cellWidth - 8 - x, height), "", size);
                text.alignment = TextAnchor.MiddleCenter;
                text.resizeTextForBestFit = true;
                text.resizeTextMinSize = 15;
                text.resizeTextMaxSize = size;
                return text;
            }
        }

        public void DelayUntilVerdict(params Transform[] fields)
        {
            delayed = fields.Select(x => x.GetComponent<CanvasGroup>() ?? x.gameObject.AddComponent<CanvasGroup>()).ToArray();
        }

        private void Reveal(bool show)
        {
            Pending = !show;
            if (delayed == null) return;
            foreach (var group in delayed)
            {
                if (group == null) continue;
                group.alpha = show ? 1 : 0;
                group.interactable = group.blocksRaycasts = show;
            }
        }

        public void Show(bool visible, bool english, string id, bool watching)
        {
            if (timing.Playing != null && (!visible || id != timing.Playing || !PresentationMotion.Enabled))
                strip.GetComponent<MotionCue>()?.Finish();
            strip.gameObject.SetActive(visible);
            if (!visible)
            {
                if (Pending) Reveal(true);
                return;
            }
            labels[0].text = english ? "Circumstances" : "사건 경위 확인";
            labels[1].text = english ? "Parties identified" : "관련 인물 특정";
            labels[2].text = english ? "Evidence review" : "증거 자료 검토";
            foreach (Text result in results) result.text = english ? "Met" : "충족";
            disposition = returned ? (english ? "Report returned" : "보고서 반려") : (english ? "Case solved" : "조사 완료");
            var mode = timing.Show(id, watching && strip.gameObject.activeInHierarchy, PresentationMotion.Enabled);
            switch (mode)
            {
                case ReportReviewTiming.Display.WaitingForReader:
                    Reveal(false);
                    Sample(0);
                    break;
                case ReportReviewTiming.Display.Start:
                    Reveal(false);
                    MotionCue.Play(strip, ReportReviewTiming.VerdictAt(returned), Sample);
                    break;
                case ReportReviewTiming.Display.Complete:
                    if (Pending || verdict.text != disposition) Sample(1);
                    break;
            }
        }

        private void Sample(float t)
        {
            if (strip == null || verdict == null) return;
            float seconds = t * ReportReviewTiming.VerdictAt(returned);
            int checks = ReportReviewTiming.ChecksAt(seconds);
            for (int i = 0; i < marks.Length; i++)
            {
                marks[i].alpha = i < checks ? 1 : 0;
                var tint = results[i].color;
                tint.a = marks[i].alpha;
                results[i].color = tint;
                float age = seconds - ReportReviewTiming.Step * (i + 1);
                marks[i].transform.localScale = Vector3.one * (1 + .24f * PresentationMotion.Strength * (1 - PresentationMotion.Ease(age / .14f)));
            }
            bool done = t >= 1;
            seal.color = !done ? MonitorWidgets.ButtonColor :
                returned ? new Color(.32f, .13f, .065f) : MonitorWidgets.SelectedButtonColor;
            verdict.text = done ? disposition : Mathf.Repeat(seconds, .48f) < .28f ? "|" : "";
            if (done)
            {
                timing.Finish();
                Reveal(true);
            }
        }
    }

    // Leave the last item on display so its text can be scrolled independently.
    internal sealed class ReportMaterialHover : MonoBehaviour, IPointerEnterHandler
    {
        public Action Inspect;
        public void OnPointerEnter(PointerEventData eventData) => Inspect?.Invoke();
    }

    /// <summary>Mail attachment showing only the current, unlocked report page.</summary>
    internal sealed class CaseReportMonitorView
    {
        private readonly Font font;
        private readonly Func<bool> interactive;
        private readonly Action closed;
        private readonly RectTransform root, questions, materials;
        private readonly Text heading, pageHeading, feedback, questionHeading, materialHeading, review, detail;
        private readonly FinalReportReview finalReview;
        private readonly Button back, clear, submit, changeScope;
        private readonly HashSet<string> rejected = new HashSet<string>(StringComparer.Ordinal);
        private KernelRuntime runtime;
        private string caseId, pageId, selectedSlot, lastLanguage;
        private int lastRevision = -1;
        private bool lastWaiting, allCases;
        private string inspected;
        private (string Id, string Name, string Type)[] lastOptions = Array.Empty<(string, string, string)>();
        private (string Id, string Answer)[] lastAnswers = Array.Empty<(string, string)>();

        private const float LeftWidth = 612, RightWidth = 410, ListHeight = 400;

        public CaseReportMonitorView(Transform parent, Font font, Func<bool> interactive, Action closed)
        {
            this.font = font;
            this.interactive = interactive;
            this.closed = closed;
            root = MonitorWidgets.Rect("InvestigationReport", parent, new Vector2(28, -88), new Vector2(1064, 596));
            Image background = root.gameObject.AddComponent<Image>();
            background.color = ConsoleSurface.Panel;
            MonitorWidgets.Rule(root, 12, 49, 1040, 2);
            MonitorWidgets.Rule(root, 12, 532, 1040, 2);
            root.gameObject.AddComponent<CrtMeshEffect>();
            heading = MonitorWidgets.Label(root, font, new Vector2(12, -4), new Vector2(860, 42), "", 25);
            heading.alignment = TextAnchor.MiddleLeft;
            heading.color = ConsoleSurface.Mint;
            heading.resizeTextForBestFit = true;
            heading.resizeTextMinSize = 18;
            heading.resizeTextMaxSize = 25;
            back = MonitorWidgets.Button(root, font, new Vector2(908, -4), new Vector2(144, 42), "닫기", () =>
            {
                if (interactive()) Close();
            });
            pageHeading = MonitorWidgets.Label(root, font, new Vector2(12, -52), new Vector2(1040, 38), "", 23);
            pageHeading.alignment = TextAnchor.MiddleLeft;
            ConsoleTypography.Fit(pageHeading, 17);
            finalReview = new FinalReportReview(root, font, new Vector2(12, -52), 1040, returned: false);
            questionHeading = MonitorWidgets.Label(root, font, new Vector2(12, -96), new Vector2(LeftWidth, 28), "", 20);
            materialHeading = MonitorWidgets.Label(root, font, new Vector2(642, -96), new Vector2(260, 28), "", 20);
            changeScope = MonitorWidgets.Button(root, font, new Vector2(906, -93), new Vector2(146, 31), "전체 보기", () =>
            {
                if (!interactive()) return;
                allCases = !allCases;
                materials.anchoredPosition = Vector2.zero;
                materials.parent.GetComponent<ScrollRect>().StopMovement();
                Refresh(true);
            });
            questionHeading.color = materialHeading.color = ConsoleSurface.Muted;
            changeScope.GetComponentInChildren<Text>(true).fontSize = 18;
            questions = MonitorWidgets.ScrollList("ReportQuestions", "Questions", root, new Vector2(12, -126), new Vector2(LeftWidth, ListHeight));
            materials = MonitorWidgets.ScrollList("ReportMaterials", "Materials", root, new Vector2(642, -126), new Vector2(RightWidth, 270));
            detail = MonitorWidgets.ScrollText(root, font, new Vector2(642, -402), new Vector2(RightWidth, 124));
            detail.transform.parent.name = "ReportMaterialDetail";
            detail.fontSize = 19;
            review = MonitorWidgets.ScrollText(root, font, new Vector2(12, -100), new Vector2(1040, ListHeight + 26));
            review.fontSize = 22;
            feedback = MonitorWidgets.Label(root, font, new Vector2(12, -540), new Vector2(594, 48), "", 20);
            feedback.resizeTextForBestFit = true;
            feedback.resizeTextMinSize = 16;
            feedback.resizeTextMaxSize = 20;
            clear = MonitorWidgets.Button(root, font, new Vector2(616, -540), new Vector2(164, 44), "선택 해제", Clear);
            finalReview.DelayUntilVerdict(review.transform.parent, feedback.transform);
            submit = MonitorWidgets.Button(root, font, new Vector2(790, -540), new Vector2(262, 44), "제출", Submit);
            root.gameObject.SetActive(false);
        }

        public bool IsOpen => root != null && root.gameObject.activeSelf;

        public void Open(KernelRuntime value, string id)
        {
            if (value.GetCaseReport(id) == null) return;
            runtime = value;
            caseId = id;
            pageId = null;
            selectedSlot = null;
            allCases = false;
            inspected = null;
            lastRevision = -1;
            lastWaiting = false;
            rejected.Clear();
            feedback.text = "";
            root.SetAsLastSibling();
            root.gameObject.SetActive(true);
            Refresh(true);
        }

        public void Close(bool notify = true)
        {
            if (!IsOpen) return;
            root.gameObject.SetActive(false);
            runtime = null;
            caseId = pageId = selectedSlot = null;
            if (notify) closed?.Invoke();
        }

        public void Refresh(bool force = false)
        {
            if (!IsOpen || runtime == null) return;
            CaseReportView view = runtime.GetCaseReport(caseId);
            if (view == null) { Close(); return; }
            bool newPage = pageId != view.pageId;
            bool languageChanged = lastLanguage != runtime.DisplayLanguage;
            bool showReview = view.completed && view.IsFinal && !view.additional;
            finalReview.Show(showReview, runtime.DisplayLanguage == "en", caseId, interactive());
            if (!force && !newPage && !languageChanged && lastRevision == runtime.Revision)
            {
                UpdateButtons(view);
                return;
            }
            bool wasWaiting = lastWaiting;
            lastWaiting = view.waiting;
            lastRevision = runtime.Revision;
            lastLanguage = runtime.DisplayLanguage;
            if (newPage)
            {
                pageId = view.pageId;
                selectedSlot = view.questions.SelectMany(question => question.slots).FirstOrDefault()?.id;
                rejected.Clear();
            }

            string form = view.IsFinal ? T("최종 보고서", "FINAL REPORT") : T("조사 보고서", "INVESTIGATION REPORT");
            heading.text = view.personal ? view.title : form + (string.IsNullOrWhiteSpace(view.title) ? "" : " · " + view.title);
            ButtonText(back, T("닫기", "Close"));
            ButtonText(changeScope, allCases ? T("이 사건만", "This case") : T("전체 보기", "Show all"));
            ButtonText(clear, T("선택 해제", "Clear"));
            ButtonText(submit, view.IsFinal ? T("최종 제출", "Submit final") : view.personal ? T("기록 대조", "Check record") : T("이 페이지 제출", "Submit page"));
            bool ready = !view.completed && !view.waiting;
            questions.parent.gameObject.SetActive(ready);
            materials.parent.gameObject.SetActive(ready);
            detail.transform.parent.gameObject.SetActive(ready);
            changeScope.gameObject.SetActive(ready);
            questionHeading.gameObject.SetActive(ready);
            materialHeading.gameObject.SetActive(ready);
            clear.gameObject.SetActive(ready);
            submit.gameObject.SetActive(ready);
            review.transform.parent.gameObject.SetActive(!ready);
            pageHeading.gameObject.SetActive(!showReview);
            if (!ready)
            {
                pageHeading.text = view.waiting ? T("제출 완료", "Submitted") :
                    showReview ? "" : view.personal ? T("기록 대조 완료", "Record verified") : T("추가 제출 완료", "Additional report submitted");
                if (force || newPage || languageChanged)
                {
                    MonitorWidgets.ClearRows(questions);
                    MonitorWidgets.ClearRows(materials);
                    lastOptions = Array.Empty<(string, string, string)>();
                    lastAnswers = Array.Empty<(string, string)>();
                    float top = showReview ? 52 + FinalReportReview.Height + 12 : 100;
                    RectTransform viewport = (RectTransform)review.transform.parent;
                    viewport.anchoredPosition = new Vector2(12, -top);
                    viewport.sizeDelta = new Vector2(1040, 526 - top);
                    viewport.GetComponent<ScrollRect>().StopMovement();
                    string lead = string.IsNullOrWhiteSpace(view.lead) ? "" : view.lead + "\n\n";
                    review.text = lead + string.Join("\n\n", runtime.ReviewedAnswers(caseId).Select(row =>
                        "[" + row.Page + "]  " + row.Question + "\n  → " + row.Answer +
                        (string.IsNullOrWhiteSpace(row.Details) ? "" : "\n      " + row.Details)));
                    review.rectTransform.anchoredPosition = Vector2.zero;
                }
                feedback.text = T("제출 자료와 현재까지 확인한 내용입니다.", "Submitted materials and current findings.");
                return;
            }

            if (wasWaiting) feedback.text = "";
            pageHeading.text = view.IsFinal || view.personal
                ? (view.additional ? T("추가 제출 (필수)   ", "Required supplement   ") : "") + view.pageTitle
                : view.pageNumber + (string.IsNullOrWhiteSpace(view.pageTitle) ? "" : "   " + view.pageTitle);
            CaseReportData[] data = runtime.CaseReportDataOptions(caseId);
            bool hasLocal = data.Any(item => item.inCase);
            bool filter = hasLocal && !allCases;
            changeScope.gameObject.SetActive(hasLocal && data.Any(item => !item.inCase));
            materialHeading.text = filter ? T("이 사건의 자료", "CASE DATA") : T("확보한 자료", "ACQUIRED DATA");
            CaseReportSlotView[] slots = view.questions.SelectMany(question => question.slots).ToArray();
            int filled = slots.Count(slot => !string.IsNullOrEmpty(slot.selectedEntityId));
            questionHeading.text = T("질문 / 제출 자료", "QUESTIONS / SUBMISSIONS") + $"    {filled} / {slots.Length}";
            var options = data.Select(item => (item.id, item.name, item.type)).ToArray();
            var answers = slots.Select(slot => (slot.id, slot.selectedEntityId)).ToArray();
            // The world clock changes Revision too; avoid recreating UI rows while a
            // player is scrolling through an otherwise unchanged set of observations.
            if (!force && !newPage && !languageChanged && lastOptions.SequenceEqual(options) && lastAnswers.SequenceEqual(answers))
            {
                Inspect(inspected);
                UpdateButtons(view);
                return;
            }
            lastOptions = options;
            lastAnswers = answers;
            var names = data.ToDictionary(item => item.id, item => item.name, StringComparer.Ordinal);
            Vector2 questionOffset = newPage ? Vector2.zero : questions.anchoredPosition;
            Vector2 materialOffset = newPage ? Vector2.zero : materials.anchoredPosition;
            MonitorWidgets.ClearRows(questions);
            MonitorWidgets.ClearRows(materials);

            float y = 10;
            if (!slots.Any(slot => slot.id == selectedSlot)) selectedSlot = slots.FirstOrDefault()?.id;
            for (int i = 0; i < view.questions.Length; i++)
            {
                CaseReportQuestionView question = view.questions[i];
                Text prompt = MonitorWidgets.Label(questions, font, new Vector2(8, -y), new Vector2(LeftWidth - 24, 40),
                    (i + 1) + ". " + question.prompt, 22);
                prompt.verticalOverflow = VerticalWrapMode.Overflow;
                float height = Mathf.Max(40, Mathf.Ceil(prompt.preferredHeight) + 8);
                prompt.rectTransform.sizeDelta = new Vector2(LeftWidth - 24, height);
                y += height + 3;

                for (int slotIndex = 0; slotIndex < question.slots.Length; slotIndex++)
                {
                    CaseReportSlotView slot = question.slots[slotIndex];
                    string label = string.IsNullOrEmpty(slot.label) ? T("자료 ", "Data ") + (slotIndex + 1) : slot.label;
                    string answer = string.IsNullOrEmpty(slot.selectedEntityId) ? T("미제출", "Not assigned") :
                        names.TryGetValue(slot.selectedEntityId, out string name) ? name : T("현재 제공되지 않는 자료", "Unavailable data");
                    string slotId = slot.id;
                    Button row = MonitorWidgets.Button(questions, font, new Vector2(8, -y), new Vector2(LeftWidth - 24, 54),
                        (rejected.Contains(slotId) ? "! " : "") + label + "  ·  " + answer, () =>
                        {
                            if (!interactive()) return;
                            selectedSlot = slotId;
                            Refresh(true);
                        });
                    row.image.color = rejected.Contains(slotId) ? new Color(0.25f, 0.13f, 0.10f) :
                        slotId == selectedSlot ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
                    FitRow(row);
                    y += 60;
                }
                y += 8;
            }
            SizeList(questions, LeftWidth, y, questionOffset);

            string selectedValue = slots.FirstOrDefault(slot => slot.id == selectedSlot)?.selectedEntityId;
            Inspect(selectedValue);
            if (filter) data = data.Where(item => item.inCase).ToArray();
            for (int i = 0; i < data.Length; i++)
            {
                CaseReportData item = data[i];
                string id = item.id;
                Button row = MonitorWidgets.Button(materials, font, new Vector2(5, -i * 58 - 5), new Vector2(RightWidth - 16, 52),
                    item.name + "  ·  " + item.type, () => Assign(id));
                row.image.color = selectedValue == id ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
                row.gameObject.AddComponent<ReportMaterialHover>().Inspect = () => Inspect(id);
                FitRow(row);
            }
            if (data.Length == 0)
                MonitorWidgets.Label(materials, font, new Vector2(8, -8), new Vector2(RightWidth - 24, 60),
                    T("확보한 자료가 없습니다.", "No acquired data."), 22);
            SizeList(materials, RightWidth, data.Length * 58 + 10, materialOffset);
            UpdateButtons(view);
        }

        private void Inspect(string id)
        {
            if (runtime == null) return;
            inspected = id;
            string value = T("자료에 마우스를 올리면 확인한 내용이 표시됩니다.", "Point at an item to read your findings.");
            if (!string.IsNullOrEmpty(id))
            {
                string summary = runtime.KnownSummary(id);
                value = runtime.KnownName(id, T("미확인 자료", "Unknown data")) + "\n" + (string.IsNullOrEmpty(summary)
                    ? T("아직 기록된 설명이 없습니다.", "No description recorded yet.") : summary);
            }
            if (detail.text == value) return;
            detail.text = value;
            detail.transform.parent.GetComponent<ScrollRect>().StopMovement();
            detail.rectTransform.anchoredPosition = Vector2.zero;
        }

        private void UpdateButtons(CaseReportView view)
        {
            if (view.completed || view.waiting) return;
            CaseReportSlotView[] slots = view.questions.SelectMany(question => question.slots).ToArray();
            clear.interactable = interactive() && slots.Any(slot => slot.id == selectedSlot && !string.IsNullOrEmpty(slot.selectedEntityId));
            submit.interactable = interactive() && slots.All(slot => !string.IsNullOrEmpty(slot.selectedEntityId));
            submit.image.color = submit.interactable ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
        }

        private static void SizeList(RectTransform list, float width, float height, Vector2 offset)
        {
            float viewport = ((RectTransform)list.parent).rect.height;
            float contentHeight = Mathf.Max(viewport, height);
            list.sizeDelta = new Vector2(width, contentHeight);
            list.anchoredPosition = new Vector2(0, Mathf.Clamp(offset.y, 0, contentHeight - viewport));
        }

        private static void FitRow(Button row)
        {
            Text text = row.GetComponentInChildren<Text>(true);
            text.alignment = TextAnchor.MiddleLeft;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 17;
            text.resizeTextMaxSize = 22;
        }

        private static void ButtonText(Button button, string value) => button.GetComponentInChildren<Text>(true).text = value;
        private string T(string korean, string english) => runtime?.DisplayLanguage == "en" ? english : korean;

        private void Assign(string id)
        {
            if (!interactive() || runtime == null || string.IsNullOrEmpty(selectedSlot)) return;
            if (runtime.SetCaseReportAnswer(caseId, pageId, selectedSlot, id))
            {
                rejected.Remove(selectedSlot);
                feedback.text = "";
                Refresh(true);
            }
        }

        private void Clear() => Assign("");

        private void Submit()
        {
            if (!interactive() || runtime == null) return;
            CaseReportSubmission result = runtime.SubmitCaseReportPage(caseId, pageId);
            rejected.Clear();
            rejected.UnionWith(result.rejectedSlots);
            feedback.text = result.accepted ? T("페이지 제출 완료", "Page accepted") :
                !string.IsNullOrWhiteSpace(result.feedback) ? result.feedback :
                T("제출 자료 또는 확보한 정보가 충분하지 않습니다.", "Check the submitted data and acquired information.");
            if (!result.accepted && rejected.Count > 0) selectedSlot = result.rejectedSlots[0];
            Refresh(true);
            if (!finalReview.Pending) SignalSweep.Run(feedback.transform, .22f, false, !result.accepted);
        }
    }
}
