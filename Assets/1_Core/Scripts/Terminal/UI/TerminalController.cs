using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Codetective.Operations;

namespace Codetective.Terminal
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CanvasGroup))]
    public sealed partial class TerminalController : MonoBehaviour
    {
        [SerializeField] private TerminalInputField input;
        [SerializeField] private Text transcript;
        [SerializeField] private ScrollRect transcriptScroll;
        [SerializeField] private GameObject completionPanel;
        [SerializeField] private Text completionHeading;
        [SerializeField] private Button[] completionButtons;
        [SerializeField] private Text[] completionLabels;
        [SerializeField] private bool interactionEnabled = true;

        public bool InteractionEnabled => interactionEnabled;
        public bool PageVisible => pageVisible;
        public KernelRuntime Runtime => session.Runtime;
        public bool IsCompositionProtected => (AcceptsInput && input != null && input.IsCompositionProtected) ||
            (GetComponent<MonitorPageHost>()?.IsCompositionProtected ?? false);
        private bool pageVisible = true;
        private bool restoreCommandFocus;
        private TerminalInspectionView inspectionView;
        private InspectionToolPrompt inspectionTools;
        private (ObjectReferenceText content, int anchor, int caret) originalDraft;
        private int toolRevision;
        private TerminalPhotoView photoView;
        private TerminalRecordingView recordingView;
        private Button commandAction;
        private Text commandActionLabel;
        private ConsoleGlyph commandActionIcon;
        private RectTransform draftCheck;
        private RectTransform[] completionChecks;
        private const float CheckSpace = 34f;
        private bool AcceptsInput => interactionEnabled && pageVisible && !CommandInputBlocked;

        public void SetPageVisible(bool visible)
        {
            if (pageVisible == visible) return;
            pageVisible = visible;
            if (!visible)
            {
                CancelInspectionTools();
                Runtime.CloseInspection();
                if (inspectionView != null) inspectionView.gameObject.SetActive(false);
                Runtime.CloseRecording();
                if (recordingView != null) recordingView.gameObject.SetActive(false);
                Runtime.ClosePhoto();
                if (photoView != null) photoView.gameObject.SetActive(false);
                restoreCommandFocus = false;
                handledInputPrompt = default;
                ClearConversationDisturbance();
            }
            RefreshConnectionPresentation();
            ApplyInputInteraction();
            RefreshAnswerPrompt();
        }

        public void SetInteractionEnabled(bool enabled)
        {
            interactionEnabled = enabled;
            if (!enabled)
            {
                Runtime.ActiveRecording?.Pause();
                restoreCommandFocus = false;
                handledInputPrompt = default;
                ClearConversationDisturbance();
                var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                if (selected != null && selected.transform.IsChildOf(transform))
                    EventSystem.current.SetSelectedGameObject(null);
            }
            var group = GetComponent<CanvasGroup>();
            if (group != null)
            {
                group.interactable = enabled;
                group.blocksRaycasts = enabled;
            }
            ApplyInputInteraction();
        }

        private void ApplyInputInteraction()
        {
            conversationInputLocked = CommandInputBlocked;
            if (!AcceptsInput)
            {
                var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                if (selected == input.gameObject) EventSystem.current.SetSelectedGameObject(null);
                input.ReleaseFocus();
                DismissCompletions();
            }
            input.interactable = AcceptsInput;
            input.readOnly = !AcceptsInput;
            RefreshCommandAction(input.CompletionInput);
        }

        public bool TryFocusCommandInput()
        {
            if (!interactionEnabled || !isActiveAndEnabled) return false;
            MonitorPageHost host = GetComponent<MonitorPageHost>();
            if (host != null && (host.SystemMenuVisible || (host.CurrentPage?.Id != "kernel" && !host.TryNavigate("kernel")))) return false;
            if (!pageVisible) return false;
            if (AcceptsInput)
            {
                handledInputPrompt = (Runtime.TerminalConversationId, Runtime.TerminalInputPromptStepId);
                input.FocusFromEnter();
            }
            else
            {
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
                restoreCommandFocus = true;
            }
            return true;
        }

        public bool TryInsertObjectReference(string id, string label)
        {
            if (!isActiveAndEnabled || !Runtime.CanLinkObject(id)) return false;
            return InsertInDraft(() => input.InsertObjectReference(id, label));
        }

        public bool TryInsertVariableName(string name)
        {
            if (!isActiveAndEnabled || !interactionEnabled || !Runtime.Data.TryGetValue(name, out var slot) || !Runtime.IsPlayerVisible(slot.value)) return false;
            return InsertInDraft(() => input.InsertVariableName(name));
        }

        private bool InsertInDraft(Func<bool> insert)
        {
            if (Runtime.ConsoleOccupied) return false;
            MonitorPageHost host = GetComponent<MonitorPageHost>();
            if (host != null && (host.SystemMenuVisible || (host.CurrentPage?.Id != "kernel" && !host.TryNavigate("kernel")))) return false;
            if (!insert()) return false;
            SignalSweep.Run(input.transform, .16f, false, true);
            if (AcceptsInput) input.FocusDraft();
            return true;
        }

        private void RestoreCommandFocus()
        {
            if (!restoreCommandFocus) return;
            if (!isActiveAndEnabled || !interactionEnabled || !pageVisible)
            { restoreCommandFocus = false; return; }
            EventSystem events = EventSystem.current;
            if (events == null) return;
            // A reply may temporarily disable the field. Restore only the focus
            // owned by the submitted command; let another selected control keep it.
            if (events.currentSelectedGameObject != null && events.currentSelectedGameObject != input.gameObject)
            { restoreCommandFocus = false; return; }
            if (!AcceptsInput || Time.timeScale == 0f) return;
            restoreCommandFocus = false;
            input.FocusDraft();
        }

        private static readonly Color SelectedColor = ConsoleSurface.Active;
        private static readonly Color NormalColor = ConsoleSurface.Key;
        private TerminalSession session = new TerminalSession();
        private int runtimeRevision = -1;
        private int referenceRevision = -1;
        public void SetDisplayedReferences(string source, IReadOnlyList<DisplayedObjectReference> references) => session.SetDisplayedReferences(source, references);
        public void AttachRuntime(KernelRuntime runtime)
        {
            CancelInspectionTools();
            if (inspectionView != null) inspectionView.gameObject.SetActive(false);
            if (photoView != null) photoView.gameObject.SetActive(false);
            if (recordingView != null) recordingView.gameObject.SetActive(false);
            session = new TerminalSession(runtime);
            if (input != null) input.ClearDraft();
            ResetConversationPresentation();
            runtimeRevision = referenceRevision = -1;
            explicitCompletionSelection = false;
            GetComponent<MonitorPageHost>()?.AttachRuntime(runtime);
        }
        private const int MaxVisibleCompletionRows = 2;
        private IReadOnlyList<TerminalCompletion> completions = Array.Empty<TerminalCompletion>();
        private int selectedCompletion;
        private int firstVisibleCompletion;
        private readonly CompletionVisibility visibility = new CompletionVisibility();
        private bool scrollTranscript;
        private bool followTranscript;
        private Vector2 preservedTranscriptPosition;
        private string lastText;
        private int lastCaret = -1;
        private int lastAnchor = -1;
        private bool lastFocus;
        private bool lastComposing;
        private bool explicitCompletionSelection;
        private int completionEscapeFrame = -1;

        private void OnEnable()
        {
            input.LineSubmitted += Submit;
            input.CanSubmitEmptyLine = CanContinueConversation;
            input.CompletionQuery = QueryCompletion;
            input.CompletionApplied += CompletionApplied;
            input.CompletionListRequested += RequestCompletions;
            input.CompletionSelectionMoved += MoveCompletion;
            input.CompletionDismissed += HandleCompletionEscape;
            input.onValueChanged.AddListener(InputChanged);
            for (int i = 0; i < completionButtons.Length; i++)
            {
                int row = i;
                completionButtons[i].onClick.AddListener(() => AcceptVisibleCompletion(row));
            }
        }

        private void Start()
        {
            var canvas = GetComponentInParent<Canvas>();
            if (canvas != null && canvas.worldCamera == null)
                canvas.worldCamera = Camera.main;

            EnsureConsoleVerticalLayout();
            SyncConsolePage();
            ApplyConsoleSettings();
            DrawTranscript(ConversationTranscript());
            completionPanel.SetActive(false);
            LayoutConsoleVertical(0);
            SetInteractionEnabled(interactionEnabled);
        }

        private void OnDisable()
        {
            restoreCommandFocus = false;
            handledInputPrompt = default;
            ClearAnswerChoiceFocus();
            ClearConversationDisturbance();
            input.LineSubmitted -= Submit;
            input.CanSubmitEmptyLine = null;
            input.CompletionQuery = null;
            input.CompletionApplied -= CompletionApplied;
            input.CompletionListRequested -= RequestCompletions;
            input.CompletionSelectionMoved -= MoveCompletion;
            input.CompletionDismissed -= HandleCompletionEscape;
            input.onValueChanged.RemoveListener(InputChanged);
            foreach (var button in completionButtons)
                button.onClick.RemoveAllListeners();
        }

        private void LateUpdate()
        {
            if (inspectionTools != null && (Runtime.ActiveInspection?.Id != inspectionTools.TargetId ||
                Runtime.ActiveInspection.Selected != inspectionTools.PartId || CommandInputBlocked)) CancelInspectionTools();
            if (pageVisible && Runtime.ActiveInspection != null)
            {
                if (photoView != null && photoView.gameObject.activeSelf) photoView.gameObject.SetActive(false);
                if (recordingView != null && recordingView.gameObject.activeSelf) recordingView.gameObject.SetActive(false);
                if (inspectionView == null)
                    inspectionView = TerminalInspectionView.Create(input.transform.parent, transcript.font, this, CloseInspection);
                if (conversationInputLocked != CommandInputBlocked) ApplyInputInteraction();
                inspectionView.Show(Runtime);
                if (inspectionTools != null) RefreshToolInput();
                return;
            }
            if (inspectionView != null && inspectionView.gameObject.activeSelf) inspectionView.gameObject.SetActive(false);
            if (pageVisible && Runtime.ActiveRecording != null)
            {
                if (photoView != null && photoView.gameObject.activeSelf) photoView.gameObject.SetActive(false);
                if (recordingView == null)
                    recordingView = TerminalRecordingView.Create(input.transform.parent, transcript.font, CloseRecording);
                if (!conversationInputLocked) ApplyInputInteraction();
                recordingView.Show(Runtime, interactionEnabled && Time.timeScale > 0 ? Time.unscaledDeltaTime : 0);
                return;
            }
            if (recordingView != null && recordingView.gameObject.activeSelf) recordingView.gameObject.SetActive(false);
            if (pageVisible && Runtime.ActivePhoto != null)
            {
                if (photoView == null)
                    photoView = TerminalPhotoView.Create(input.transform.parent, transcript.font, ClosePhoto);
                if (!conversationInputLocked) ApplyInputInteraction();
                photoView.Show(Runtime, GetComponent<MonitorPageHost>());
                return;
            }
            if (photoView != null && photoView.gameObject.activeSelf) photoView.gameObject.SetActive(false);
            UpdateConversationPresentation();
            FocusConversationPrompt();
            RestoreCommandFocus();
            bool settingsChanged = ApplyConsoleSettings();
            bool runtimeChanged = runtimeRevision != session.Runtime.Revision;
            if (runtimeChanged || settingsChanged || !Mathf.Approximately(renderedTranscriptWidth, transcript.rectTransform.rect.width))
            {
                runtimeRevision = session.Runtime.Revision;
                DrawTranscript(ConversationTranscript());
            }
            ApplyQueuedTranscriptScroll();
            PublishVisibleTranscriptReferences();

            TerminalCompletionInput current = input.CompletionInput;
            RefreshCommandAction(current);
            bool textChanged = current.Text != lastText || current.IsComposing != lastComposing;
            if (runtimeChanged || settingsChanged || textChanged || current.Caret != lastCaret || current.Anchor != lastAnchor ||
                input.isFocused != lastFocus || referenceRevision != session.DisplayedReferenceRevision)
            {
                if (textChanged)
                {
                    visibility.Edit();
                    selectedCompletion = 0;
                    explicitCompletionSelection = false;
                }
                RefreshCompletions(current);
            }
            ApplyQueuedTranscriptScroll();
            PublishVisibleTranscriptReferences();
        }

        private void ApplyQueuedTranscriptScroll()
        {
            if (!scrollTranscript || !pageVisible) return;
            Canvas.ForceUpdateCanvases();
            if (followTranscript)
            {
                transcriptScroll.StopMovement();
                transcriptScroll.verticalNormalizedPosition = 0f;
            }
            else
            {
                float maximum = Mathf.Max(0f, transcriptScroll.content.rect.height - TranscriptViewport.rect.height);
                preservedTranscriptPosition.y = Mathf.Clamp(preservedTranscriptPosition.y, 0f, maximum);
                transcriptScroll.content.anchoredPosition = preservedTranscriptPosition;
            }
            transcriptScroll.Rebuild(CanvasUpdate.PostLayout);
            scrollTranscript = false;
        }

        private void BuildCommandAction()
        {
            var field = (RectTransform)input.transform;
            const float buttonWidth = 108f;
            const float inset = 6f;
            float reservedWidth = buttonWidth + inset;
            commandAction = MonitorWidgets.Button(field, input.textComponent.font, new Vector2(-reservedWidth, -inset),
                new Vector2(buttonWidth, field.rect.height - inset * 2), "CommandAction", ClickCommandAction);
            var buttonRect = (RectTransform)commandAction.transform;
            buttonRect.anchorMin = buttonRect.anchorMax = Vector2.one;
            buttonRect.anchoredPosition = new Vector2(-reservedWidth, -inset);
            commandActionLabel = commandAction.GetComponentInChildren<Text>();
            commandActionIcon = MonitorWidgets.Icon(commandAction, ConsoleSymbol.Send, 20, 14);
            draftCheck = BuildCompletedCheck(field, reservedWidth + 7f);
            input.textComponent.rectTransform.offsetMax -= new Vector2(reservedWidth + CheckSpace, 0);
            if (input.placeholder != null) input.placeholder.rectTransform.offsetMax -= new Vector2(reservedWidth, 0);
        }

        private static RectTransform BuildCompletedCheck(Transform parent, float inset)
        {
            Vector2 size = MonitorWidgets.CheckmarkSize;
            RectTransform check = MonitorWidgets.Checkmark("CompletedCheck", parent, Vector2.zero);
            check.anchorMin = check.anchorMax = new Vector2(1, 0.5f);
            check.anchoredPosition = new Vector2(-inset - size.x, size.y * 0.5f);
            check.gameObject.SetActive(false);
            return check;
        }

        private void RefreshCommandAction(TerminalCompletionInput current)
        {
            bool busy = Runtime.ConsoleOccupied;
            bool next = !busy && inspectionTools == null && current.Text.Length == 0 && !input.IsCompositionProtected && Runtime.TerminalCanContinueLine;
            if (input.placeholder is Text placeholder)
            {
                bool english = Runtime.DisplayLanguage == "en";
                placeholder.text = shownEndedId != null ? "" : busy
                    ? (english ? $"RAM {Runtime.ProgramRamKB} KB   /   {Runtime.ProgramMinutesLeft} min left   /   Reports {Runtime.PendingFieldReportCount}"
                        : $"RAM {Runtime.ProgramRamKB} KB   /   남은 시간 {Runtime.ProgramMinutesLeft}분   /   현장 보고 {Runtime.PendingFieldReportCount}건")
                    : next
                    ? (english ? "Press Enter to continue.." : "Enter를 눌러 다음으로..")
                    : (english ? "Awaiting input.." : "입력 대기중..");
            }
            if (commandAction == null)
            {
                if (!pageVisible) return;
                BuildCommandAction();
            }
            bool enabled = AcceptsInput && isActiveAndEnabled && Time.timeScale > 0f && (next || !string.IsNullOrWhiteSpace(current.Text)) &&
                (inspectionTools == null || inspectionTools.Accepts(input.EncodeReferences(current.Text)));
            commandAction.interactable = enabled;
            commandAction.image.color = enabled ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
            commandActionLabel.text = busy ? $"{Runtime.ProgramPercent}%" : next ? "Next" : "Send";
            // The key has its own dark surface, even when the player chooses
            // a light transcript background and dark text.
            commandActionLabel.color = enabled && next ? ConsoleSurface.Amber : MonitorWidgets.Foreground;
            commandActionIcon.Symbol = busy ? ConsoleSymbol.Clock : next ? ConsoleSymbol.Resume : ConsoleSymbol.Send;
            commandActionIcon.color = busy || (next && enabled) ? ConsoleSurface.Amber :
                enabled ? ConsoleSurface.Mint : Color.Lerp(ConsoleSurface.Key, ConsoleSurface.Muted, 0.7f);
        }

        private void ClickCommandAction()
        {
            if (!AcceptsInput || !isActiveAndEnabled || Time.timeScale <= 0f) return;
            string visibleDraft = input.CompletionInput.Text;
            if (visibleDraft.Length == 0) { TryContinueConversation(); return; }
            if (string.IsNullOrWhiteSpace(visibleDraft)) return;

            // Commit any remaining IME text and cancel a queued keyboard submit before sending the draft.
            input.ReleaseFocus();
            Submit(input.text);
        }

        private void Submit(string line)
        {
            if (!AcceptsInput) return;
            if (line == "") { TryContinueConversation(); return; }
            if (string.IsNullOrWhiteSpace(line)) return;

            if (inspectionTools != null)
            {
                var prompt = inspectionTools;
                string command = input.EncodeReferences(line);
                var result = Runtime.UseInspectionTool(prompt, command, line);
                if (result.Success || prompt.Accepts(command)) CancelInspectionTools();
                else input.FocusDraft();
                if (!result.Success) inspectionView.ShowError(result.Message);
                return;
            }

            restoreCommandFocus = true;
            SignalSweep.Run(input.transform, .13f);
            session.ExecuteLinkedInput(input.EncodeReferences(line), line);
            SignalSweep.Run(TranscriptViewport, .14f, true);
            completionReferenceFrozen = false;
            input.ClearDraft();
            SyncConsolePage();
            ApplyConsoleSettings();
            RefreshConnectionPresentation();
            RefreshAnswerPrompt();
            DrawTranscript(ConversationTranscript());
            ApplyInputInteraction();
            RestoreCommandFocus();
            visibility.Edit();
            explicitCompletionSelection = false;
            RefreshCompletions();
        }

        private void QueueTranscriptScroll(bool toLatest = false)
        {
            if (toLatest) followTranscript = true;
            else if (!scrollTranscript)
            {
                RectTransform content = transcriptScroll.content;
                preservedTranscriptPosition = content.anchoredPosition;
                followTranscript = TerminalHistory.ShouldFollowLatest(content.rect.height, TranscriptViewport.rect.height, preservedTranscriptPosition.y);
            }
            scrollTranscript = true;
        }

        private RectTransform TranscriptViewport => transcriptScroll.viewport != null ?
            transcriptScroll.viewport : (RectTransform)transcriptScroll.transform;

        private void InputChanged(string value)
        {
            // Deselect commits the composition before selecting a completion button.
            // Preserve the visible choices until that button's click can be delivered.
            if (input.IsLosingFocus)
                return;
            RefreshCommandAction(input.CompletionInput);
            visibility.Edit();
            selectedCompletion = 0;
            explicitCompletionSelection = false;
            RefreshCompletions();
        }

        private void RefreshCompletions(bool showEmpty = false)
        {
            RefreshCompletions(input.CompletionInput, showEmpty);
        }

        private void RefreshCompletions(TerminalCompletionInput current, bool showEmpty = false)
        {
            if (showEmpty) visibility.Open();
            TerminalCompletion? previousSelection = explicitCompletionSelection && selectedCompletion >= 0 && selectedCompletion < completions.Count
                ? completions[selectedCompletion] : (TerminalCompletion?)null;
            lastText = current.Text;
            lastCaret = current.Caret;
            lastAnchor = current.Anchor;
            lastFocus = input.isFocused;
            lastComposing = current.IsComposing;

            // Pointer-down selects the candidate button before its click is delivered.
            // Keep the candidates alive until pointer-up can apply that choice.
            if (!lastFocus && EventSystem.current != null)
            {
                var selected = EventSystem.current.currentSelectedGameObject;
                foreach (var button in completionButtons)
                {
                    if (selected == button.gameObject)
                        return;
                }
            }

            bool choosingTool = inspectionTools != null;
            bool selectedInput = choosingTool && EventSystem.current != null && EventSystem.current.currentSelectedGameObject == input.gameObject;
            bool show = visibility.ShouldShow(current, lastFocus || selectedInput, AcceptsInput);
            if (show && !choosingTool && !completionReferenceFrozen && !completionPanel.activeSelf)
            {
                if (!CanvasUpdateRegistry.IsRebuildingLayout() && !CanvasUpdateRegistry.IsRebuildingGraphics()) ApplyQueuedTranscriptScroll();
                PublishVisibleTranscriptReferences();
            }
            referenceRevision = session.DisplayedReferenceRevision;
            string command = input.EncodeReferences(current.Text);
            if (draftCheck != null)
                draftCheck.gameObject.SetActive(AcceptsInput && !current.IsComposing && session.IsCompletedLinkedCommand(command));
            completions = !show ? Array.Empty<TerminalCompletion>() :
                choosingTool ? inspectionTools.Complete(command, current.IsComposing)
                    .Select(c => new TerminalCompletion(c.Label, c.Replacement, c.PreviouslyCompleted)).ToArray() :
                session.Complete(command, current.IsComposing, linkObjects: true);
            // A fully typed substitution still wins, but must not hide the
            // explicit object alternative bearing exactly the same caption.
            if (completions.Any(candidate => candidate.ReplacementText == command))
            {
                var alternatives = completions.Where(candidate => candidate.DisplayedReference.HasValue &&
                    (DisplayCompletion(candidate).Text == current.Text || DisplayCompletion(candidate).Text == current.Text + ".")).ToArray();
                completions = alternatives.Length == 0 ? Array.Empty<TerminalCompletion>() :
                    completions.Where(candidate => candidate.ReplacementText == command).Concat(alternatives).ToArray();
            }
            selectedCompletion = 0;
            if (previousSelection.HasValue)
                for (int i = 0; i < completions.Count; i++)
                    if (completions[i].ReplacementText == previousSelection.Value.ReplacementText &&
                        Nullable.Equals(completions[i].DisplayedReference, previousSelection.Value.DisplayedReference)) { selectedCompletion = i; break; }
            selectedCompletion = Mathf.Clamp(selectedCompletion, 0, Mathf.Max(0, completions.Count - 1));
            DrawCompletions();
        }

        private void DrawCompletions()
        {
            int visibleRows = Math.Min(MaxVisibleCompletionRows, completionButtons.Length);
            int rows = Math.Min(visibleRows, completions.Count);
            if (rows > 0) completionReferenceFrozen = true;
            else if (input.CompletionInput.Text.Length == 0) completionReferenceFrozen = false;
            bool openingList = rows > 0 && !completionPanel.activeSelf;
            completionPanel.SetActive(rows > 0);
            if (openingList) SignalSweep.Run(completionPanel.transform, .13f, true);
            LayoutConsoleVertical(rows);
            for (int row = visibleRows; row < completionButtons.Length; row++) completionButtons[row].gameObject.SetActive(false);
            input.SetInlinePreview(completions.Count > 0 ? DisplayCompletion(completions[selectedCompletion]) : (InlineCompletion?)null);
            if (completions.Count == 0)
                return;

            if (completionChecks == null)
            {
                completionChecks = new RectTransform[visibleRows];
                for (int row = 0; row < visibleRows; row++)
                {
                    completionChecks[row] = BuildCompletedCheck(completionButtons[row].transform, 12f);
                    completionLabels[row].rectTransform.offsetMax -= new Vector2(CheckSpace, 0);
                }
            }
            firstVisibleCompletion = Mathf.Clamp(selectedCompletion - visibleRows + 1, 0,
                Mathf.Max(0, completions.Count - visibleRows));
            completionHeading.text = (session.Runtime.Language == CommandLocale.Korean ? "권한 목록  " : "COMMANDS  ") + $"{selectedCompletion + 1}/{completions.Count}";
            for (int row = 0; row < visibleRows; row++)
            {
                int index = firstVisibleCompletion + row;
                completionButtons[row].gameObject.SetActive(index < completions.Count);
                if (index >= completions.Count)
                    continue;
                completionLabels[row].text = completions[index].DisplayText;
                completionChecks[row].gameObject.SetActive(completions[index].PreviouslyCompleted);
                if (index == selectedCompletion && completionButtons[row].image.color != SelectedColor)
                    SignalSweep.Run(completionButtons[row].transform, .105f);
                completionButtons[row].image.color = index == selectedCompletion ? SelectedColor : NormalColor;
            }
        }

        private void MoveCompletion(int direction)
        {
            if (completions.Count == 0 || !completionPanel.activeInHierarchy)
            {
                if (direction < 0 && TryFocusAnswerChoice()) return;
                RefreshCompletions(showEmpty: true);
                return;
            }
            selectedCompletion = (selectedCompletion + direction + completions.Count) % completions.Count;
            explicitCompletionSelection = true;
            DrawCompletions();
        }

        private InlineCompletion? QueryCompletion(TerminalCompletionInput current)
        {
            if (current.Text != lastText || current.IsComposing != lastComposing)
            {
                visibility.Edit();
                selectedCompletion = 0;
                explicitCompletionSelection = false;
            }
            RefreshCompletions(current);
            if (completions.Count == 0) return null;
            TerminalCompletion selected = completions[selectedCompletion];
            InlineCompletion completion = DisplayCompletion(selected);
            return !explicitCompletionSelection && selected.DisplayedReference.HasValue ? completion.PreferExactSubmission() : completion;
        }

        private InlineCompletion DisplayCompletion(TerminalCompletion completion) => input.DecodeCompletion(completion.ReplacementText,
            id => Runtime.CanLinkObject(id) ? completion.DisplayedReference is DisplayedObjectReference reference && reference.Id == id
                ? reference.Label : inspectionTools != null ? Runtime.KnownName(id, Runtime.ObjectName(id)) : Runtime.ObjectName(id) : null);

        private void RequestCompletions() { explicitCompletionSelection = true; visibility.Open(); RefreshCompletions(); }

        private void CompletionApplied()
        {
            if (inspectionTools != null) RefreshCommandAction(input.CompletionInput);
            visibility.Edit();
            selectedCompletion = 0;
            explicitCompletionSelection = false;
            RefreshCompletions();
        }

        private void AcceptVisibleCompletion(int row)
        {
            int index = firstVisibleCompletion + row;
            if (index >= completions.Count)
                return;
            selectedCompletion = index;
            input.AcceptCompletion(DisplayCompletion(completions[index]));
        }

        private void HandleCompletionEscape() => TryDismissCompletions();

        public bool TryDismissCompletions()
        {
            // The input module and the camera both receive the same Escape press.
            if (completionEscapeFrame == Time.frameCount) return true;
            if (!AcceptsInput || !isActiveAndEnabled || !completionPanel.activeInHierarchy || completions.Count == 0)
                return false;
            completionEscapeFrame = Time.frameCount;
            DismissCompletions();
            return true;
        }

        internal bool BeginInspectionTools(InspectionToolPrompt prompt)
        {
            if (prompt == null || inspectionTools != null || !interactionEnabled || !pageVisible) return false;
            inspectionTools = prompt;
            if (CommandInputBlocked) { inspectionTools = null; return false; }

            // Use the normal input, IME and two-row permission list. An unfinished
            // command (including its reference spans and caret) is only borrowed.
            originalDraft = input.CaptureDraft();
            toolRevision = Runtime.Revision;
            input.LoadDraft(prompt.Draft, prompt.Draft.Text.Length, prompt.Draft.Text.Length);
            inspectionView.SetChoosingTool(true);
            input.transform.SetAsLastSibling();
            completionPanel.transform.SetAsLastSibling();
            ApplyInputInteraction();
            visibility.Edit();
            selectedCompletion = 0;
            input.FocusDraft();
            RefreshCompletions();
            return true;
        }

        private void RefreshToolInput()
        {
            bool changed = toolRevision != Runtime.Revision;
            if (changed)
            {
                var refreshed = Runtime.InspectionTools();
                if (refreshed == null || refreshed.Prefix != inspectionTools.Prefix) { CancelInspectionTools(); return; }
                inspectionTools = refreshed;
                toolRevision = Runtime.Revision;
            }
            var current = input.CompletionInput;
            bool edited = current.Text != lastText || current.IsComposing != lastComposing;
            if (edited)
            {
                visibility.Edit();
                selectedCompletion = 0;
                explicitCompletionSelection = false;
            }
            if (changed || edited || lastFocus != input.isFocused || current.Caret != lastCaret || current.Anchor != lastAnchor)
            {
                RefreshCommandAction(current);
                RefreshCompletions(current);
            }
        }

        internal void CancelInspectionTools()
        {
            if (inspectionTools == null) return;
            inspectionTools = null;
            if (AcceptsInput) DismissCompletions();
            ApplyInputInteraction();
            input.LoadDraft(originalDraft.content, originalDraft.anchor, originalDraft.caret);
            originalDraft = default;
            if (inspectionView != null && inspectionView.gameObject.activeInHierarchy)
                inspectionView.SetChoosingTool(false);
        }

        public bool TryCloseInspection()
        {
            if (!pageVisible || Runtime.ActiveInspection == null) return false;
            if (inspectionTools != null)
            {
                if (!TryDismissCompletions()) CancelInspectionTools();
                return true;
            }
            CloseInspection();
            return true;
        }

        private void CloseInspection()
        {
            CancelInspectionTools();
            Runtime.CloseInspection();
            if (inspectionView != null) inspectionView.gameObject.SetActive(false);
            ApplyInputInteraction();
            restoreCommandFocus = true;
        }

        public bool TryCloseRecording()
        {
            if (!pageVisible || Runtime.ActiveRecording == null) return false;
            CloseRecording();
            return true;
        }

        private void CloseRecording()
        {
            Runtime.CloseRecording();
            if (recordingView != null) recordingView.gameObject.SetActive(false);
            ApplyInputInteraction();
            restoreCommandFocus = true;
        }

        public bool TryClosePhoto()
        {
            if (!pageVisible || Runtime.ActivePhoto == null) return false;
            ClosePhoto();
            return true;
        }

        private void ClosePhoto()
        {
            Runtime.ClosePhoto();
            if (photoView != null) photoView.gameObject.SetActive(false);
            ApplyInputInteraction();
            restoreCommandFocus = true;
        }

        private void DismissCompletions()
        {
            explicitCompletionSelection = false;
            completionReferenceFrozen = false;
            visibility.Dismiss();
            completions = Array.Empty<TerminalCompletion>();
            DrawCompletions();
            if (!AcceptsInput && draftCheck != null) draftCheck.gameObject.SetActive(false);
        }
    }
}
