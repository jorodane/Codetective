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
        private Text speaker, sentence, feedback;
        private ObjectReferenceTextView sentenceLinks;
        private Button main, clue, firstResponse, secondResponse;
        private AudioSource audioSource;
        private const float Margin = 16f;
        private int nextAcknowledgement;
        private float readyAt;
        private bool showingSequence;
        public float TopInset => bubble != null && bubble.gameObject.activeSelf && viewport.sizeDelta.y > 0f ? viewport.sizeDelta.y + 2f * Margin : 0f;

        public void Initialize(KernelGameController game, InspectionController inspection, Transform parent, Font font,
            DialoguePresentationDefinition presentation, Camera cameraView, Transform terminalBody)
        {
            this.game = game; this.inspection = inspection; this.presentation = presentation; this.cameraView = cameraView;
            terminalParts = terminalBody != null ? terminalBody.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
            viewport = OverlayWidgets.Rect("PatientSpeechViewport", parent, new Vector2(-Margin, -Margin), new Vector2(560, 216), Vector2.one);
            viewport.gameObject.AddComponent<RectMask2D>();
            bubble = OverlayWidgets.Rect("PatientSpeechBubble", viewport, Vector2.zero, viewport.sizeDelta, Vector2.one);
            Image image = bubble.gameObject.AddComponent<Image>(); image.color = new Color(0.08f, 0.1f, 0.085f);
            main = bubble.gameObject.AddComponent<Button>(); main.targetGraphic = image;
            main.transition = Selectable.Transition.None;
            main.onClick.AddListener(ClickSpeech);
            BuildTimeGauge();
            speaker = OverlayWidgets.Label(bubble, font, new Vector2(16, -8), new Vector2(640, 26), "", 20);
            sentence = OverlayWidgets.Label(bubble, font, new Vector2(16, -39), new Vector2(640, 96), "", 22);
            sentenceLinks = ObjectReferenceTextView.Attach(sentence, (id, label) =>
            {
                if (CanReply) game.InsertConsultationReference(id, label);
            });
            sentence.resizeTextForBestFit = true; sentence.resizeTextMinSize = 16; sentence.resizeTextMaxSize = 22;
            clue = OverlayWidgets.Button(bubble, font, Vector2.zero, new Vector2(640, 32), "", CollectClue);
            clue.GetComponentInChildren<Text>().color = new Color(1, 0.38f, 0.32f);
            firstResponse = OverlayWidgets.Button(bubble, font, Vector2.zero, new Vector2(310, 36), "음.", () => Respond(0));
            secondResponse = OverlayWidgets.Button(bubble, font, Vector2.zero, new Vector2(310, 36), "아아.", () => Respond(1));
            foreach (Button response in new[] { firstResponse, secondResponse })
            {
                Text label = response.GetComponentInChildren<Text>();
                label.resizeTextForBestFit = true;
                label.resizeTextMinSize = 14;
                label.resizeTextMaxSize = 20;
            }
            feedback = OverlayWidgets.Label(bubble, font, Vector2.zero, new Vector2(640, 24), "말풍선을 눌러 응답", 17);
            audioSource = gameObject.AddComponent<AudioSource>(); audioSource.playOnAwake = false; audioSource.spatialBlend = 0;
            Refresh();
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
            Image fill = timeGaugeFill.gameObject.AddComponent<Image>();
            fill.color = new Color(0.55f, 0.82f, 0.63f);
            fill.raycastTarget = false;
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
        }

        private void LateUpdate()
        {
            if (game == null || bubble == null) return;
            Refresh();
        }
        private void Position(bool showChoices, bool focusPrompt)
        {
            DialoguePlacement placement = presentation != null ? presentation.placements.FirstOrDefault(p => p.angleId == game.CurrentView) : null;
            Vector2 preferred = placement != null ? placement.size : new Vector2(560, 216);
            Rect screen = ((RectTransform)viewport.parent).rect;
            if (screen.width <= Margin * 2f || screen.height <= Margin * 2f) return;
            float width = Mathf.Min(preferred.x, screen.width - Margin * 2f);
            float height = Mathf.Min(preferred.y, screen.height - Margin * 2f);
            float terminalTop = TerminalTop(1f - (width + Margin) / screen.width);
            float available = (1f - terminalTop) * screen.height - Margin * 2f;
            viewport.sizeDelta = new Vector2(width, Mathf.Clamp(available, 0f, height));
            // Passive speech stays cropped above the terminal. Once a player
            // deliberately enters counsel, keep the choice controls in that area.
            if (showChoices) height = viewport.sizeDelta.y;
            bubble.sizeDelta = new Vector2(width, height);
            width -= 32f;
            speaker.rectTransform.sizeDelta = new Vector2(width, 26);
            Place(clue, new Vector2(16, -height + 83), new Vector2(width, 28));
            float choiceInset = showChoices && height < 98f ? 32f : 52f;
            Place(firstResponse, new Vector2(16, Mathf.Min(0f, -height + choiceInset)), new Vector2((width - 10) / 2, 29));
            Place(secondResponse, new Vector2(26 + (width - 10) / 2, Mathf.Min(0f, -height + choiceInset)), new Vector2((width - 10) / 2, 29));
            feedback.gameObject.SetActive(!showChoices || height >= 98f);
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

        private void OnDisable() { if (bubble != null) bubble.gameObject.SetActive(false); }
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
            bubble.gameObject.SetActive(visible); if (!visible) return;
            bool hasClue = !sequence && !string.IsNullOrWhiteSpace(line.keyword);
            int choices = sequence ? 0 : line.ResponseCount;
            bool showChoices = choices > 0 && game.CurrentView == "counsel";
            bool focusPrompt = choices > 0 && !showChoices;
            bool routine = !string.IsNullOrEmpty(visit?.episodeId);
            bool acknowledgements = !sequence && !routine && choices == 0;
            Position(showChoices, focusPrompt);
            RefreshTimeGauge(visit, game.Runtime.Minute);
            clue.gameObject.SetActive(hasClue);
            firstResponse.gameObject.SetActive(acknowledgements || (showChoices && choices >= 1));
            secondResponse.gameObject.SetActive(acknowledgements || (showChoices && choices >= 2));
            float reserved = hasClue ? 130f : acknowledgements || showChoices ? 98f : 66f;
            sentence.rectTransform.sizeDelta = new Vector2(bubble.sizeDelta.x - 32f, Mathf.Max(0f, bubble.sizeDelta.y - reserved));
            if (sequence)
            {
                showingSequence = true;
                speaker.text = visit.phase == VisitPhase.Closing ? "Kernel" : visit.patientName;
                sentenceLinks.Show(new ObjectReferenceText(game.Runtime.VisitPresentationText), game.Runtime.CanLinkObject);
                main.interactable = false;
                feedback.text = visit.phase == VisitPhase.Arriving ? "입실 중" : visit.phase == VisitPhase.Departing ? "퇴실 중" : "상담 마무리";
                return;
            }
            if (showingSequence) { showingSequence = false; feedback.text = "말풍선을 눌러 응답"; }
            speaker.text = visit?.patientName ?? line.speaker;
            sentenceLinks.Show(ObjectReferenceText.Parse(line.sentence), game.Runtime.CanLinkObject);
            if (hasClue) clue.GetComponentInChildren<Text>().text = "● " + line.keyword + (game.Runtime.RecordedClues.Contains(line.fact) ? "  [기록됨]" : "");
            if (firstResponse.gameObject.activeSelf) firstResponse.GetComponentInChildren<Text>().text = choices >= 1 ? line.responses[0] : "음.";
            if (secondResponse.gameObject.activeSelf) secondResponse.GetComponentInChildren<Text>().text = choices >= 2 ? line.responses[1] : "아아.";
            bool ready = CanReply;
            main.interactable = ready && !showChoices;
            firstResponse.interactable = secondResponse.interactable = clue.interactable = ready;
            if (showChoices) feedback.text = "응답을 고르세요.";
            else if (focusPrompt) feedback.text = "선택지 보기 >";
            else if (routine && ready) feedback.text = "말풍선을 눌러 응답";
        }
        private bool CanReply => Time.unscaledTime >= readyAt && !game.IsViewTransitioning && !inspection.ModalInputBlocked &&
            !inspection.NavigationBlocked && !inspection.PresentingOnTerminal && !game.IsDateTransitioning &&
            !game.Runtime.IsClinicTransitioning && inspection.Mode != InspectionMode.Menu && !game.Runtime.IsDayEnded;

        private void ClickSpeech()
        {
            ConsultationLine line = game.Runtime.CurrentConsultation;
            if (!CanReply || line == null) return;
            if (line.ResponseCount > 0)
            {
                if (game.CurrentView != "counsel") inspection.TryInspectView("counsel");
                return; // The click changes the view, never answers the question.
            }
            Acknowledge(nextAcknowledgement++ % 2);
        }

        private void Respond(int index)
        {
            ConsultationLine line = game.Runtime.CurrentConsultation;
            if (!CanReply || line == null) return;
            if (line.ResponseCount == 0) { Acknowledge(index); return; }
            if (game.CurrentView != "counsel") { ClickSpeech(); return; }
            if (index < 0 || index >= line.ResponseCount) return;
            readyAt = Time.unscaledTime + 0.25f;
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
