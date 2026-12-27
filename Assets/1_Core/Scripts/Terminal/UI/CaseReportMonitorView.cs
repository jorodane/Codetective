using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    /// <summary>Mail attachment showing only the current, unlocked report page.</summary>
    internal sealed class CaseReportMonitorView
    {
        private readonly Font font;
        private readonly Func<bool> interactive;
        private readonly Action closed;
        private readonly RectTransform root, questions, materials;
        private readonly Text heading, pageHeading, feedback, questionHeading, materialHeading, review;
        private readonly Button back, clear, submit;
        private readonly HashSet<string> rejected = new HashSet<string>(StringComparer.Ordinal);
        private KernelRuntime runtime;
        private string caseId, pageId, selectedSlot, lastLanguage;
        private int lastRevision = -1;
        private bool lastWaiting;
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
            background.color = new Color(0.025f, 0.052f, 0.039f, 1f);
            root.gameObject.AddComponent<CrtMeshEffect>();
            heading = MonitorWidgets.Label(root, font, new Vector2(12, -4), new Vector2(860, 42), "", 25);
            heading.alignment = TextAnchor.MiddleLeft;
            back = MonitorWidgets.Button(root, font, new Vector2(908, -4), new Vector2(144, 42), "닫기", () =>
            {
                if (interactive()) Close();
            });
            pageHeading = MonitorWidgets.Label(root, font, new Vector2(12, -52), new Vector2(1040, 38), "", 23);
            pageHeading.alignment = TextAnchor.MiddleLeft;
            questionHeading = MonitorWidgets.Label(root, font, new Vector2(12, -96), new Vector2(LeftWidth, 28), "", 20);
            materialHeading = MonitorWidgets.Label(root, font, new Vector2(642, -96), new Vector2(RightWidth, 28), "", 20);
            questions = MonitorWidgets.ScrollList("ReportQuestions", "Questions", root, new Vector2(12, -126), new Vector2(LeftWidth, ListHeight));
            materials = MonitorWidgets.ScrollList("ReportMaterials", "Materials", root, new Vector2(642, -126), new Vector2(RightWidth, ListHeight));
            review = MonitorWidgets.ScrollText(root, font, new Vector2(12, -100), new Vector2(1040, ListHeight + 26));
            review.fontSize = 22;
            feedback = MonitorWidgets.Label(root, font, new Vector2(12, -540), new Vector2(594, 48), "", 20);
            clear = MonitorWidgets.Button(root, font, new Vector2(616, -540), new Vector2(164, 44), "선택 해제", Clear);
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

            heading.text = T("조사 보고서", "INVESTIGATION REPORT") + (string.IsNullOrWhiteSpace(view.title) ? "" : " · " + view.title);
            ButtonText(back, T("닫기", "Close"));
            questionHeading.text = T("질문 / 제출 자료", "QUESTIONS / SUBMISSIONS");
            materialHeading.text = T("확보한 자료", "ACQUIRED DATA");
            ButtonText(clear, T("선택 해제", "Clear"));
            ButtonText(submit, T("이 페이지 제출", "Submit page"));
            bool ready = !view.completed && !view.waiting;
            questions.parent.gameObject.SetActive(ready);
            materials.parent.gameObject.SetActive(ready);
            questionHeading.gameObject.SetActive(ready);
            materialHeading.gameObject.SetActive(ready);
            clear.gameObject.SetActive(ready);
            submit.gameObject.SetActive(ready);
            review.transform.parent.gameObject.SetActive(view.completed);
            if (view.completed)
            {
                pageHeading.text = T("조사 완료 · 모든 페이지가 승인되었습니다.", "CASE CLOSED · All report pages accepted.");
                if (force || newPage || languageChanged)
                {
                    review.text = string.Join("\n\n", runtime.ReviewedAnswers(caseId).Select(row =>
                        "[" + row.Page + "]  " + row.Question + "\n  → " + row.Answer +
                        (string.IsNullOrWhiteSpace(row.Details) ? "" : "\n      " + row.Details)));
                    review.rectTransform.anchoredPosition = Vector2.zero;
                }
                feedback.text = T("제출 자료와 현재까지 확인한 내용입니다.", "Submitted materials and current findings.");
                return;
            }

            if (view.waiting)
            {
                // Remove the previous page's actual rows as well as hiding the
                // lists. Future question data is not requested from the runtime.
                MonitorWidgets.ClearRows(questions);
                MonitorWidgets.ClearRows(materials);
                lastOptions = Array.Empty<(string, string, string)>();
                lastAnswers = Array.Empty<(string, string)>();
                pageHeading.text = T("다음 답안 대기", "Awaiting next checkpoint");
                feedback.text = T("조사를 계속하면 다음 답안이 공개됩니다.", "Continue the investigation to unlock the next page.");
                return;
            }
            if (wasWaiting) feedback.text = "";
            pageHeading.text = view.pageNumber + (string.IsNullOrWhiteSpace(view.pageTitle) ? "" : "   " + view.pageTitle);
            CaseReportData[] data = runtime.CaseReportDataOptions(caseId);
            CaseReportSlotView[] slots = view.questions.SelectMany(question => question.slots).ToArray();
            var options = data.Select(item => (item.id, item.name, item.type)).ToArray();
            var answers = slots.Select(slot => (slot.id, slot.selectedEntityId)).ToArray();
            // The world clock changes Revision too; avoid recreating UI rows while a
            // player is scrolling through an otherwise unchanged set of observations.
            if (!force && !newPage && !languageChanged && lastOptions.SequenceEqual(options) && lastAnswers.SequenceEqual(answers))
            {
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
            for (int i = 0; i < data.Length; i++)
            {
                CaseReportData item = data[i];
                string id = item.id;
                Button row = MonitorWidgets.Button(materials, font, new Vector2(5, -i * 58 - 5), new Vector2(RightWidth - 16, 52),
                    item.name + "  ·  " + item.type, () => Assign(id));
                row.image.color = selectedValue == id ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
                FitRow(row);
            }
            if (data.Length == 0)
                MonitorWidgets.Label(materials, font, new Vector2(8, -8), new Vector2(RightWidth - 24, 60),
                    T("확보한 자료가 없습니다.", "No acquired data."), 22);
            SizeList(materials, RightWidth, data.Length * 58 + 10, materialOffset);
            UpdateButtons(view);
        }

        private void UpdateButtons(CaseReportView view)
        {
            if (view.completed || view.waiting) return;
            CaseReportSlotView[] slots = view.questions.SelectMany(question => question.slots).ToArray();
            clear.interactable = interactive() && slots.Any(slot => slot.id == selectedSlot && !string.IsNullOrEmpty(slot.selectedEntityId));
            submit.interactable = interactive() && slots.All(slot => !string.IsNullOrEmpty(slot.selectedEntityId));
        }

        private static void SizeList(RectTransform list, float width, float height, Vector2 offset)
        {
            float contentHeight = Mathf.Max(ListHeight, height);
            list.sizeDelta = new Vector2(width, contentHeight);
            list.anchoredPosition = new Vector2(0, Mathf.Clamp(offset.y, 0, contentHeight - ListHeight));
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
        }
    }
}
