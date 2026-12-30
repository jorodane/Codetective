using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    public sealed partial class TerminalController
    {
        private long renderedConversationRevision = -1;
        private string renderedConversationLocale;
        private string renderedConsolePage;
        private CommandLocale renderedConversationCommandLocale;
        private bool conversationInputLocked;
        private CrtScreen conversationScreen;
        private ObjectReferenceTextView transcriptLinks;
        private const int TranscriptCharacterLimit = 12000;
        private const string ResponseIndent = " │ ";
        private readonly Dictionary<string, string> responseLayouts = new Dictionary<string, string>(StringComparer.Ordinal);
        private float renderedTranscriptWidth = -1f, responseLayoutWidth = -1f;
        private const float AnswerHeight = 42f, AnswerInset = AnswerHeight + 12f;
        private static readonly Vector2 QuestionPadding = new Vector2(12, 9);
        private RectTransform answerRow, answerChoices, questionPanel;
        private Text answerOptions, answerQuestion;
        private string[] visibleAnswerKeys = Array.Empty<string>();
        private Button[] answerButtons = Array.Empty<Button>();
        private (string conversationId, string stepId) handledInputPrompt;
        private float logBottom, scrollbarBottom, completionBottom;
        private bool consoleVerticalInitialized, completionReferenceFrozen;
        private int laidOutCandidateRows = -1;
        private bool laidOutAnswer;

        private void ResetConversationPresentation()
        {
            renderedConversationRevision = -1; renderedConversationLocale = null; renderedConsolePage = null;
            completionReferenceFrozen = false;
            handledInputPrompt = default;
            contactRevision = -1; conversationInputLocked = false; restoreCommandFocus = false; ClearConversationDisturbance();
        }
        private void ClearConversationDisturbance()
        { if (conversationScreen != null) conversationScreen.SetConversationDisturbance(0); }
        private void SyncConsolePage()
        {
            string key = Runtime.TerminalConsolePageKey;
            if (renderedConsolePage == key) return;
            renderedConsolePage = key;
            completionReferenceFrozen = false;
            SetDisplayedReferences("transcript", Array.Empty<DisplayedObjectReference>());
            visibility.Edit(); explicitCompletionSelection = false; selectedCompletion = 0;
            completions = Array.Empty<TerminalCompletion>();
            completionPanel.SetActive(false);
            input.SetInlinePreview(null);
            LayoutConsoleVertical(0);
            renderedConversationRevision = -1;
            QueueTranscriptScroll(toLatest: true);
        }
        private TerminalTranscript ConversationTranscript() => Runtime.TerminalConsoleTranscript();
        private static int BoundedTranscriptStart(string text)
        {
            int start = Math.Max(0, text.Length - TranscriptCharacterLimit);
            return start > 0 && char.IsLowSurrogate(text[start]) ? start + 1 : start;
        }
        private void DrawTranscript(TerminalTranscript content)
        {
            if (transcriptLinks == null)
                transcriptLinks = ObjectReferenceTextView.Attach(transcript, (id, label) => TryInsertObjectReference(id, label));
            transcriptLinks.SetConsoleTextColor(customForeground);
            TerminalTranscript rendered = FormatTranscript(content);
            int start = BoundedTranscriptStart(rendered.Text);
            if (start > 0) rendered = rendered.Slice(start, rendered.Text.Length - start);
            if (rendered.Text != transcript.text) QueueTranscriptScroll();
            transcriptLinks.ShowTranscript(rendered, Runtime.CanLinkObject);
            renderedTranscriptWidth = transcript.rectTransform.rect.width;
        }

        private TerminalTranscript FormatTranscript(TerminalTranscript transcriptContent) =>
            ObjectReferenceTextView.PadBlocks(IndentResponses(transcriptContent), Runtime.CanLinkObject);

        private TerminalTranscript IndentResponses(TerminalTranscript transcriptContent)
        {
            if (transcriptContent.Responses.Count == 0) return transcriptContent;
            float width = transcript.rectTransform.rect.width;
            if (!Mathf.Approximately(responseLayoutWidth, width) || responseLayouts.Count >= 256)
            { responseLayouts.Clear(); responseLayoutWidth = width; }

            var parts = new List<TerminalTranscript>();
            int offset = 0;
            foreach ((int start, int length) in transcriptContent.Responses)
            {
                if (start > offset) parts.Add(transcriptContent.Slice(offset, start - offset));
                TerminalTranscript linked = transcriptContent.Slice(start, length);
                if (linked.Content.Spans.Count > 0)
                {
                    // Keep linked captions intact; the normal text generator
                    // can wrap them without splitting away their object IDs.
                    parts.Add(new TerminalTranscript(ResponseIndent));
                    parts.Add(linked);
                    offset = start + length;
                    continue;
                }
                string response = transcriptContent.Text.Substring(start, length);
                if (!responseLayouts.TryGetValue(response, out string formatted))
                    responseLayouts.Add(response, formatted = WrapResponse(response, width));
                parts.Add(new TerminalTranscript(formatted));
                offset = start + length;
            }
            if (offset < transcriptContent.Text.Length) parts.Add(transcriptContent.Slice(offset, transcriptContent.Text.Length - offset));
            return TerminalTranscript.Join("", parts);
        }

        private string WrapResponse(string response, float width)
        {
            string text = response.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');
            var settings = transcript.GetGenerationSettings(new Vector2(width, 0));
            TextGenerator layout = transcript.cachedTextGeneratorForLayout;
            float indent = (layout.GetPreferredWidth(ResponseIndent + "X", settings) - layout.GetPreferredWidth("X", settings)) / transcript.pixelsPerUnit;
            settings.generationExtents.x = Mathf.Max(1, width - indent - 2);
            settings.horizontalOverflow = HorizontalWrapMode.Wrap;
            settings.verticalOverflow = VerticalWrapMode.Overflow;
            if (!layout.Populate(text, settings)) return ResponseIndent + text.Replace("\n", "\n" + ResponseIndent);

            var wrapped = new StringBuilder();
            int start = 0;
            foreach (UILineInfo line in layout.lines)
            {
                int next = line.startCharIdx;
                if (next <= start || next >= text.Length) continue;
                wrapped.Append(ResponseIndent).Append(text.Substring(start, next - start).TrimEnd(' ', '\t', '\n')).Append('\n');
                start = next;
            }
            return wrapped.Append(ResponseIndent).Append(text.Substring(start)).ToString();
        }
        private void UpdateConversationPresentation()
        {
            KernelRuntime runtime = session.Runtime;
            bool visible = pageVisible && interactionEnabled && isActiveAndEnabled && Time.timeScale > 0;
            runtime.AdvanceTerminalConversation(Time.deltaTime, visible);
            RefreshConnectionPresentation();
            SyncConsolePage();
            if (conversationInputLocked != CommandInputBlocked)
            {
                if (visible && !CommandInputBlocked && runtime.TerminalConversationActive)
                    restoreCommandFocus = true;
                ApplyInputInteraction(); runtimeRevision = -1;
            }
            if (conversationScreen == null) conversationScreen = GetComponent<CrtScreen>();
            if (conversationScreen != null) conversationScreen.SetConversationDisturbance(visible ? (float)runtime.TerminalDisturbance : 0);
            if (renderedConversationRevision == runtime.TerminalConversationRevision && renderedConversationLocale == runtime.DisplayLanguage && renderedConversationCommandLocale == runtime.Language) return;
            renderedConversationRevision = runtime.TerminalConversationRevision; renderedConversationLocale = runtime.DisplayLanguage; renderedConversationCommandLocale = runtime.Language;
            RefreshAnswerPrompt();
            DrawTranscript(ConversationTranscript());
        }

        private bool CanContinueConversation() => inspectionTools == null && AcceptsInput && isActiveAndEnabled && Time.timeScale > 0f && Runtime.TerminalCanContinueLine;

        private void FocusConversationPrompt()
        {
            string stepId = Runtime.TerminalInputPromptStepId;
            if (stepId == null)
            {
                handledInputPrompt = default;
                return;
            }
            var prompt = (Runtime.TerminalConversationId, stepId);
            EventSystem events = EventSystem.current;
            if (handledInputPrompt == prompt || !AcceptsInput || !isActiveAndEnabled || Time.timeScale <= 0f ||
                !input.isActiveAndEnabled || !input.IsInteractable() || events == null) return;

            // Offer focus once per prompt so clicking elsewhere does not pull it back.
            handledInputPrompt = prompt;
            GameObject selected = events.currentSelectedGameObject;
            bool answerFocused = IsAnswerChoice(selected);
            if (selected != null && selected.activeInHierarchy && selected != input.gameObject && !answerFocused) return;
            if (!Runtime.TerminalAwaitingAnswer)
            {
                if (!input.isFocused && selected != input.gameObject)
                {
                    restoreCommandFocus = false;
                    input.FocusDraft();
                }
                return;
            }
            if (!answerFocused && input.CompletionInput.Text.Length == 0) TryFocusAnswerChoice();
        }

        private bool TryFocusAnswerChoice()
        {
            if (!AcceptsInput || !isActiveAndEnabled || Time.timeScale <= 0f || !Runtime.TerminalAwaitingAnswer ||
                input.IsCompositionProtected || EventSystem.current == null || answerButtons.Length == 0) return false;
            Button first = answerButtons[0];
            if (!first.isActiveAndEnabled || !first.IsInteractable()) return false;
            restoreCommandFocus = false;
            first.Select();
            return true;
        }

        public bool TryContinueConversation()
        {
            if (!CanContinueConversation() || input.IsCompositionProtected || input.CompletionInput.Text.Length != 0 ||
                !Runtime.ContinueTerminalLine()) return false;
            QueueTranscriptScroll(toLatest: true);
            RefreshCommandAction(input.CompletionInput);
            // The Enter that advances the dialogue must not also reach the selected button or input.
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != input.gameObject)
                EventSystem.current.SetSelectedGameObject(null);
            return true;
        }

        private void RefreshAnswerPrompt()
        {
            KernelRuntime runtime = session.Runtime;
            bool waiting = pageVisible && runtime.TerminalAwaitingAnswer;
            if (answerRow == null)
            {
                if (!waiting) return;
                BuildAnswerPrompt();
            }
            if (answerRow.gameObject.activeSelf != waiting)
            {
                if (!waiting) ClearAnswerChoiceFocus();
                answerRow.gameObject.SetActive(waiting);
                if (waiting) SignalSweep.Run(answerRow, .21f, false, true);
                LayoutConsoleVertical(completionPanel.activeSelf ? Math.Min(MaxVisibleCompletionRows, completions.Count) : 0);
            }
            if (waiting)
            {
                answerOptions.text = runtime.TerminalAnswerLabel;
                RefreshAnswerChoices(runtime.TerminalAnswerKeys.ToArray());
                LayoutQuestion(runtime.TerminalQuestion);
            }
        }

        private void EnsureConsoleVerticalLayout()
        {
            if (consoleVerticalInitialized) return;
            consoleVerticalInitialized = true;
            logBottom = TranscriptViewport.offsetMin.y;
            if (transcriptScroll.verticalScrollbar != null)
                scrollbarBottom = ((RectTransform)transcriptScroll.verticalScrollbar.transform).offsetMin.y;
            RectTransform panel = (RectTransform)completionPanel.transform;
            completionBottom = panel.anchoredPosition.y - panel.rect.height;
        }

        private void LayoutConsoleVertical(int rows)
        {
            EnsureConsoleVerticalLayout();
            bool answer = answerRow != null && answerRow.gameObject.activeSelf;
            if (rows == laidOutCandidateRows && answer == laidOutAnswer) return;
            QueueTranscriptScroll();
            laidOutCandidateRows = rows; laidOutAnswer = answer;
            float height = 0;
            if (rows > 0)
            {
                RectTransform last = (RectTransform)completionButtons[rows - 1].transform;
                height = -last.anchoredPosition.y + last.rect.height + 6f;
            }
            float answerInset = answer ? AnswerInset : 0f;
            float inset = answerInset + height;
            RectTransform viewport = TranscriptViewport;
            viewport.offsetMin = new Vector2(viewport.offsetMin.x, logBottom + inset);
            if (transcriptScroll.verticalScrollbar != null)
            {
                var scrollbar = (RectTransform)transcriptScroll.verticalScrollbar.transform;
                scrollbar.offsetMin = new Vector2(scrollbar.offsetMin.x, scrollbarBottom + inset);
            }
            RectTransform panel = (RectTransform)completionPanel.transform;
            panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
            panel.anchoredPosition = new Vector2(panel.anchoredPosition.x, completionBottom + height + answerInset);
        }

        private void PublishVisibleTranscriptReferences()
        {
            // The completion list changes the viewport height. Keep its vocabulary
            // from the uncompressed page until this draft is sent or dismissed.
            if (completionReferenceFrozen || transcriptLinks == null || !pageVisible) return;
            SetDisplayedReferences("transcript", transcriptLinks.VisibleDisplayedReferences);
        }

        private void RefreshAnswerChoices(string[] keys)
        {
            if (visibleAnswerKeys.SequenceEqual(keys)) return;
            visibleAnswerKeys = keys;
            ClearAnswerChoiceFocus();
            MonitorWidgets.ClearRows(answerChoices);
            answerButtons = new Button[keys.Length];
            float maxWidth = answerChoices.rect.width / keys.Length;
            float offset = 0f;
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                float width = Mathf.Min(maxWidth, Mathf.Max(72f, 32f + key.Length * 14f));
                Button choice = MonitorWidgets.Button(answerChoices, answerOptions.font, new Vector2(offset, 0),
                    new Vector2(width - 6f, AnswerHeight), "[" + key + "]", () => PickAnswer(key));
                answerButtons[i] = choice;
                ColorBlock colors = choice.colors;
                // Keep the tint neutral so it doesn't obscure the focus stripe.
                colors.normalColor = new Color(0.88f, 0.88f, 0.88f);
                colors.selectedColor = colors.highlightedColor = Color.white;
                colors.pressedColor = new Color(0.8f, 0.8f, 0.8f);
                choice.colors = colors;
                Text label = choice.GetComponentInChildren<Text>();
                label.resizeTextForBestFit = true;
                label.resizeTextMinSize = 12;
                label.resizeTextMaxSize = label.fontSize;
                offset += width;
            }
            for (int i = 0; i < answerButtons.Length; i++)
            {
                answerButtons[i].navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnLeft = i > 0 ? answerButtons[i - 1] : null,
                    selectOnRight = i + 1 < answerButtons.Length ? answerButtons[i + 1] : null,
                    selectOnDown = input
                };
            }
        }

        private bool IsAnswerChoice(GameObject selected) =>
            selected != null && answerChoices != null && selected.transform.parent == answerChoices;

        private void ClearAnswerChoiceFocus()
        {
            EventSystem events = EventSystem.current;
            if (events != null && IsAnswerChoice(events.currentSelectedGameObject))
                events.SetSelectedGameObject(null);
        }

        private void PickAnswer(string key)
        {
            if (!AcceptsInput || !Runtime.IsTerminalAnswerKey(key) || (input.characterLimit > 0 && key.Length > input.characterLimit)) return;
            input.ReleaseFocus();
            input.ClearDraft();
            input.SetTextWithoutNotify(key);
            input.FocusDraft();
            InputChanged(key);
        }

        private void LayoutQuestion(string text)
        {
            if (answerQuestion.text == text) return;
            answerQuestion.text = text;
            float width = answerRow.rect.width - QuestionPadding.x * 2;
            var settings = answerQuestion.GetGenerationSettings(new Vector2(width, 0));
            float height = answerQuestion.cachedTextGeneratorForLayout.GetPreferredHeight(text, settings) / answerQuestion.pixelsPerUnit;
            // Long authored questions can scroll within the terminal's visible log area.
            float maxHeight = Mathf.Max(44f, TranscriptViewport.rect.height);
            questionPanel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Clamp(Mathf.Ceil(height) + QuestionPadding.y * 2, 44f, maxHeight));
            answerQuestion.rectTransform.anchoredPosition = Vector2.zero;
        }

        private void BuildAnswerPrompt()
        {
            EnsureConsoleVerticalLayout();
            RectTransform field = (RectTransform)input.transform;
            field.SetAsLastSibling();
            Font font = input.textComponent.font;
            float width = field.rect.width;
            Color answerColor = new Color(0.075f, 0.15f, 0.115f);
            answerRow = MonitorWidgets.Rect("TerminalAnswerOptions", field, new Vector2(0, AnswerInset), new Vector2(width, AnswerInset - 4));
            answerRow.gameObject.AddComponent<Image>().color = answerColor;
            answerRow.gameObject.AddComponent<CrtMeshEffect>();
            answerOptions = MonitorWidgets.Label(answerRow, font, new Vector2(12, -4), new Vector2(88, AnswerHeight), "", 22);
            answerOptions.alignment = TextAnchor.MiddleLeft;
            answerChoices = MonitorWidgets.Rect("AnswerChoices", answerRow, new Vector2(102, -4), new Vector2(width - 114, AnswerHeight));

            questionPanel = MonitorWidgets.Rect("TerminalQuestion", answerRow, Vector2.zero, new Vector2(width, 44));
            questionPanel.pivot = Vector2.zero;
            questionPanel.anchoredPosition = Vector2.zero;
            questionPanel.gameObject.AddComponent<Image>().color = Color.Lerp(answerColor, Color.white, 0.085f);
            questionPanel.gameObject.AddComponent<CrtMeshEffect>();
            answerQuestion = MonitorWidgets.ScrollText(questionPanel, font, Vector2.zero, new Vector2(width, 44));
            answerQuestion.fontSize = 22;
            answerQuestion.rectTransform.sizeDelta = Vector2.zero;
            RectTransform viewport = (RectTransform)answerQuestion.transform.parent;
            viewport.anchorMin = Vector2.zero; viewport.anchorMax = Vector2.one;
            viewport.offsetMin = QuestionPadding; viewport.offsetMax = -QuestionPadding;
            viewport.GetComponent<Image>().color = Color.clear;
            answerRow.gameObject.AddComponent<TerminalQuestionHover>().Question = questionPanel.gameObject;
            questionPanel.gameObject.SetActive(false);
            answerRow.gameObject.SetActive(false);
        }
    }

    internal sealed class TerminalQuestionHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public GameObject Question { get; set; }
        public void OnPointerEnter(PointerEventData eventData) => Question.SetActive(true);
        public void OnPointerExit(PointerEventData eventData)
        {
            GameObject next = eventData.pointerCurrentRaycast.gameObject;
            if (next == null || !next.transform.IsChildOf(transform)) Question.SetActive(false);
        }
        private void OnDisable() { if (Question != null) Question.SetActive(false); }
    }
}
