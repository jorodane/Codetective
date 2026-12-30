using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Interaction;
using Codetective.Operations;
using Codetective.Terminal;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Gameplay
{
    /// <summary>The person across the desk speaks here. The monitor stores only deliberately collected clues and notes.</summary>
    public sealed class ConsultationOverlay : MonoBehaviour
    {
        private KernelGameController game;
        private InspectionController inspection;
        private DialoguePresentationDefinition presentation;
        private Camera cameraView;
        private Renderer[] terminalParts;
        private RectTransform viewport, bubble, timeGauge, timeGaugeFill;
        private Image elapsedInk;
        private RectTransform speechViewport, speechContent, scrollbarRect;
        private ScrollRect speechScroll;
        private Scrollbar speechScrollbar;
        private Text speaker, sentence, feedback;
        private ObjectReferenceTextView sentenceLinks;
        private string displayedRemark;
        private Button main, clue;
        private Font responseFont;
        private readonly List<Button> responseButtons = new List<Button>();
        private readonly List<Text> responseLabels = new List<Text>();
        private AudioSource audioSource;
        private const float Margin = 16f;
        private const float ScrollbarSpace = 16f;
        private int nextAcknowledgement;
        private float readyAt;
        private bool showingSequence;
        private ConsultationLine displayedLine;
        private bool displayedChoices;
        private float measuredWidth = -1, measuredSpeechHeight, measuredClueHeight;
        private string measuredSentence, measuredClue;
        private string[] measuredResponses = Array.Empty<string>();
        private ConsultationResponseArrangement measuredArrangement;
        private ConsultationResponseLayout measuredLayout;
        public float TopInset => bubble != null && bubble.gameObject.activeSelf && viewport.sizeDelta.y > 0f ? viewport.sizeDelta.y + 2f * Margin : 0f;

        public void Initialize(KernelGameController game, InspectionController inspection, Transform parent, Font font,
            DialoguePresentationDefinition presentation, Camera cameraView, Transform terminalBody)
        {
            this.game = game; this.inspection = inspection; this.presentation = presentation; this.cameraView = cameraView;
            responseFont = font;
            terminalParts = terminalBody != null ? terminalBody.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
            viewport = OverlayWidgets.Rect("PatientSpeechViewport", parent, new Vector2(-Margin, -Margin), new Vector2(560, 216), Vector2.one);
            viewport.gameObject.AddComponent<RectMask2D>();
            bubble = OverlayWidgets.Rect("PatientSpeechBubble", viewport, Vector2.zero, viewport.sizeDelta, Vector2.one);
            Image image = bubble.gameObject.AddComponent<ConsoleSurface>(); image.color = ConsoleSurface.Panel;
            main = bubble.gameObject.AddComponent<Button>(); main.targetGraphic = image;
            main.transition = Selectable.Transition.None;
            main.onClick.AddListener(ClickSpeech);
            BuildTimeGauge();
            speaker = OverlayWidgets.Label(bubble, font, new Vector2(16, -8), new Vector2(640, 26), "", 20);
            speaker.color = ConsoleSurface.Amber;
            ConsoleTypography.Fit(speaker, 16);
            BuildSpeechBody();
            sentence = OverlayWidgets.Label(speechContent, font, Vector2.zero, new Vector2(640, 96), "", 22);
            sentenceLinks = ObjectReferenceTextView.Attach(sentence, (id, label) =>
            {
                if (CanReply) game.InsertConsultationReference(id, label);
            });
            sentence.resizeTextForBestFit = true; sentence.resizeTextMinSize = 16; sentence.resizeTextMaxSize = 22;
            clue = OverlayWidgets.Button(speechContent, font, Vector2.zero, new Vector2(640, 32), "", CollectClue);
            clue.GetComponentInChildren<Text>().color = ConsoleSurface.Amber;
            feedback = OverlayWidgets.Label(bubble, font, Vector2.zero, new Vector2(640, 24), "말풍선을 눌러 응답", 17);
            feedback.color = ConsoleSurface.Muted;
            audioSource = gameObject.AddComponent<AudioSource>(); audioSource.playOnAwake = false; audioSource.spatialBlend = 0;
            Refresh();
        }

        private void BuildSpeechBody()
        {
            speechViewport = OverlayWidgets.Rect("ConsultationContentViewport", bubble, new Vector2(16, -39), Vector2.zero);
            speechViewport.gameObject.AddComponent<Image>().color = new Color(0.08f, 0.1f, 0.085f);
            speechViewport.gameObject.AddComponent<RectMask2D>();
            speechScroll = speechViewport.gameObject.AddComponent<ScrollRect>();
            speechScroll.viewport = speechViewport;
            speechScroll.horizontal = false;
            speechScroll.vertical = true;
            speechScroll.movementType = ScrollRect.MovementType.Clamped;
            speechScroll.inertia = false;
            speechScroll.scrollSensitivity = 34;
            speechContent = OverlayWidgets.Rect("ConsultationContent", speechViewport, Vector2.zero, Vector2.zero);
            speechScroll.content = speechContent;

            scrollbarRect = OverlayWidgets.Rect("ConsultationScrollbar", bubble, Vector2.zero, Vector2.zero);
            scrollbarRect.gameObject.AddComponent<Image>().color = new Color(0.16f, 0.24f, 0.18f);
            speechScrollbar = scrollbarRect.gameObject.AddComponent<Scrollbar>();
            speechScrollbar.direction = Scrollbar.Direction.BottomToTop;
            RectTransform sliding = OverlayWidgets.Rect("Sliding Area", scrollbarRect, Vector2.zero, Vector2.zero);
            sliding.anchorMin = Vector2.zero; sliding.anchorMax = Vector2.one;
            sliding.offsetMin = new Vector2(2, 2); sliding.offsetMax = new Vector2(-2, -2);
            RectTransform handle = OverlayWidgets.Rect("Handle", sliding, Vector2.zero, Vector2.zero);
            handle.anchorMin = Vector2.zero; handle.anchorMax = Vector2.one;
            handle.offsetMin = handle.offsetMax = Vector2.zero;
            Image thumb = handle.gameObject.AddComponent<Image>(); thumb.color = new Color(0.42f, 0.66f, 0.49f);
            speechScrollbar.handleRect = handle; speechScrollbar.targetGraphic = thumb;
            speechScroll.verticalScrollbar = speechScrollbar;
            speechScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            speechScroll.enabled = false;
            scrollbarRect.gameObject.SetActive(false);
        }

        private void SetResponseButtons(ConsultationLine line, int count, bool authored)
        {
            while (responseButtons.Count < count)
            {
                int index = responseButtons.Count;
                Button button = OverlayWidgets.Button(speechContent, responseFont, Vector2.zero, new Vector2(200, 36), "", () => Respond(index));
                button.gameObject.name = "ConsultationResponse" + (index + 1);
                Text label = button.GetComponentInChildren<Text>();
                label.horizontalOverflow = HorizontalWrapMode.Wrap;
                label.resizeTextMinSize = 14;
                label.resizeTextMaxSize = 20;
                responseButtons.Add(button); responseLabels.Add(label);
            }
            for (int i = 0; i < responseButtons.Count; i++)
            {
                bool active = i < count;
                if (responseButtons[i].gameObject.activeSelf != active) responseButtons[i].gameObject.SetActive(active);
                if (!active) continue;
                Text label = responseLabels[i];
                label.resizeTextForBestFit = !authored;
                label.fontSize = authored ? 18 : 20;
                string value = authored ? game.Runtime.ConsultationChoiceCaption(i) : i == 0 ? "음." : "아아.";
                if (label.text != value) label.text = value;
            }
        }

        private void BuildTimeGauge()
        {
            timeGauge = OverlayWidgets.Rect("ConsultationTimeGauge", bubble, Vector2.zero, Vector2.zero);
            timeGauge.anchorMax = Vector2.one;
            timeGauge.offsetMin = new Vector2(0f, -4f);
            timeGauge.offsetMax = Vector2.zero;
            Image track = timeGauge.gameObject.AddComponent<Image>();
            track.color = new Color(0.20f, 0.29f, 0.23f);
            track.raycastTarget = false;

            timeGaugeFill = OverlayWidgets.Rect("Fill", timeGauge, Vector2.zero, Vector2.zero, Vector2.zero);
            timeGaugeFill.anchorMax = Vector2.up;
            timeGaugeFill.offsetMin = timeGaugeFill.offsetMax = Vector2.zero;
            elapsedInk = timeGaugeFill.gameObject.AddComponent<Image>();
            elapsedInk.raycastTarget = false;
            timeGauge.gameObject.SetActive(false);
        }

        private void RefreshTimeGauge(AppointmentProgress visit, double minute)
        {
            // Let an expired visit show a full gauge during its closing line.
            bool visible = visit?.phase == VisitPhase.Talking || (visit?.phase == VisitPhase.Closing && minute >= visit.endMinute);
            timeGauge.gameObject.SetActive(visible);
            if (!visible) return;

            double start = visit.SessionStart;
            double duration = visit.endMinute - start;
            float elapsed = duration > 0d ? Mathf.Clamp01((float)((minute - start) / duration)) : 1f;
            timeGaugeFill.anchorMax = new Vector2(elapsed, 1f);
            elapsedInk.color = Color.Lerp(ConsoleSurface.Mint, ConsoleSurface.Amber, Mathf.InverseLerp(0.75f, 0.9f, elapsed));
        }

        private void LateUpdate()
        {
            if (game == null || bubble == null) return;
            Refresh();
        }
        private static float PreferredHeight(Text text, float width)
        {
            if (text.font == null) return text.fontSize + 4;
            var settings = text.GetGenerationSettings(new Vector2(Mathf.Max(1, width), 0));
            return text.cachedTextGeneratorForLayout.GetPreferredHeight(text.text, settings) / text.pixelsPerUnit;
        }

        private void MeasureChoices(float width, int count, bool hasClue)
        {
            string clueText = hasClue ? clue.GetComponentInChildren<Text>().text : "";
            var arrangement = presentation != null ? presentation.responseArrangement : ConsultationResponseArrangement.Automatic;
            if (measuredLayout != null && Mathf.Approximately(width, measuredWidth) && measuredSentence == sentence.text &&
                measuredClue == clueText && measuredArrangement == arrangement && measuredResponses.Length == count &&
                measuredResponses.Select((text, index) => text == responseLabels[index].text).All(match => match)) return;
            measuredWidth = width; measuredSentence = sentence.text; measuredClue = clueText; measuredArrangement = arrangement;
            measuredResponses = responseLabels.Take(count).Select(label => label.text).ToArray();
            measuredSpeechHeight = Mathf.Max(44, Mathf.Ceil(PreferredHeight(sentence, width)) + 4);
            measuredClueHeight = hasClue ? Mathf.Max(30, Mathf.Ceil(PreferredHeight(clue.GetComponentInChildren<Text>(), width - 12)) + 8) : 0;
            measuredLayout = ConsultationResponseLayout.Arrange(count, width, index => responseLabels[index].preferredWidth,
                (index, cellWidth) => PreferredHeight(responseLabels[index], cellWidth), arrangement);
        }

        private void SetScroll(bool enabled, bool reset)
        {
            bool changed = speechScroll.enabled != enabled;
            if (changed) speechScroll.enabled = enabled;
            if (scrollbarRect.gameObject.activeSelf != enabled) scrollbarRect.gameObject.SetActive(enabled);
            if (reset || changed || !enabled)
            {
                speechScroll.StopMovement();
                speechContent.anchoredPosition = Vector2.zero;
                if (enabled) speechScroll.verticalNormalizedPosition = 1;
            }
        }

        private bool Position(bool showChoices, bool focusPrompt, bool hasClue, bool acknowledgements, int choiceCount, bool resetScroll)
        {
            DialoguePlacement placement = presentation?.placements?.FirstOrDefault(p => p.angleId == game.CurrentView);
            Vector2 preferred = placement != null ? placement.size : new Vector2(560, 216);
            Rect screen = ((RectTransform)viewport.parent).rect;
            if (screen.width <= Margin * 2f || screen.height <= Margin * 2f) return false;
            float width = Mathf.Min(preferred.x, screen.width - Margin * 2f);
            float height = Mathf.Min(preferred.y, screen.height - Margin * 2f);
            float terminalTop = TerminalTop(1f - (width + Margin) / screen.width);
            float available = Mathf.Max(0, (1f - terminalTop) * screen.height - Margin * 2f);
            float innerWidth = Mathf.Max(1, width - 32);
            if (showChoices)
            {
                // An explicit decision can grow up to the terminal-safe area.
                // Beyond that, the speech, clue and all choices remain reachable
                // in one vertical scroll region instead of clipping some answers.
                float contentWidth = Mathf.Max(1, innerWidth - ScrollbarSpace);
                MeasureChoices(contentWidth, choiceCount, hasClue);
                float responsesTop = measuredSpeechHeight + 8 + (hasClue ? measuredClueHeight + 8 : 0);
                float contentHeight = responsesTop + measuredLayout.Height + 6;
                height = Mathf.Min(available, Mathf.Max(height, 39 + contentHeight + 26));
                float header = Mathf.Min(39, height * 0.5f);
                bool showFeedback = height >= 116;
                float bodyHeight = Mathf.Max(0, height - header - (showFeedback ? 26 : 6));
                bool scrollable = contentHeight > bodyHeight + 0.5f;
                viewport.sizeDelta = bubble.sizeDelta = new Vector2(width, height);
                speaker.rectTransform.sizeDelta = new Vector2(innerWidth, Mathf.Max(0, Mathf.Min(26, header - 8)));
                speechViewport.anchoredPosition = new Vector2(16, -header);
                speechViewport.sizeDelta = new Vector2(contentWidth, bodyHeight);
                speechContent.sizeDelta = new Vector2(contentWidth, Mathf.Max(bodyHeight, contentHeight));
                sentence.rectTransform.anchoredPosition = Vector2.zero;
                sentence.rectTransform.sizeDelta = new Vector2(contentWidth, measuredSpeechHeight);
                if (hasClue) Place(clue, new Vector2(0, -measuredSpeechHeight - 8), new Vector2(contentWidth, measuredClueHeight));
                for (int i = 0; i < choiceCount; i++)
                {
                    ConsultationResponseCell cell = measuredLayout.Cells[i];
                    Place(responseButtons[i], new Vector2(cell.X, -responsesTop - cell.Y), new Vector2(cell.Width, cell.Height));
                }
                scrollbarRect.anchoredPosition = new Vector2(16 + contentWidth + 4, -header);
                scrollbarRect.sizeDelta = new Vector2(ScrollbarSpace - 4, bodyHeight);
                SetScroll(scrollable, resetScroll);
                feedback.gameObject.SetActive(showFeedback);
                feedback.alignment = TextAnchor.UpperLeft;
                feedback.rectTransform.anchoredPosition = new Vector2(16, -height + 21);
                feedback.rectTransform.sizeDelta = new Vector2(innerWidth, 20);
                return scrollable;
            }

            viewport.sizeDelta = new Vector2(width, Mathf.Clamp(available, 0f, height));
            // Passive speech retains its existing cropped, top-right layout.
            bubble.sizeDelta = new Vector2(width, height);
            width = innerWidth;
            speaker.rectTransform.sizeDelta = new Vector2(width, 26);
            speechViewport.anchoredPosition = new Vector2(16, -39);
            speechViewport.sizeDelta = speechContent.sizeDelta = new Vector2(width, Mathf.Max(0, height - 39));
            sentence.rectTransform.anchoredPosition = Vector2.zero;
            sentence.rectTransform.sizeDelta = new Vector2(width, Mathf.Max(0, height - (hasClue ? 130 : acknowledgements ? 98 : 66)));
            Place(clue, new Vector2(0, 39 - height + 83), new Vector2(width, 28));
            if (acknowledgements)
                for (int i = 0; i < 2; i++)
                {
                    float buttonWidth = Mathf.Max(1, (width - 10) / 2);
                    Place(responseButtons[i], new Vector2(i * (buttonWidth + 10), 39 + Mathf.Min(0, -height + 52)),
                        new Vector2(buttonWidth, 29));
                }
            SetScroll(false, resetScroll);
            feedback.gameObject.SetActive(true);
            feedback.alignment = focusPrompt ? TextAnchor.MiddleRight : TextAnchor.UpperLeft;
            if (focusPrompt)
            {
                // The lower part of the bubble may be intentionally clipped in
                // other views. Advertise the pending decision on the speaker row.
                float hintWidth = Mathf.Min(188f, width * 0.55f);
                speaker.rectTransform.sizeDelta = new Vector2(width - hintWidth - 8f, 26);
                feedback.rectTransform.anchoredPosition = new Vector2(16 + width - hintWidth, -8);
                feedback.rectTransform.sizeDelta = new Vector2(hintWidth, 26);
            }
            else
            {
                feedback.rectTransform.anchoredPosition = new Vector2(16, -height + 21);
                feedback.rectTransform.sizeDelta = new Vector2(width, 20);
            }
            return false;
        }

        private float TerminalTop(float bubbleLeft)
        {
            float top = 0;
            if (cameraView == null) return top;
            foreach (Renderer part in terminalParts)
            {
                if (part == null || !part.enabled || !part.gameObject.activeInHierarchy) continue;
                Bounds bounds = part.bounds;
                Vector2 min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
                Vector2 max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = bounds.center + Vector3.Scale(bounds.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 point = cameraView.WorldToViewportPoint(corner);
                    if (point.z <= cameraView.nearClipPlane) continue;
                    min = Vector2.Min(min, point); max = Vector2.Max(max, point);
                }
                if (max.x >= bubbleLeft && min.x < 1f && min.y < 1f) top = Mathf.Max(top, max.y);
            }
            return top;
        }

        private void OnDisable()
        {
            if (bubble != null) bubble.gameObject.SetActive(false);
            if (game != null) game.SetConsultationReferences(Array.Empty<DisplayedObjectReference>());
        }
        private static void Place(Button button, Vector2 position, Vector2 size)
        {
            RectTransform rect = (RectTransform)button.transform; rect.anchoredPosition = position; rect.sizeDelta = size;
            button.GetComponentInChildren<Text>().rectTransform.sizeDelta = size - new Vector2(12, 6);
        }
        private void Refresh()
        {
            ConsultationLine line = game.Runtime.CurrentConsultation;
            AppointmentProgress visit = game.Runtime.CurrentAppointment;
            bool sequence = game.Runtime.IsClinicTransitioning;
            bool visible = (line != null || sequence) && !game.IsDateTransitioning && !inspection.PresentingOnTerminal && inspection.Mode != InspectionMode.Menu &&
                !inspection.ModalInputBlocked && (game.Carry == null || game.Carry.HeldItem == null);
            bubble.gameObject.SetActive(visible);
            if (!visible) { game.SetConsultationReferences(Array.Empty<DisplayedObjectReference>()); return; }
            bool hasClue = !sequence && !string.IsNullOrWhiteSpace(line.keyword);
            int choices = sequence ? 0 : line.ResponseCount;
            bool showChoices = choices > 0 && CanChooseInCurrentView;
            bool focusPrompt = choices > 0 && !showChoices;
            bool routine = !string.IsNullOrEmpty(visit?.episodeId);
            bool acknowledgements = !sequence && !routine && choices == 0;
            RefreshTimeGauge(visit, game.Runtime.Minute);
            clue.gameObject.SetActive(hasClue);
            bool resetScroll = !ReferenceEquals(line, displayedLine) || showChoices != displayedChoices;
            displayedLine = line; displayedChoices = showChoices;
            sentence.resizeTextForBestFit = !showChoices;
            SetResponseButtons(line, showChoices ? choices : acknowledgements ? 2 : 0, showChoices);
            if (sequence)
            {
                showingSequence = true;
                speaker.text = visit.phase == VisitPhase.Closing ? "Kernel" : visit.patientName;
                sentenceLinks.Show(new ObjectReferenceText(game.Runtime.VisitPresentationText), game.Runtime.CanLinkObject);
                game.SetConsultationReferences(sentenceLinks.DisplayedReferences);
                Position(false, false, false, false, 0, resetScroll);
                main.interactable = false;
                feedback.text = visit.phase == VisitPhase.Arriving ? "입실 중" : visit.phase == VisitPhase.Departing ? "퇴실 중" : "상담 마무리";
                return;
            }
            if (showingSequence) { showingSequence = false; feedback.text = "말풍선을 눌러 응답"; }
            speaker.text = visit?.patientName ?? line.speaker;
            string remark = game.GuestRemark;
            resetScroll |= displayedRemark != remark;
            displayedRemark = remark;
            sentenceLinks.Show(ObjectReferenceText.Parse(string.IsNullOrEmpty(remark) ? line.sentence :
                remark + "\n\n" + line.sentence), game.Runtime.CanLinkObject);
            game.SetConsultationReferences(sentenceLinks.DisplayedReferences);
            if (hasClue) clue.GetComponentInChildren<Text>().text = "● " + line.keyword + (game.Runtime.RecordedClues.Contains(line.fact) ? "  [기록됨]" : "");
            bool scrollable = Position(showChoices, focusPrompt, hasClue, acknowledgements, choices, resetScroll);
            bool ready = CanReply;
            main.interactable = ready && !showChoices;
            clue.interactable = ready;
            for (int i = 0; i < responseButtons.Count; i++)
                responseButtons[i].interactable = ready && responseButtons[i].gameObject.activeSelf &&
                    (!showChoices || game.Runtime.ConsultationChoiceDenial(i) == null);
            if (showChoices) feedback.text = scrollable ? "응답 " + choices + "개 · 스크롤하여 선택" : "응답을 고르세요.";
            else if (focusPrompt) feedback.text = "선택지 보기 >";
            else if (routine && ready) feedback.text = "말풍선을 눌러 응답";
        }
        private bool CanChooseInCurrentView => game.CurrentView == "overview" || game.CurrentView == "counsel";
        private bool CanReply => Time.unscaledTime >= readyAt && !game.IsViewTransitioning && !inspection.ModalInputBlocked &&
            !inspection.NavigationBlocked && !inspection.PresentingOnTerminal && !game.IsDateTransitioning &&
            !game.Runtime.IsClinicTransitioning && inspection.Mode != InspectionMode.Menu && !game.Runtime.IsDayEnded;

        private void ClickSpeech()
        {
            ConsultationLine line = game.Runtime.CurrentConsultation;
            if (!CanReply || line == null) return;
            if (line.ResponseCount > 0)
            {
                if (!CanChooseInCurrentView) inspection.TryInspectView("counsel");
                return; // The click changes the view, never answers the question.
            }
            Acknowledge(nextAcknowledgement++ % 2);
        }

        private void Respond(int index)
        {
            ConsultationLine line = game.Runtime.CurrentConsultation;
            if (!CanReply || line == null) return;
            if (line.ResponseCount == 0) { Acknowledge(index); return; }
            if (!CanChooseInCurrentView) { ClickSpeech(); return; }
            if (index < 0 || index >= line.ResponseCount) return;
            readyAt = Time.unscaledTime + 0.25f;
            string denial = game.Runtime.ConsultationChoiceDenial(index);
            if (denial != null) { feedback.text = denial; Refresh(); return; }
            feedback.text = line.responses[index];
            game.Runtime.ReplyToConsultationChoice(index); Refresh();
        }
        private void Acknowledge(int index)
        {
            if (!CanReply || game.Runtime.CurrentConsultation?.ResponseCount != 0) return;
            AudioClip clip = presentation != null && index < presentation.acknowledgements.Length ? presentation.acknowledgements[index] : null;
            if (clip != null) audioSource.PlayOneShot(clip);
            readyAt = Time.unscaledTime + Mathf.Max(0.25f, clip != null ? clip.length : 0);
            feedback.text = index == 0 ? "음." : "아아."; game.Runtime.Reply(); Refresh();
        }
        private void CollectClue()
        {
            if (inspection.ModalInputBlocked || inspection.Mode == InspectionMode.Menu) return;
            try { game.Runtime.RecordClue(game.Runtime.ConsultationIndex); feedback.text = "프로필에 단서를 기록했습니다."; }
            catch (CommandException error) { feedback.text = error.Message; }
        }
    }
}
