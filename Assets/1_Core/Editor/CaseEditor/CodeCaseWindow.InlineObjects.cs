using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    public sealed partial class CodeCaseWindow
    {
        private sealed class InlineObjectState
        {
            public CodeCaseInlineText Text;
            public string Source;
            public int Anchor, Caret;
            public bool PendingSelection, RequestFocus;

            public void Load(string source)
            {
                Source = source ?? "";
                Text = CodeCaseInlineText.Parse(Source);
                Anchor = Caret = Text.Display.Length;
                PendingSelection = false;
                RequestFocus = false;
            }

            public void Apply(CaseInlineEdit edit)
            {
                Text = edit.Text; Source = Text.Source;
                Anchor = Caret = edit.Caret;
                PendingSelection = true;
            }

            public void Select(int anchor, int caret)
            {
                (Anchor, Caret) = Text.SnapSelection(anchor, caret);
                PendingSelection = true;
            }
        }

        private readonly struct InlineObjectPiece
        {
            public readonly CaseInlineObject Object;
            public readonly Rect Bounds;
            public InlineObjectPiece(CaseInlineObject item, Rect bounds) { Object = item; Bounds = bounds; }
        }

        private readonly Dictionary<string, InlineObjectState> inlineObjectEditors = new Dictionary<string, InlineObjectState>(StringComparer.Ordinal);
        private GUIStyle inspectorInlineStyle;
        private InlineCaptionPopup pendingCaptionPopup;
        private Rect captionPopupAnchor;

        private InlineObjectState InlineState(string key, string source)
        {
            if (!inlineObjectEditors.TryGetValue(key, out InlineObjectState state))
                inlineObjectEditors.Add(key, state = new InlineObjectState());
            if (state.Text == null || state.Source != (source ?? ""))
            {
                state.Load(source);
                state.PendingSelection = FocusedTextEditor(key) != null;
            }
            return state;
        }

        private static TextEditor FocusedTextEditor(string key) => Event.current != null && GUIUtility.keyboardControl != 0 &&
            GUI.GetNameOfFocusedControl() == key ? (TextEditor)GUIUtility.GetStateObject(typeof(TextEditor), GUIUtility.keyboardControl) : null;

        private static GUIStyle InlineObjectStyle(GUIStyle basis)
        {
            // Keep the native font and metrics, but start with an empty style so
            // no normal or high-DPI texture paints over the object blocks.
            var style = new GUIStyle
            {
                font = basis.font, fontSize = basis.fontSize, fontStyle = basis.fontStyle,
                padding = basis.padding, wordWrap = true, richText = false,
                alignment = TextAnchor.UpperLeft, clipping = TextClipping.Clip, stretchWidth = true
            };
            foreach (GUIStyleState state in new[] { style.normal, style.hover, style.active, style.focused,
                style.onNormal, style.onHover, style.onActive, style.onFocused })
                state.textColor = basis.normal.textColor;
            return style;
        }

        private static void SyncTextEditor(TextEditor editor, InlineObjectState state)
        {
            editor.text = state.Text.Display;
            editor.selectIndex = state.Anchor;
            editor.cursorIndex = state.Caret;
            state.PendingSelection = false;
        }

        private static void ReadTextSelection(TextEditor editor, InlineObjectState state, int direction = 0)
        {
            (state.Anchor, state.Caret) = state.Text.SnapSelection(editor.selectIndex, editor.cursorIndex, direction);
            if (editor.selectIndex != state.Anchor) editor.selectIndex = state.Anchor;
            if (editor.cursorIndex != state.Caret) editor.cursorIndex = state.Caret;
        }

        private string DrawInlineObjects(Rect area, string key, string source, GUIStyle style,
            Action<string> applyFromMenu, bool dark, bool focus = false, bool pointerVisible = true)
        {
            InlineObjectState state = InlineState(key, source);
            state.RequestFocus |= focus;
            TextEditor editor = FocusedTextEditor(key);
            if (editor != null)
            {
                if (state.PendingSelection) SyncTextEditor(editor, state);
                else ReadTextSelection(editor, state);
            }

            Event input = Event.current;
            // Unity 6.3 keeps GUIUtility's composition accessor internal.
            // Use the public engine IME buffer (not legacy key polling), and
            // only consult it for the field that owns the native text editor.
            string composition = editor != null ? UnityEngine.Input.compositionString ?? "" : "";
            bool composing = composition.Length > 0;
            int direction = input.type == EventType.KeyDown ?
                input.keyCode == KeyCode.LeftArrow ? -1 : input.keyCode == KeyCode.RightArrow ? 1 : 0 : 0;
            Vector2 scroll = editor != null ? editor.scrollOffset : Vector2.zero;
            (int Anchor, int Caret)? pointerSelection = null;
            bool context = input.type == EventType.ContextClick;
            bool click = input.type == EventType.MouseDown && input.button == 0 && !input.shift && !input.alt;
            if (GUI.enabled && pointerVisible && area.Contains(input.mousePosition) && (click || context))
            {
                InlineObjectPiece? piece = HitInlineObject(state.Text, area, style, scroll, input.mousePosition);
                if (piece.HasValue)
                {
                    CaseInlineObject item = piece.Value.Object;
                    pointerSelection = (item.Start, item.End);
                    state.RequestFocus = true;
                    if (context)
                    {
                        ShowInlineObjectMenu(state, item, piece.Value.Bounds, applyFromMenu);
                        input.Use();
                    }
                    else RevealInlineObject(item.Reference.Id);
                    Repaint();
                }
                else if (click && editor == null && input.clickCount == 1)
                {
                    // An inactive field displays the start of its document, even
                    // if the native control previously scrolled while editing it.
                    int at = NearestInlineBoundary(state.Text, area, style, Vector2.zero, input.mousePosition);
                    pointerSelection = (at, at);
                }
            }
            if (GUI.enabled && editor != null && !state.PendingSelection && !composing)
            {
                string originalSource = state.Source;
                HandleInlineObjectKeys(state, input);
                if (state.Source != originalSource) GUI.changed = true;
            }

            if (editor != null && state.PendingSelection) SyncTextEditor(editor, state);
            int oldAnchor = state.Anchor, oldCaret = state.Caret;
            int hint = Math.Min(oldAnchor, oldCaret);
            if (input.type == EventType.KeyDown && input.keyCode == KeyCode.Backspace && oldAnchor == oldCaret)
                hint = Math.Max(0, hint - 1);
            string before = state.Text.Display;

            if (input.type == EventType.Repaint)
            {
                // The IME's pending composition shifts subsequent glyphs but is
                // not saved into the case until the native editor commits it.
                CodeCaseInlineText painting = state.Text;
                if (composing)
                    painting = painting.Replace(state.Anchor, state.Caret, new ObjectReferenceText(composition)).Text;
                DrawInlineObjectBlocks(painting, area, style, scroll, dark);
            }

            GUI.SetNextControlName(key);
            string next = GUI.TextArea(area, before, style);
            if (state.RequestFocus && GUI.GetNameOfFocusedControl() != key)
                GUI.FocusControl(key);
            editor = FocusedTextEditor(key);
            if (editor != null)
            {
                state.RequestFocus = false;
                editor.DetectFocusChange();
                EditorGUIUtility.editingTextField = true;
                if (next != before)
                {
                    state.Apply(state.Text.ApplyNativeEdit(next, oldAnchor, oldCaret, editor.cursorIndex, hint));
                    GUI.changed = true;
                }
                if (pointerSelection.HasValue)
                    state.Select(pointerSelection.Value.Anchor, pointerSelection.Value.Caret);
                if (state.PendingSelection) SyncTextEditor(editor, state);
                else ReadTextSelection(editor, state, direction);
            }
            else if (pointerSelection.HasValue)
                state.Select(pointerSelection.Value.Anchor, pointerSelection.Value.Caret);
            if (input.type == EventType.Repaint && !composing)
                DrawInlineObjectTooltip(state.Text, area, style, editor != null ? scroll : Vector2.zero);
            return state.Source;
        }

        private void HandleInlineObjectKeys(InlineObjectState state, Event input)
        {
            string command = null;
            if (input.type == EventType.ValidateCommand || input.type == EventType.ExecuteCommand)
                command = input.commandName;
            else if (input.type == EventType.KeyDown && (input.control || input.command) && !input.alt)
            {
                switch (input.keyCode)
                {
                    case KeyCode.A: command = "SelectAll"; break;
                    case KeyCode.C: command = "Copy"; break;
                    case KeyCode.X: command = "Cut"; break;
                    case KeyCode.V: command = "Paste"; break;
                }
            }
            if (command == "Copy" || command == "Cut" || command == "Paste" || command == "SelectAll")
            {
                if (input.type != EventType.ValidateCommand)
                {
                    if (command == "SelectAll") state.Select(0, state.Text.Display.Length);
                    else if (command == "Paste")
                    {
                        try
                        {
                            ObjectReferenceText value = CodeCaseInlineClipboard.Read(GUIUtility.systemCopyBuffer ?? "");
                            if (value.Text.Length > 0)
                                state.Apply(state.Text.Replace(state.Anchor, state.Caret, value));
                        }
                        catch (CommandException error) { SetStatus(error.Message, MessageType.Warning); }
                    }
                    else if (state.Anchor != state.Caret)
                    {
                        ObjectReferenceText selection = state.Text.Copy(state.Anchor, state.Caret);
                        GUIUtility.systemCopyBuffer = CodeCaseInlineClipboard.Copy(selection);
                        if (command == "Cut")
                            state.Apply(state.Text.Replace(state.Anchor, state.Caret, new ObjectReferenceText("")));
                    }
                }
                input.Use();
                Repaint();
                return;
            }
            if (input.type != EventType.KeyDown || state.Anchor != state.Caret ||
                input.keyCode != KeyCode.Backspace && input.keyCode != KeyCode.Delete) return;
            if (!state.Text.TryDeleteObject(state.Caret, input.keyCode == KeyCode.Backspace, out CaseInlineEdit edit)) return;
            state.Apply(edit);
            input.Use();
            Repaint();
        }

        private void RevealInlineObject(string id)
        {
            if (BranchPlan.Object(id) != null) PingReference(id);
            else SetStatus("연결된 자료를 찾을 수 없습니다. 블럭의 우클릭 메뉴로 다시 연결하세요.", MessageType.Warning);
        }

        private void ShowInlineObjectMenu(InlineObjectState state, CaseInlineObject item, Rect anchor, Action<string> apply)
        {
            CodeCaseDocument target = document;
            CodeCaseInlineText original = state.Text;
            string originalSource = state.Source;
            string label = original.Content.Text.Substring(item.Reference.Start, item.Reference.Length);
            Rect screenAnchor = new Rect(GUIUtility.GUIToScreenPoint(anchor.position), anchor.size);
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("자료 보기"), false, () => { if (document == target) RevealInlineObject(item.Reference.Id); });
            menu.AddItem(new GUIContent("다른 자료로 연결"), false, () =>
                ShowObjectMenu(BranchPlan.Objects, item.Reference.Id, selected => Apply(original.ReplaceObject(item, selected.id, label))));
            menu.AddItem(new GUIContent("표시 문구 변경"), false, () =>
            {
                if (this == null || document != target || !inlineObjectEditors.ContainsValue(state)) return;
                captionPopupAnchor = screenAnchor;
                pendingCaptionPopup = new InlineCaptionPopup(label, name => Apply(original.ReplaceObject(item, item.Reference.Id, name)));
                Repaint();
            });
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("일반 글자로 바꾸기"), false, () => Apply(original.Unlink(item)));
            menu.AddItem(new GUIContent("블럭 삭제"), false, () => Apply(original.Replace(item.Start, item.End, new ObjectReferenceText(""))));
            menu.ShowAsContext();

            void Apply(CaseInlineEdit edit)
            {
                if (this == null || document != target || state.Source != originalSource || !inlineObjectEditors.ContainsValue(state)) return;
                state.Apply(edit);
                state.RequestFocus = true;
                apply(state.Source);
                Repaint();
            }
        }

        private void OpenPendingCaptionPopup()
        {
            if (pendingCaptionPopup == null || Event.current.type == EventType.Layout) return;
            InlineCaptionPopup popup = pendingCaptionPopup;
            pendingCaptionPopup = null;
            PopupWindow.Show(new Rect(GUIUtility.ScreenToGUIPoint(captionPopupAnchor.position), captionPopupAnchor.size), popup);
        }

        private sealed class InlineCaptionPopup : PopupWindowContent
        {
            private string caption;
            private readonly Action<string> apply;
            public InlineCaptionPopup(string caption, Action<string> apply) { this.caption = caption; this.apply = apply; }
            public override Vector2 GetWindowSize() => new Vector2(300, 78);
            public override void OnGUI(Rect rect)
            {
                EditorGUILayout.LabelField("블럭에 표시할 문구", EditorStyles.miniBoldLabel);
                caption = EditorGUILayout.TextField(caption);
                bool valid = ObjectReferenceText.IsReferenceLabel(caption);
                using (new EditorGUI.DisabledScope(!valid))
                    if (GUILayout.Button("적용") || valid && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Return)
                    {
                        apply(caption);
                        editorWindow.Close();
                        if (Event.current.type == EventType.KeyDown) Event.current.Use();
                    }
            }
        }

        private void DrawInlineObjectPreview(Rect area, string source, string emptyLabel, GUIStyle style, bool dark)
        {
            CodeCaseInlineText text = CodeCaseInlineText.Parse(source);
            DrawInlineObjectBlocks(text, area, style, Vector2.zero, dark);
            GUI.Label(area, string.IsNullOrEmpty(text.Display) ? emptyLabel : text.Display, style);
            DrawInlineObjectTooltip(text, area, style, Vector2.zero);
        }

        private void DrawInlineObjectBlocks(CodeCaseInlineText text, Rect area, GUIStyle style, Vector2 scroll, bool dark)
        {
            foreach (InlineObjectPiece piece in InlineObjectPieces(text, area, style, scroll))
            {
                bool missing = BranchPlan.Object(piece.Object.Reference.Id) == null;
                bool hover = piece.Bounds.Contains(Event.current.mousePosition);
                Color fill = missing ? new Color(0.46f, 0.24f, 0.22f) :
                    dark ? (hover ? new Color(0.49f, 0.37f, 0.17f) : new Color(0.35f, 0.28f, 0.15f)) :
                    (hover ? new Color(0.93f, 0.77f, 0.44f) : new Color(0.92f, 0.84f, 0.64f));
                EditorGUI.DrawRect(piece.Bounds, fill);
                DrawBorder(piece.Bounds, missing ? new Color(0.75f, 0.38f, 0.32f) :
                    new Color(0.66f, 0.52f, 0.29f));
            }
        }

        private void DrawInlineObjectTooltip(CodeCaseInlineText text, Rect area, GUIStyle style, Vector2 scroll)
        {
            foreach (InlineObjectPiece piece in InlineObjectPieces(text, area, style, scroll))
            {
                EditorGUIUtility.AddCursorRect(piece.Bounds, MouseCursor.Link);
                if (!piece.Bounds.Contains(Event.current.mousePosition)) continue;
                Datum value = BranchPlan.Object(piece.Object.Reference.Id);
                GUI.Label(piece.Bounds, new GUIContent("", (value == null ? "연결할 자료 없음" : ObjectLabel(value)) +
                    "\n클릭: 자료 보기 · 우클릭: 블럭 편집"), GUIStyle.none);
            }
        }

        private static InlineObjectPiece? HitInlineObject(CodeCaseInlineText text, Rect area, GUIStyle style, Vector2 scroll, Vector2 pointer)
        {
            foreach (InlineObjectPiece piece in InlineObjectPieces(text, area, style, scroll))
                if (piece.Bounds.Contains(pointer)) return piece;
            return null;
        }

        private static IEnumerable<InlineObjectPiece> InlineObjectPieces(CodeCaseInlineText text, Rect area, GUIStyle style, Vector2 scroll)
        {
            if (text.Objects.Count == 0) yield break;
            var content = new GUIContent(text.Display);
            foreach (CaseInlineObject item in text.Objects)
                foreach (Rect bounds in InlineTextRects(content, item.Start, item.End, area, style, scroll))
                    yield return new InlineObjectPiece(item, bounds);
        }

        private static IEnumerable<Rect> InlineTextRects(GUIContent content, int start, int end, Rect area, GUIStyle style, Vector2 scroll)
        {
            if (start == end) yield break;
            Rect clip = style.padding.Remove(area);
            float lineHeight = Mathf.Max(1f, style.lineHeight);
            Vector2 firstPoint = style.GetCursorPixelPosition(area, content, start) - scroll;
            Vector2 lastPoint = style.GetCursorPixelPosition(area, content, end) - scroll;
            if (Mathf.Abs(lastPoint.y - firstPoint.y) < 0.5f && lastPoint.x > firstPoint.x)
            {
                Rect bounds = new Rect(firstPoint.x, firstPoint.y + 1f, lastPoint.x - firstPoint.x, Mathf.Max(1f, lineHeight - 2f));
                if (TryClip(bounds, clip, out Rect visible)) yield return visible;
                yield break;
            }

            // A long caption may wrap at the right edge. Keep the visible
            // pieces on their own lines while treating them as one reference.
            int[] elements = StringInfo.ParseCombiningCharacters(content.text.Substring(start, end - start));
            Rect? row = null;
            for (int i = 0; i < elements.Length; i++)
            {
                int first = start + elements[i], last = i + 1 < elements.Length ? start + elements[i + 1] : end;
                if (content.text[first] == '\n' || content.text[first] == '\r') continue;
                Vector2 left = style.GetCursorPixelPosition(area, content, first) - scroll;
                Vector2 next = style.GetCursorPixelPosition(area, content, last) - scroll;
                float width = Mathf.Abs(next.y - left.y) < 0.5f && next.x >= left.x ? next.x - left.x :
                    Mathf.Max(1f, style.CalcSize(new GUIContent(content.text.Substring(first, last - first))).x - style.padding.horizontal);
                Rect part = new Rect(left.x, left.y + 1f, Mathf.Max(1f, width), Mathf.Max(1f, lineHeight - 2f));
                if (row.HasValue && Mathf.Abs(row.Value.y - part.y) >= 0.5f)
                {
                    if (TryClip(row.Value, clip, out Rect visible)) yield return visible;
                    row = null;
                }
                row = row.HasValue ? Rect.MinMaxRect(Mathf.Min(row.Value.xMin, part.xMin), row.Value.yMin,
                    Mathf.Max(row.Value.xMax, part.xMax), Mathf.Max(row.Value.yMax, part.yMax)) : part;
            }
            if (row.HasValue && TryClip(row.Value, clip, out Rect final)) yield return final;
        }

        private static bool TryClip(Rect rect, Rect clip, out Rect visible)
        {
            float left = Mathf.Max(rect.xMin, clip.xMin), top = Mathf.Max(rect.yMin, clip.yMin);
            float right = Mathf.Min(rect.xMax, clip.xMax), bottom = Mathf.Min(rect.yMax, clip.yMax);
            visible = Rect.MinMaxRect(left, top, Mathf.Max(left, right), Mathf.Max(top, bottom));
            return right > left && bottom > top;
        }

        private static int NearestInlineBoundary(CodeCaseInlineText text, Rect area, GUIStyle style, Vector2 scroll, Vector2 pointer)
        {
            var content = new GUIContent(text.Display);
            int best = 0; float bestRow = float.PositiveInfinity, bestColumn = float.PositiveInfinity;
            float halfLine = style.lineHeight * 0.5f;
            foreach (int position in StringInfo.ParseCombiningCharacters(text.Display).Append(text.Display.Length))
            {
                if (!text.IsBoundary(position)) continue;
                Vector2 point = style.GetCursorPixelPosition(area, content, position) - scroll;
                float row = Mathf.Abs(point.y + halfLine - pointer.y);
                float column = Mathf.Abs(point.x - pointer.x);
                if (row < bestRow - 0.25f || Mathf.Abs(row - bestRow) <= 0.25f && column < bestColumn)
                { best = position; bestRow = row; bestColumn = column; }
            }
            return best;
        }

        private static (int Start, int Length) InlineDropRange(InlineObjectState state, Rect area, GUIStyle style,
            Vector2 scroll, Vector2 pointer)
        {
            int at = NearestInlineBoundary(state.Text, area, style, scroll, pointer);
            int first = Math.Min(state.Anchor, state.Caret), last = Math.Max(state.Anchor, state.Caret);
            if (first != last && at >= first && at <= last) return state.Text.ContentRange(first, last);
            return state.Text.ContentRange(at, at);
        }

        private static void DrawInlineInsertionCaret(InlineObjectState state, Rect area, GUIStyle style, Vector2 scroll, Vector2 pointer)
        {
            var range = InlineDropRange(state, area, style, scroll, pointer);
            int position = state.Text.DisplayPosition(range.Start);
            var content = new GUIContent(state.Text.Display);
            Color accent = new Color(0.54f, 0.88f, 0.66f);
            if (range.Length > 0)
            {
                int end = state.Text.DisplayPosition(range.Start + range.Length);
                foreach (Rect rect in InlineTextRects(content, position, end, area, style, scroll))
                {
                    EditorGUI.DrawRect(rect, new Color(accent.r, accent.g, accent.b, 0.23f));
                    DrawBorder(rect, accent);
                }
                return;
            }
            Vector2 caret = style.GetCursorPixelPosition(area, content, position) - scroll;
            if (TryClip(new Rect(caret.x, caret.y, 2f, style.lineHeight), style.padding.Remove(area), out Rect visible))
                EditorGUI.DrawRect(visible, accent);
        }
    }
}
