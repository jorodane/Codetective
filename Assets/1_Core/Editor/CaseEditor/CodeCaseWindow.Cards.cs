using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CardField = Codetective.Gameplay.CaseCardField;
using Codetective.Gameplay;
using Codetective.Operations;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    public sealed partial class CodeCaseWindow
    {
        private const float CardDetailZoom = 0.5f;
        private readonly struct CardFieldRect
        {
            public readonly CardField Field;
            public readonly Rect Label, Value;
            public readonly string Caption;
            public readonly int Index;
            public CardFieldRect(CardField field, Rect label, Rect value, string caption = "", int index = -1)
            { Field = field; Label = label; Value = value; Caption = caption; Index = index; }
        }

        private string inlineNodeId = "", inlineDayDraft = "", resizeNodeId = "";
        private CardField inlineField, cardDropField;
        private int inlineChoiceIndex = -1;
        private string cardDropNodeId = "";
        private bool requestInlineFocus, resizeRecorded;
        private Vector2 resizeStart, resizeSize;
        private GUIStyle cardCaption, cardValue, cardBody, cardInlineStyle, cardButton, cardTextField;

        private static string CardControlName(string nodeId, CardField field, int index = -1) =>
            "CaseCard/" + nodeId + "/" + field + (index >= 0 ? "/" + index : "");
        private string InlineControlName => CardControlName(inlineNodeId, inlineField, inlineChoiceIndex);
        private bool InlineFieldFocused => !string.IsNullOrEmpty(inlineNodeId) && GUI.GetNameOfFocusedControl() == InlineControlName;

        private static bool IsBody(CardField field) => CodeCaseCardContent.IsLinkedText(field);
        private static bool IsTextField(CardField field) =>
            field != CardField.None && field != CardField.Recipient && field != CardField.Contact &&
            field != CardField.ResponseValue && field != CardField.ConsultationChoiceOverflow && field != CardField.ConsultationMotion;
        private static CardField BodyField(CaseNode node) => node.kind == CaseNodeKind.Mail ? CardField.MailBody :
            node.kind == CaseNodeKind.Dialogue ? CardField.Dialogue :
            node.kind == CaseNodeKind.Response && node.response?.result?.kind == DataKind.Text ? CardField.ResponseText : CardField.None;

        private void PrepareCardStyles()
        {
            if (cardCaption == null)
            {
                cardCaption = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
                cardCaption.normal.textColor = new Color(0.59f, 0.69f, 0.73f);
                cardValue = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
                cardValue.normal.textColor = new Color(0.88f, 0.94f, 0.95f);
                cardBody = new GUIStyle(cardValue) { alignment = TextAnchor.UpperLeft, wordWrap = true };
                cardInlineStyle = InlineObjectStyle(cardBody);
                cardButton = new GUIStyle(cardValue) { alignment = TextAnchor.MiddleCenter };
                cardTextField = new GUIStyle(GUI.skin.textField);
            }
            int font = Mathf.Max(9, Mathf.RoundToInt(13 * zoom));
            int padding = Mathf.Max(3, Mathf.RoundToInt(7 * zoom));
            cardCaption.fontSize = Mathf.Max(8, Mathf.RoundToInt(11 * zoom));
            cardValue.fontSize = cardBody.fontSize = cardInlineStyle.fontSize = cardButton.fontSize = cardTextField.fontSize = font;
            cardValue.padding = cardBody.padding = cardInlineStyle.padding = cardTextField.padding =
                new RectOffset(padding, padding, Mathf.Max(2, padding / 2), Mathf.Max(2, padding / 2));
        }

        private Rect CardResizeRect(Rect rect)
        {
            float side = Mathf.Max(10, 15 * zoom);
            return new Rect(rect.xMax - side - 2, rect.yMax - side - 2, side, side);
        }

        private Rect CardReferenceButton(Rect rect) => new Rect(rect.x + 12 * zoom, rect.yMax - 28 * zoom,
            102 * zoom, 21 * zoom);

        // The same rectangles drive drawing, text editing, hit testing and drops.
        private List<CardFieldRect> CardFields(CaseNode node, Rect rect)
        {
            var fields = new List<CardFieldRect>();
            float x = rect.x + 12 * zoom, width = rect.width - 24 * zoom;
            float y = rect.y + 34 * zoom;
            float row = CodeCaseGraphLayout.ConsultationChoiceRowHeight * zoom, labelWidth = 78 * zoom;
            float bottom = rect.yMax - (BodyField(node) != CardField.None ? 34 : 14) * zoom;
            switch (node.kind)
            {
                case CaseNodeKind.Mail:
                    Row(CardField.Sender, "보낸 사람");
                    Row(CardField.Subject, "제목");
                    Row(CardField.Day, "수신일");
                    Body(CardField.MailBody, 5);
                    break;
                case CaseNodeKind.Dialogue:
                    if (node.consultationNode)
                    {
                        Row(CardField.ConsultationMotion, "모션");
                        int total = node.consultationLine?.ResponseCount ?? 0;
                        int capacity = Mathf.Max(0, Mathf.FloorToInt((bottom - y - 5 * zoom -
                            CodeCaseGraphLayout.ConsultationSpeechMinHeight * zoom + 0.01f) / row));
                        bool overflow = total > capacity;
                        int choices = Mathf.Min(total, overflow ? Mathf.Max(0, capacity - 1) : capacity);
                        bottom -= (choices + (overflow ? 1 : 0)) * row;
                        Body(CardField.Dialogue, 5);
                        y = bottom;
                        for (int i = 0; i < choices; i++) Row(CardField.ConsultationChoice, "응답 " + (i + 1), i);
                        if (overflow)
                            fields.Add(new CardFieldRect(CardField.ConsultationChoiceOverflow, default,
                                new Rect(x, y, width, row - 3 * zoom), index: total - choices));
                    }
                    else
                    {
                        Row(CardField.Speaker, "화자");
                        Body(CardField.Dialogue, 5);
                    }
                    break;
                case CaseNodeKind.MailChoice:
                    fields.Add(new CardFieldRect(CardField.Choice, default,
                        new Rect(x, y + 3 * zoom, width, Mathf.Max(row, bottom - y - 3 * zoom))));
                    break;
                case CaseNodeKind.Conversation:
                    if (!node.consultationNode) Row(CardField.Contact, "연결 인물");
                    break;
                case CaseNodeKind.Response:
                    y += 20 * zoom; // The bound command is shown above its actual output.
                    Body(node.response?.result?.kind == DataKind.Text ? CardField.ResponseText : CardField.ResponseValue, 2);
                    break;
            }
            return fields;

            void Row(CardField field, string caption, int index = -1)
            {
                fields.Add(new CardFieldRect(field, new Rect(x, y, labelWidth, row),
                    new Rect(x + labelWidth + 4 * zoom, y, width - labelWidth - 4 * zoom, row - 3 * zoom), caption, index));
                y += row;
            }

            void Body(CardField field, float gap)
            {
                y += gap * zoom;
                fields.Add(new CardFieldRect(field, default, new Rect(x, y, width, Mathf.Max(1, bottom - y))));
            }
        }

        private void DrawContentCard(CaseNode node, Rect rect, Color accent)
        {
            string kind = node.consultationNode ? node.kind == CaseNodeKind.Conversation ? "상담 시작" : "상담 대사" : KindName(node.kind);
            string title = node.kind != CaseNodeKind.MailChoice && !string.IsNullOrWhiteSpace(node.title) && node.title != kind ?
                kind + " · " + node.title : kind;
            if (node.consultationNode && node.kind == CaseNodeKind.Conversation && IsConsultationPool)
                title = "상담 · " + node.consultationKey;
            Rect header = new Rect(rect.x + 12 * zoom, rect.y + 6 * zoom, rect.width - 24 * zoom, 23 * zoom);
            var remaining = IsStandaloneGraph ? null : BranchPlan.UncreatedBranchCount(node);
            if (remaining.HasValue)
            {
                string count = remaining.Value.IsZero ? "0" : "+" + remaining.Value;
                var badge = new GUIContent(count, "미생성 명령 경로");
                float width = Mathf.Min(header.width * 0.42f, Mathf.Max(26 * zoom, nodeBranchCount.CalcSize(badge).x + 10 * zoom));
                Rect badgeRect = new Rect(header.xMax - width, header.y, width, header.height);
                EditorGUI.DrawRect(badgeRect, new Color(0.24f, 0.32f, 0.29f));
                nodeBranchCount.normal.textColor = accent;
                GUI.Label(badgeRect, badge, nodeBranchCount);
                header.width = Mathf.Max(0, header.width - width - 4 * zoom);
            }
            GUI.Label(header, new GUIContent(title, !IsStandaloneGraph && CanOutputInformation(node) ? "헤더를 드래그하여 이동 / 자료를 놓아 획득 노드 연결" : "헤더를 드래그하여 이동"), nodeHeading);
            EditorGUI.DrawRect(new Rect(rect.x + 12 * zoom, rect.y + 31 * zoom, rect.width - 24 * zoom, 1f), new Color(0.28f, 0.36f, 0.39f));
            if (node.kind == CaseNodeKind.Response)
                GUI.Label(new Rect(rect.x + 12 * zoom, rect.y + 34 * zoom, rect.width - 24 * zoom, 18 * zoom), NodeSubtitle(node), cardCaption);

            List<CardFieldRect> fields = CardFields(node, rect);
            foreach (CardFieldRect field in fields)
            {
                if (!string.IsNullOrEmpty(field.Caption))
                    GUI.Label(field.Label, field.Caption, cardCaption);
                bool dropdown = field.Field == CardField.Contact || field.Field == CardField.ConsultationMotion;
                bool editable = IsTextField(field.Field) || dropdown;
                Color fill = field.Field == CardField.Choice ? new Color(0.22f, 0.34f, 0.29f) :
                    editable ? new Color(0.11f, 0.15f, 0.18f) : new Color(0.15f, 0.19f, 0.22f);
                EditorGUI.DrawRect(field.Value, fill);
                if (editable)
                    EditorGUIUtility.AddCursorRect(field.Value, dropdown ? MouseCursor.Link : MouseCursor.Text);
                bool editing = inlineNodeId == node.id && inlineField == field.Field && inlineChoiceIndex == field.Index;
                if (!editing)
                {
                    string preview = CardPreview(node, field.Field, field.Index);
                    string key = CardTranslationKey(node, field.Field);
                    string tooltip = preview + (string.IsNullOrEmpty(key) ? "" : "\n번역 키: " + key + " · 기본 문구 편집");
                    GUIStyle style = IsBody(field.Field) || field.Field == CardField.ResponseValue ? cardBody :
                        field.Field == CardField.Choice ? cardButton : cardValue;
                    Rect valueRect = field.Value;
                    if (dropdown)
                    {
                        valueRect.width -= 22 * zoom;
                        GUI.Label(new Rect(valueRect.xMax, valueRect.y, 22 * zoom, valueRect.height), "▾", cardButton);
                    }
                    if (IsBody(field.Field))
                        DrawInlineObjectPreview(valueRect, ReadCardSource(node, field.Field), preview, cardInlineStyle, true);
                    else GUI.Label(valueRect, new GUIContent(preview, tooltip), style);
                }
            }

            CardField body = BodyField(node);
            if (body != CardField.None)
            {
                Rect insert = CardReferenceButton(rect);
                EditorGUI.DrawRect(insert, new Color(0.23f, 0.31f, 0.34f));
                GUI.Label(insert, "+ 자료 삽입", cardButton);
                EditorGUIUtility.AddCursorRect(insert, MouseCursor.Link);
                CodeCaseInlineText text = CodeCaseInlineText.Parse(ReadCardSource(node, body));
                Rect caption = new Rect(insert.xMax + 8 * zoom, insert.y, rect.xMax - insert.xMax - 32 * zoom, insert.height);
                string key = CardTranslationKey(node, body);
                string count = node.kind == CaseNodeKind.Dialogue ?
                    CodeCaseConversationGraph.Step(node).lines.Length + "개 대사 · " + CodeCaseConversationGraph.Step(node).answers.Length + "개 분기" :
                    text.Objects.Count + "개 참조";
                count += (string.IsNullOrEmpty(key) ? "" : " · 번역 키 연결");
                CardFieldRect bodyLayout = fields.First(field => field.Field == body);
                bool overflow = cardInlineStyle.CalcHeight(new GUIContent(text.Display), bodyLayout.Value.width) > bodyLayout.Value.height;
                GUI.Label(caption, new GUIContent(count + (overflow ? " · 더 있음" : ""), "본문에 자료를 드롭하거나 참조를 삽입하세요." +
                    (overflow ? "\n노드 모서리를 당겨 본문을 더 크게 볼 수 있습니다." : "")), cardCaption);
            }
            if (node.kind == CaseNodeKind.Conversation) DrawConversationCardFooter(node, rect);
            Rect grip = CardResizeRect(rect);
            EditorGUI.DrawRect(new Rect(grip.xMax - 4, grip.y + 2, 2, grip.height - 4), accent);
            EditorGUI.DrawRect(new Rect(grip.x + 2, grip.yMax - 4, grip.width - 4, 2), accent);
            EditorGUIUtility.AddCursorRect(grip, MouseCursor.ResizeUpLeft);
        }

        private string CardPreview(CaseNode node, CardField field, int index = -1)
        {
            switch (field)
            {
                case CardField.Recipient: return "Kernel";
                case CardField.ConsultationMotion: return ConsultationMotionLabel(node.consultationLine?.motionId);
                case CardField.ConsultationChoiceOverflow: return "+ " + index + "개 응답 · 인스펙터에서 편집";
                case CardField.Day:
                    int day = node.mail?.day ?? 1;
                    return "DAY " + day.ToString("00", CultureInfo.InvariantCulture) + "   " + BranchPlan.MailDateLabel(day);
                case CardField.Contact:
                    return string.IsNullOrEmpty(node.contactId) ? "인물 선택" : BranchPlan.Object(node.contactId)?.label ?? "연결할 인물 없음";
                case CardField.Speaker:
                    if (string.IsNullOrEmpty(CodeCaseConversationGraph.PrimaryLine(node)?.speaker) && string.IsNullOrEmpty(CodeCaseConversationGraph.PrimaryLine(node)?.speakerKey))
                    {
                        CaseNode start = BranchPlan.ConversationFor(node);
                        return start == null ? "연결 인물 (미지정)" :
                            string.IsNullOrEmpty(start.contactId) ? start.DisplayName : BranchPlan.Object(start.contactId)?.label ?? "연결할 인물 없음";
                    }
                    break;
                case CardField.ResponseValue:
                    Datum value = node.response?.result ?? Datum.Empty;
                    if (value.kind == DataKind.Empty) return "출력 없음";
                    if (value.kind == DataKind.Number) return value.number.ToString("G", CultureInfo.InvariantCulture);
                    if (value.kind == DataKind.Boolean) return value.number != 0 ? "참" : "거짓";
                    if (value.kind == DataKind.Array || value.kind == DataKind.Dictionary)
                    {
                        try { return (value.kind == DataKind.Array ? "목록 " + value.Elements.Length : "관계 " + value.Elements.Length / 2) + "개 · 값 편집은 인스펙터"; }
                        catch (CommandException) { return "자료 미설정"; }
                    }
                    if (value.CanReferenceEntity) return BranchPlan.Object(value.id)?.label ?? "자료 선택";
                    return value.ToString();
            }
            string source = ReadCardSource(node, field, index);
            string key = CardTranslationKey(node, field);
            if (string.IsNullOrEmpty(source) && !string.IsNullOrEmpty(key)) return ObjectReferenceText.PlainText(BranchPlan.Text(key, ""));
            string text = ObjectReferenceText.PlainText(source);
            if (!string.IsNullOrEmpty(text)) return text;
            return field == CardField.Subject ? "제목 입력" : field == CardField.Sender ? "보낸 사람 입력" :
                field == CardField.Choice ? "버튼 문구 입력" : field == CardField.Speaker ? "화자 입력" :
                field == CardField.Dialogue ? "대사 입력" : field == CardField.ResponseText ? "응답 입력" : "본문 입력";
        }

        private static string CardTranslationKey(CaseNode node, CardField field)
        {
            switch (field)
            {
                case CardField.Speaker: return CodeCaseConversationGraph.PrimaryLine(node)?.speakerKey;
                case CardField.Dialogue: return CodeCaseConversationGraph.PrimaryLine(node)?.textKey;
                case CardField.Choice: return node.titleKey;
                case CardField.ResponseText: return node.response?.result?.textKey;
                default: return "";
            }
        }

        private string ReadCardSource(CaseNode node, CardField field, int index = -1) =>
            TutorialTranslation(CardTranslationKey(node, field))?.text ?? CodeCaseCardContent.Read(node, field, index);

        private void WriteCardSource(string nodeId, CardField field, string source, int index = -1)
        {
            CaseNode node = Node(nodeId);
            if (!CodeCaseCardContent.CanWrite(node, field, source, index) || ReadCardSource(node, field, index) == source) return;
            bool referencesChanged = IsBody(field) && !ObjectReferenceText.Parse(ReadCardSource(node, field)).Spans.Select(span => span.Id)
                .SequenceEqual(ObjectReferenceText.Parse(source).Spans.Select(span => span.Id));
            TextTranslation translated = TutorialTranslation(CardTranslationKey(node, field));
            Change("Edit case card", () =>
            {
                CodeCaseCardContent.Write(node, field, source, index);
                if (translated != null) translated.text = source;
            }, affectsRules: field == CardField.Choice || referencesChanged);
        }

        private void BeginInlineEdit(CaseNode node, CardField field, int index = -1)
        {
            if (inlineNodeId == node.id && inlineField == field && inlineChoiceIndex == index) return;
            SelectNode(node);
            inlineNodeId = node.id;
            inlineField = field;
            inlineChoiceIndex = index;
            inlineDayDraft = ReadCardSource(node, field, index);
            requestInlineFocus = true;
            connecting = dragging = "";
            Repaint();
        }

        private void EndInlineEdit()
        {
            if (string.IsNullOrEmpty(inlineNodeId)) return;
            if (Event.current != null && InlineFieldFocused)
            {
                GUI.FocusControl(null);
                GUIUtility.keyboardControl = 0;
                EditorGUIUtility.editingTextField = false;
            }
            if (inlineObjectEditors.TryGetValue(InlineControlName, out InlineObjectState state))
                state.RequestFocus = false;
            inlineNodeId = inlineDayDraft = "";
            inlineField = CardField.None;
            inlineChoiceIndex = -1;
            requestInlineFocus = false;
        }

        private void DrawInlineEditor()
        {
            if (string.IsNullOrEmpty(inlineNodeId)) return;
            CaseNode node = Node(inlineNodeId);
            if (node == null || zoom < CardDetailZoom) { EndInlineEdit(); return; }
            CardFieldRect field = CardFields(node, NodeRect(node)).FirstOrDefault(item => item.Field == inlineField && item.Index == inlineChoiceIndex);
            if (field.Field == CardField.None) { EndInlineEdit(); return; }

            string source = ReadCardSource(node, inlineField, inlineChoiceIndex);
            string control = InlineControlName;
            if (IsBody(inlineField))
            {
                CardField fieldId = inlineField;
                string edited = DrawInlineObjects(field.Value, control, source, cardInlineStyle,
                    value => WriteCardSource(node.id, fieldId, value), true, requestInlineFocus,
                    new Rect(Vector2.zero, canvasSize).Contains(Event.current.mousePosition));
                requestInlineFocus = false;
                if (edited != source) WriteCardSource(node.id, fieldId, edited);
                return;
            }

            string current = inlineField == CardField.Day ? inlineDayDraft : source;
            GUI.SetNextControlName(control);
            string next = GUI.TextField(field.Value, current, cardTextField);
            if (requestInlineFocus)
            {
                requestInlineFocus = false;
                if (GUI.GetNameOfFocusedControl() != control) GUI.FocusControl(control);
            }
            if (InlineFieldFocused) EditorGUIUtility.editingTextField = true;
            if (next == current) return;
            if (inlineField == CardField.Day) inlineDayDraft = next;
            WriteCardSource(node.id, inlineField, next, inlineChoiceIndex);
        }

        private bool HandleCardInput(Event input, Rect bounds, int control)
        {
            if (!string.IsNullOrEmpty(resizeNodeId) && GUIUtility.hotControl != control)
                resizeNodeId = "";
            if (!string.IsNullOrEmpty(resizeNodeId))
            {
                if (input.type == EventType.KeyDown && input.keyCode == KeyCode.Escape)
                {
                    resizeNodeId = ""; GUIUtility.hotControl = 0;
                    input.Use(); Repaint(); return true;
                }
                if (input.type == EventType.MouseDrag && GUIUtility.hotControl == control)
                {
                    CaseNode node = Node(resizeNodeId);
                    if (node != null)
                    {
                        if (!resizeRecorded) { Undo.RegisterCompleteObjectUndo(this, "Resize case card"); resizeRecorded = true; }
                        Vector2 size = resizeSize + (input.mousePosition - resizeStart) / zoom;
                        var clamped = CodeCaseGraphLayout.ClampSize(node, size.x, size.y);
                        node.editorWidth = clamped.Width; node.editorHeight = clamped.Height;
                        Edited(false);
                    }
                    input.Use(); return true;
                }
                if (input.type == EventType.MouseUp && input.button == 0)
                {
                    resizeNodeId = "";
                    if (GUIUtility.hotControl == control) GUIUtility.hotControl = 0;
                    input.Use(); Repaint(); return true;
                }
            }
            if (input.type == EventType.KeyDown && input.keyCode == KeyCode.Escape && InlineFieldFocused)
            {
                EndInlineEdit(); input.Use(); Repaint(); return true;
            }
            if (input.type == EventType.ContextClick && bounds.Contains(input.mousePosition) &&
                Hit(input.mousePosition, rect => rect, _ => true) is CaseNode clicked && CodeCaseGraphLayout.HasCard(clicked.kind) && zoom >= CardDetailZoom)
            {
                CardFieldRect textField = CardFields(clicked, NodeRect(clicked)).FirstOrDefault(field => IsBody(field.Field) && field.Value.Contains(input.mousePosition));
                if (textField.Field != CardField.None)
                {
                    string key = CardControlName(clicked.id, textField.Field);
                    InlineObjectState state = InlineState(key, ReadCardSource(clicked, textField.Field));
                    Vector2 scroll = FocusedTextEditor(key)?.scrollOffset ?? Vector2.zero;
                    if (HitInlineObject(state.Text, textField.Value, cardInlineStyle, scroll, input.mousePosition).HasValue)
                    {
                        BeginInlineEdit(clicked, textField.Field);
                        return true; // The inline block supplies its own context menu.
                    }
                }
            }
            if ((input.type == EventType.ContextClick || input.type == EventType.MouseDown && input.button == 0 && input.shift) &&
                InlineFieldFocused && Node(inlineNodeId) is CaseNode editing &&
                CardFields(editing, NodeRect(editing)).Any(field => field.Field == inlineField && field.Index == inlineChoiceIndex &&
                    field.Value.Contains(input.mousePosition)))
                return true;
            if (input.type != EventType.MouseDown || !bounds.Contains(input.mousePosition)) return false;
            if (input.button != 0 || input.alt || input.shift) { if (input.button != 1) EndInlineEdit(); return false; }
            CaseNode hit = Hit(input.mousePosition, rect => rect, _ => true);
            if (hit == null || !CodeCaseGraphLayout.HasCard(hit.kind)) { EndInlineEdit(); return false; }
            Rect area = NodeRect(hit);
            if (hit.kind == CaseNodeKind.Conversation &&
                (input.clickCount >= 2 && input.mousePosition.y < area.y + 32 * zoom ||
                    zoom >= CardDetailZoom && ConversationEditButton(area).Contains(input.mousePosition)))
            {
                if (InsideConversation) LeaveConversation(); else OpenConversation(hit);
                input.Use(); return true;
            }
            if (zoom < CardDetailZoom)
            {
                if (input.clickCount < 2) { EndInlineEdit(); return false; }
                SelectNode(hit);
                zoom = 0.9f;
                pan = bounds.center - (GraphNodePosition(hit) + GraphNodeSize(hit) * 0.5f) * zoom;
                input.Use(); Repaint(); return true;
            }
            if (CardResizeRect(area).Contains(input.mousePosition))
            {
                SelectNode(hit);
                connecting = dragging = "";
                resizeNodeId = hit.id; resizeStart = input.mousePosition; resizeSize = GraphNodeSize(hit);
                resizeRecorded = false; GUIUtility.hotControl = control;
                input.Use(); Repaint(); return true;
            }
            CardField body = BodyField(hit);
            if (body != CardField.None && CardReferenceButton(area).Contains(input.mousePosition))
            {
                var selection = CardInsertion(hit, body);
                if (!selectedNodes.Contains(hit.id)) SelectNode(hit);
                ShowCardReferenceMenu(hit.id, body, selection, CardReferenceButton(area));
                input.Use(); return true;
            }

            CardFieldRect field = CardFields(hit, area).FirstOrDefault(item => item.Value.Contains(input.mousePosition));
            if (field.Field == CardField.ConsultationMotion)
            {
                SelectNode(hit);
                ShowConsultationMotionMenu(hit, field.Value);
                input.Use(); return true;
            }
            if (field.Field == CardField.Contact)
            {
                SelectNode(hit);
                if (BranchPlan.Object(hit.contactId) == null || input.mousePosition.x >= field.Value.xMax - 22 * zoom)
                {
                    CodeCaseDocument target = document;
                    ShowReferenceMenu(new Parameter("", DataKind.Person), hit.contactId,
                        item => { if (document == target) SetCardContact(hit.id, item); }, allowEmpty: true, anchor: field.Value);
                }
                else PingReference(hit.contactId);
                input.Use(); return true;
            }
            if (IsTextField(field.Field))
            {
                BeginInlineEdit(hit, field.Field, field.Index);
                return true; // The text control receives this very mouse-down, not the node drag.
            }
            EndInlineEdit();
            return false;
        }

        private (int Start, int Length) CardInsertion(CaseNode node, CardField field)
        {
            InlineObjectState state = InlineState(CardControlName(node.id, field), ReadCardSource(node, field));
            return state.Text.ContentRange(state.Anchor, state.Caret);
        }

        private void InsertCardReference(string nodeId, CardField field, (int Start, int Length) selection, Datum item)
        {
            CaseNode node = Node(nodeId);
            if (node == null || BodyField(node) != field || item == null) return;
            CodeCaseInlineText text = CodeCaseInlineText.Parse(ReadCardSource(node, field));
            int anchor = text.DisplayPosition(selection.Start, selection.Length > 0 ? -1 : 0);
            int caret = selection.Length > 0 ? text.DisplayPosition(selection.Start + selection.Length, 1) : anchor;
            CaseInlineEdit edit = text.InsertObject(anchor, caret, item.id, ReferenceLabel(item));
            WriteCardSource(nodeId, field, edit.Text.Source);
            BeginInlineEdit(node, field);
            InlineObjectState state = InlineState(CardControlName(node.id, field), edit.Text.Source);
            state.Apply(edit);
            state.RequestFocus = true;
            Repaint();
        }

        private void ShowCardReferenceMenu(string nodeId, CardField field, (int Start, int Length) selection, Rect anchor)
        {
            CodeCaseDocument target = document;
            ShowObjectMenu(BranchPlan.Objects, null, item =>
            {
                if (document == target) InsertCardReference(nodeId, field, selection, item);
            }, anchor: anchor);
        }

        private void SetCardContact(string nodeId, Datum item)
        {
            CaseNode node = Node(nodeId);
            if (node?.kind != CaseNodeKind.Conversation || node.contactId == (item?.id ?? "")) return;
            Change("Set conversation contact", () => node.contactId = item?.id ?? "");
        }

        private bool HandleCardDrop(Event input, Rect bounds, int control)
        {
            if (zoom < CardDetailZoom || !bounds.Contains(input.mousePosition) ||
                input.type != EventType.DragUpdated && input.type != EventType.DragPerform) return false;
            Datum item = DraggedReference();
            if (item == null || !(Hit(input.mousePosition, rect => rect, _ => true) is CaseNode node) ||
                !CodeCaseGraphLayout.HasCard(node.kind)) return false;
            CardFieldRect field = CardFields(node, NodeRect(node)).FirstOrDefault(entry => entry.Value.Contains(input.mousePosition));
            if (!IsBody(field.Field) && field.Field != CardField.Contact) return false;
            var type = new Parameter("", field.Field == CardField.Contact ? DataKind.Person : DataKind.Any);
            bool accepted = AcceptsValue(type, item);
            bool perform = input.type == EventType.DragPerform;
            DragAndDrop.visualMode = accepted ? DragAndDropVisualMode.Link : DragAndDropVisualMode.Rejected;
            DragAndDrop.activeControlID = accepted && !perform ? control : 0;
            cardDropNodeId = accepted && !perform ? node.id : "";
            cardDropField = field.Field;
            if (accepted && perform)
            {
                var selection = (Start: 0, Length: 0);
                if (IsBody(field.Field))
                {
                    string key = CardControlName(node.id, field.Field);
                    InlineObjectState state = InlineState(key, ReadCardSource(node, field.Field));
                    selection = InlineDropRange(state, field.Value, cardInlineStyle, FocusedTextEditor(key)?.scrollOffset ?? Vector2.zero,
                        input.mousePosition);
                }
                DragAndDrop.AcceptDrag();
                AssignReference(value =>
                {
                    if (field.Field == CardField.Contact)
                    {
                        SetCardContact(node.id, value);
                        CaseNode selected = Node(node.id);
                        if (selected != null) SelectNode(selected);
                    }
                    else InsertCardReference(node.id, field.Field, selection, value);
                }, item);
            }
            input.Use();
            Repaint();
            return true;
        }

        private void DrawCardDropBorder(int control)
        {
            if (DragAndDrop.activeControlID != control || string.IsNullOrEmpty(cardDropNodeId) || !(Node(cardDropNodeId) is CaseNode node)) return;
            CardFieldRect field = CardFields(node, NodeRect(node)).FirstOrDefault(item => item.Field == cardDropField);
            if (field.Field != CardField.None && field.Value.Contains(Event.current.mousePosition))
            {
                DrawBorder(field.Value, new Color(0.43f, 0.74f, 0.83f));
                if (IsBody(field.Field))
                {
                    string key = CardControlName(node.id, field.Field);
                    InlineObjectState state = InlineState(key, ReadCardSource(node, field.Field));
                    DrawInlineInsertionCaret(state, field.Value, cardInlineStyle, FocusedTextEditor(key)?.scrollOffset ?? Vector2.zero, Event.current.mousePosition);
                }
            }
        }
    }
}
