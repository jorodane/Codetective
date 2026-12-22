using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    public sealed partial class CodeCaseWindow
    {
        private void DrawLinkedText(SerializedProperty field, float minimumHeight)
        {
            string path = field.propertyPath;
            string edited = DrawLinkedText(path, field.stringValue, minimumHeight, text => SetSerializedText(path, text));
            if (edited != field.stringValue) field.stringValue = edited;
        }

        private void SetSerializedText(string path, string text)
        {
            using var edits = new SerializedObject(this);
            SerializedProperty target = edits.FindProperty(path);
            if (target == null) return;
            target.stringValue = text;
            if (edits.ApplyModifiedProperties()) Edited();
        }

        private string DrawLinkedText(string key, string source, float minimumHeight, Action<string> applyFromMenu)
        {
            inspectorInlineStyle ??= InlineObjectStyle(WrappedTextArea);
            InlineObjectState state = InlineState(key, source);
            float height = Mathf.Max(minimumHeight, inspectorInlineStyle.CalcHeight(new GUIContent(state.Text.Display),
                Mathf.Max(40f, inspectorContentWidth - 12f)));
            Rect bodyArea = EditorGUILayout.GetControlRect(false, height, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
            int bodyDrop = GUIUtility.GetControlID(FocusType.Passive, bodyArea);
            var referenceType = new Parameter("", DataKind.Any);
            Vector2 scroll = FocusedTextEditor(key)?.scrollOffset ?? Vector2.zero;
            Event input = Event.current;
            if ((input.type == EventType.DragUpdated || input.type == EventType.DragPerform) && bodyArea.Contains(input.mousePosition))
            {
                var at = InlineDropRange(state, bodyArea, inspectorInlineStyle, scroll, input.mousePosition);
                HandleReferenceDrop(bodyArea, bodyDrop, referenceType, Inserter(at));
            }
            if (input.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(bodyArea, EditorGUIUtility.isProSkin ? new Color(0.17f, 0.18f, 0.19f) : new Color(0.95f, 0.95f, 0.95f));
                DrawBorder(bodyArea, EditorGUIUtility.isProSkin ? new Color(0.30f, 0.32f, 0.34f) : new Color(0.66f, 0.67f, 0.68f));
            }
            string edited = DrawInlineObjects(bodyArea, key, source, inspectorInlineStyle, applyFromMenu, EditorGUIUtility.isProSkin,
                pointerVisible: inspectorPointerVisible);
            DrawReferenceDropBorder(bodyArea, bodyDrop);
            if (input.type == EventType.Repaint && DragAndDrop.activeControlID == bodyDrop && inspectorPointerVisible && bodyArea.Contains(input.mousePosition))
                DrawInlineInsertionCaret(state, bodyArea, inspectorInlineStyle, scroll, input.mousePosition);

            Rect insertArea = EditorGUILayout.GetControlRect(false, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
            int insertDrop = GUIUtility.GetControlID(FocusType.Passive, insertArea);
            Action<Datum> insert = Inserter(state.Text.ContentRange(state.Anchor, state.Caret));
            HandleReferenceDrop(insertArea, insertDrop, referenceType, insert);
            if (GUI.Button(insertArea, "본문에 자료 넣기", EditorStyles.miniButton))
                ShowObjectMenu(BranchPlan.Objects, null, insert);
            DrawReferenceDropBorder(insertArea, insertDrop);
            return edited;

            Action<Datum> Inserter((int Start, int Length) range)
            {
                CodeCaseDocument target = document;
                string original = state.Source;
                CodeCaseInlineText text = state.Text;
                return item =>
                {
                    if (this == null || document != target || state.Source != original || item == null || !inlineObjectEditors.ContainsValue(state)) return;
                    int anchor = text.DisplayPosition(range.Start, range.Length > 0 ? -1 : 0);
                    int caret = range.Length > 0 ? text.DisplayPosition(range.Start + range.Length, 1) : anchor;
                    CaseInlineEdit edit = text.InsertObject(anchor, caret, item.id, ReferenceLabel(item));
                    state.Apply(edit);
                    state.RequestFocus = true;
                    applyFromMenu(state.Source);
                    Repaint();
                };
            }
        }

        private string ObjectLabel(Datum item) => item.label + " · " + BranchPlan.SchemaName(item.schemaId);

        private static string ReferenceLabel(Datum item)
        {
            string label = (item.label ?? "").Replace('[', '［').Replace(']', '］').Replace('\r', ' ').Replace('\n', ' ');
            return string.IsNullOrWhiteSpace(label) ? "자료" : label;
        }

        private void ShowObjectMenu(IEnumerable<Datum> items, string selectedId, Action<Datum> choose, Parameter type = null,
            bool allowEmpty = false, Rect? anchor = null)
        {
            var menu = new GenericMenu();
            if (allowEmpty)
                menu.AddItem(new GUIContent("없음"), string.IsNullOrEmpty(selectedId), () => Guard(() => choose(null)));
            foreach (var (item, label) in NamedObjects(items))
            {
                menu.AddItem(new GUIContent(label), item.id == selectedId, () =>
                {
                    Guard(() => choose(item));
                    Repaint();
                });
            }
            AddCreateObjectItems(menu, "새 자료 만들기/", type ?? new Parameter("", DataKind.Any), choose);
            if (anchor.HasValue) menu.DropDown(anchor.Value);
            else menu.ShowAsContext();
        }

        private void AddCreateObjectItems(GenericMenu menu, string prefix, Parameter type, Action<Datum> bind)
        {
            if (IsStandaloneGraph) return;
            foreach (EntitySchema schema in ObjectSchemas().Where(schema => AcceptsValue(type, ObjectReference(schema))))
            {
                string label = MenuText(BranchPlan.SchemaName(schema.Id));
                menu.AddItem(new GUIContent(prefix + label), false, () => Guard(() => CreateObject(schema, bind)));
            }
        }

        private IEnumerable<(Datum item, string label)> NamedObjects(IEnumerable<Datum> items)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (Datum item in items)
            {
                string label = MenuText(ObjectLabel(item));
                int count = counts.TryGetValue(label, out int previous) ? previous + 1 : 1;
                counts[label] = count;
                yield return (item, count == 1 ? label : label + " (" + count + ")");
            }
        }
    }
}
