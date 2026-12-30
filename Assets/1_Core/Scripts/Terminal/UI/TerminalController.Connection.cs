using Codetective.Presentation;
using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    public sealed partial class TerminalController
    {
        private const float ColumnGap = 24f;
        private const float CallIconHeight = 180f;
        private static readonly Color ConnectionRuleColor = ConsoleSurface.Border;
        private static readonly Color RequestColor = ConsoleSurface.Amber;
        private static readonly Color DimRequestColor = new Color(0.51f, 0.43f, 0.27f);
        private static readonly Color RingHighlight = new Color(0.25f, 0.19f, 0.085f, 0.88f);
        private static readonly Color RingShadow = new Color(0.085f, 0.070f, 0.038f, 0.88f);
        private readonly List<(RectTransform rect, float left)> consoleLeftEdges = new List<(RectTransform, float)>();
        private readonly List<(RectTransform rect, float right)> candidateRightEdges = new List<(RectTransform, float)>();
        private RectTransform contactPanel, portraitFrame;
        private Text contactStatus, contactName, contactActionLabel, callIcon;
        private Image contactPortrait, ringBackdrop;
        private ConsoleGlyph unknownPortrait;
        private Button contactAction, reconnectCycle;
        private Text reconnectCycleLabel;
        private string selectedReconnectId;
        private MonitorPageHost contactHost;
        private float contactWidth;
        private Vector2 connectedNamePosition, iconHome;
        private bool consoleSplit;
        private string shownConnectionId, shownRequestId, shownReconnectId, shownEndedId, connectionLocale;
        private int contactRevision = -1, portraitRevision = -1;
        private bool CommandInputBlocked => Runtime.ConsoleOccupied || (Runtime.ActiveInspection != null && inspectionTools == null) ||
            Runtime.ActiveRecording != null || Runtime.ActivePhoto != null || Runtime.TerminalInputLocked || Runtime.TerminalIncomingConnectionId != null ||
            Runtime.TerminalEndedConnectionId != null;

        private void RefreshConnectionPresentation()
        {
            string connected = Runtime.TerminalConversationActive ? Runtime.TerminalConversationId : null;
            string incoming = Runtime.TerminalIncomingConnectionId;
            string ended = Runtime.TerminalEndedConnectionId;
            string[] waiting = incoming == null && connected == null && ended == null ? Runtime.TerminalReconnectIds.ToArray() : Array.Empty<string>();
            if (!waiting.Contains(selectedReconnectId)) selectedReconnectId = waiting.FirstOrDefault();
            string reconnect = selectedReconnectId;
            string contactId = incoming ?? connected ?? ended ?? reconnect;
            bool split = contactId != null;
            if (contactPanel == null && (!pageVisible || !split || !BuildConnectionView())) return;

            if (consoleSplit != split) LayoutConnectedConsole(split);
            contactPanel.gameObject.SetActive(pageVisible && split);
            contactAction.interactable = interactionEnabled && (connected == null || Runtime.TerminalCanDisconnect);
            reconnectCycle.gameObject.SetActive(pageVisible && waiting.Length > 1);
            reconnectCycle.interactable = interactionEnabled;
            if (waiting.Length > 1)
                reconnectCycleLabel.text = (Runtime.DisplayLanguage == "en" ? "Other call " : "다른 통화 ") +
                    (Array.IndexOf(waiting, reconnect) + 1) + "/" + waiting.Length;
            if (incoming != null && pageVisible)
            {
                bool bright = contactHost == null || contactHost.IncomingConnectionBright(incoming);
                ringBackdrop.color = bright ? RingHighlight : RingShadow;
                callIcon.color = bright ? RequestColor : DimRequestColor;
                float phase = Mathf.Repeat(Time.time, 1.6f);
                float ring = Mathf.Sin(phase * 48) * PresentationMotion.Pulse(Mathf.Clamp01(phase / .48f));
                // Preserve the top-left anchor and rotate around the glyph centre.
                var icon = callIcon.rectTransform;
                var tilt = Quaternion.Euler(0, 0, PresentationMotion.Enabled ? 3 * ring * PresentationMotion.Strength : 0);
                icon.localRotation = tilt;
                icon.anchoredPosition = iconHome + icon.rect.center - (Vector2)(tilt * icon.rect.center);
            }

            int nextPortraitRevision = contactHost != null ? contactHost.ProfilePageRevision : 0;
            string locale = Runtime.DisplayLanguage;
            if (shownConnectionId == connected && shownRequestId == incoming && shownReconnectId == reconnect && shownEndedId == ended && connectionLocale == locale &&
                contactRevision == Runtime.Revision && portraitRevision == nextPortraitRevision) return;
            bool newSignal = connected != shownConnectionId || ended != shownEndedId || reconnect != shownReconnectId;
            shownConnectionId = connected; shownRequestId = incoming; shownReconnectId = reconnect; shownEndedId = ended; connectionLocale = locale;
            contactRevision = Runtime.Revision; portraitRevision = nextPortraitRevision;

            bool ringing = incoming != null;
            ringBackdrop.gameObject.SetActive(ringing);
            callIcon.gameObject.SetActive(ringing);
            portraitFrame.gameObject.SetActive(!ringing);
            if (!split) return;
            bool english = locale == "en";
            TerminalContact contact = Runtime.ContactForTerminalConversation(contactId);
            contactName.text = contact.Name;
            contactName.rectTransform.anchoredPosition = ringing
                ? new Vector2(connectedNamePosition.x, -(contactPanel.rect.height + CallIconHeight) * 0.5f - 14f) : connectedNamePosition;
            contactStatus.color = ringing ? RequestColor : ConsoleSurface.Mint;
            contactAction.image.color = ringing ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
            if (ringing)
            {
                contactStatus.text = english ? "Incoming connection" : "연결 요청";
                contactActionLabel.text = english ? "Accept" : "수락";
            }
            else if (connected != null)
            {
                contactStatus.text = english ? "Connected" : "연결됨";
                contactActionLabel.text = Runtime.TerminalCanDisconnect ? (english ? "Disconnect" : "연결 끊기") :
                    (english ? "Connection required" : "연결 유지");
            }
            else if (ended != null)
            {
                contactStatus.text = english ? "Connection ended" : "연결 종료됨";
                contactActionLabel.text = english ? "Leave" : "나가기";
            }
            else
            {
                contactStatus.text = english ? "Disconnected" : "연결 끊김";
                contactActionLabel.text = english ? "Reconnect" : "다시 연결";
            }
            Sprite portrait = contactHost != null && !string.IsNullOrEmpty(contact.ProfileId) ? contactHost.PortraitFor(contact.ProfileId) : null;
            contactPortrait.sprite = portrait;
            contactPortrait.enabled = portrait != null;
            unknownPortrait.gameObject.SetActive(portrait == null);
            contactPortrait.color = ended == null ? Color.white : new Color(.64f, .7f, .65f);
            if (newSignal && !ringing) SignalSweep.Run(portraitFrame, .31f, true, ended != null);
        }

        private bool BuildConnectionView()
        {
            RectTransform field = (RectTransform)input.transform;
            if (!(field.parent is RectTransform page) || transcriptScroll.transform.parent != page || completionPanel.transform.parent != page) return false;
            float width = field.rect.width;
            if (width <= 0 || page.rect.height <= 0) return false;

            contactHost = GetComponent<MonitorPageHost>();
            contactWidth = Mathf.Round(width * 0.25f);
            RectTransform log = (RectTransform)transcriptScroll.transform;
            foreach (RectTransform rect in new[] { field, log, (RectTransform)completionPanel.transform })
                consoleLeftEdges.Add((rect, rect.offsetMin.x));
            foreach (RectTransform rect in completionPanel.transform) candidateRightEdges.Add((rect, rect.offsetMax.x));
            foreach (Text label in completionLabels)
                if (label != null && label.rectTransform.parent != completionPanel.transform && label.rectTransform.anchorMax.x == label.rectTransform.anchorMin.x)
                    candidateRightEdges.Add((label.rectTransform, label.rectTransform.offsetMax.x));

            Font font = input.textComponent.font;
            float left = field.anchoredPosition.x, top = log.anchoredPosition.y;
            float height = top - field.anchoredPosition.y + field.rect.height;
            const float padding = 14f;
            const float portraitTop = 66f;
            float innerWidth = contactWidth - padding * 2;
            Vector2 portraitSize = new Vector2(innerWidth, innerWidth * 3f / 4f);

            contactPanel = MonitorWidgets.Rect("TerminalContact", page, new Vector2(left, top), new Vector2(contactWidth, height));
            ringBackdrop = ContactGraphic("IncomingCallHighlight", contactPanel, Vector2.zero, new Vector2(contactWidth, height), RingHighlight);
            ContactGraphic("ContactDivider", contactPanel, new Vector2(contactWidth + ColumnGap * 0.5f, 0), new Vector2(2, height), ConnectionRuleColor);
            contactStatus = MonitorWidgets.Label(contactPanel, font, new Vector2(padding, -8), new Vector2(innerWidth, 32), "", 22);
            contactStatus.name = "ContactStatus";
            contactStatus.resizeTextForBestFit = true;
            contactStatus.resizeTextMinSize = 16;
            contactStatus.resizeTextMaxSize = contactStatus.fontSize;
            ContactGraphic("ContactRule", contactPanel, new Vector2(padding, -48), new Vector2(innerWidth, 2), ConnectionRuleColor);

            portraitFrame = ContactGraphic("PortraitFrame", contactPanel, new Vector2(padding, -portraitTop), portraitSize, ConnectionRuleColor).rectTransform;
            Vector2 innerSize = portraitSize - new Vector2(4, 4);
            var portraitBacking = ContactGraphic("PortraitBacking", portraitFrame, new Vector2(2, -2), innerSize, new Color(0.04f, 0.075f, 0.058f));
            contactPortrait = ContactGraphic("ContactPortrait", portraitBacking.transform, Vector2.zero, innerSize, Color.white);
            contactPortrait.preserveAspect = true;
            float side = Mathf.Floor(innerSize.y * 0.7f);
            unknownPortrait = ConsoleGlyph.Add(portraitBacking.transform, ConsoleSymbol.Person,
                new Vector2((innerSize.x - side) / 2, (side - innerSize.y) / 2), side, ConsoleSurface.Border);
            unknownPortrait.name = "UnknownPortrait";

            callIcon = MonitorWidgets.Label(contactPanel, font, new Vector2(padding, (CallIconHeight - height) * 0.5f), new Vector2(innerWidth, CallIconHeight), "☎", 144);
            callIcon.name = "IncomingCallIcon";
            iconHome = callIcon.rectTransform.anchoredPosition;
            callIcon.alignment = TextAnchor.MiddleCenter;
            callIcon.verticalOverflow = VerticalWrapMode.Overflow;
            contactName = MonitorWidgets.Label(contactPanel, font, new Vector2(padding, -portraitTop - portraitSize.y - 16), new Vector2(innerWidth, 80), "", 32);
            connectedNamePosition = contactName.rectTransform.anchoredPosition;
            contactName.name = "ContactName";
            contactName.alignment = TextAnchor.UpperCenter;
            contactName.resizeTextForBestFit = true;
            contactName.resizeTextMinSize = 20;
            contactName.resizeTextMaxSize = contactName.fontSize;
            contactAction = MonitorWidgets.Button(contactPanel, font, new Vector2(padding, -height + 56), new Vector2(innerWidth, 44), "", UseContactAction);
            contactAction.name = "ContactAction";
            contactActionLabel = contactAction.GetComponentInChildren<Text>();
            reconnectCycle = MonitorWidgets.Button(contactPanel, font, new Vector2(padding, -height + 106), new Vector2(innerWidth, 40), "", CycleReconnect);
            reconnectCycle.name = "OtherDisconnectedCall";
            reconnectCycleLabel = reconnectCycle.GetComponentInChildren<Text>();
            reconnectCycle.gameObject.SetActive(false);
            return true;
        }

        private static Image ContactGraphic(string name, Transform parent, Vector2 position, Vector2 size, Color color)
        {
            RectTransform rect = MonitorWidgets.Rect(name, parent, position, size);
            Image image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            rect.gameObject.AddComponent<CrtMeshEffect>();
            return image;
        }

        private void LayoutConnectedConsole(bool split)
        {
            consoleSplit = split;
            float inset = split ? contactWidth + ColumnGap : 0;
            foreach (var (rect, left) in consoleLeftEdges)
                rect.offsetMin = new Vector2(left + inset, rect.offsetMin.y);
            foreach (var (rect, right) in candidateRightEdges)
                rect.offsetMax = new Vector2(right - inset, rect.offsetMax.y);
            if (answerRow != null)
            {
                float width = ((RectTransform)input.transform).rect.width;
                answerRow.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
                answerChoices.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width - 114);
                questionPanel.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
                visibleAnswerKeys = Array.Empty<string>();
                answerQuestion.text = "";
            }
            QueueTranscriptScroll(toLatest: true);
        }

        private void CycleReconnect()
        {
            string[] waiting = Runtime.TerminalReconnectIds.ToArray();
            if (waiting.Length < 2) return;
            selectedReconnectId = waiting[(Array.IndexOf(waiting, selectedReconnectId) + 1) % waiting.Length];
            RefreshConnectionPresentation();
        }

        private void UseContactAction()
        {
            if (!pageVisible || !interactionEnabled) return;
            bool changed;
            if (shownRequestId != null) changed = Runtime.AcceptTerminalConnection(shownRequestId);
            else if (shownConnectionId != null) changed = Runtime.DisconnectTerminalConversation(shownConnectionId);
            else if (shownEndedId != null) changed = Runtime.LeaveEndedConnection(shownEndedId);
            else changed = Runtime.ResumeTerminalConnection(shownReconnectId);
            if (!changed) return;

            RefreshConnectionPresentation();
            ApplyInputInteraction();
            RefreshAnswerPrompt();
            QueueTranscriptScroll(toLatest: true);
        }
    }
}
