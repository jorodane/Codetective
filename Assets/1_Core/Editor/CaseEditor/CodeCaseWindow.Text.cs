using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    public sealed partial class CodeCaseWindow
    {
        private string activeText;
        private int textSelectionStart, textSelectionLength;

        private void DrawLinkedText(SerializedProperty field, float minimumHeight)
        {
            string path = field.propertyPath;
            field.stringValue = DrawLinkedText(path, field.stringValue, minimumHeight, text => SetSerializedText(path, text));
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
            ObjectReferenceText body = ObjectReferenceText.Parse(source);
            GUI.SetNextControlName(key);
            string text = GUILayout.TextArea(body.Text, WrappedTextArea, GUILayout.MinHeight(minimumHeight), GUILayout.ExpandWidth(true));
            bool changed = text != body.Text;
            int editStart = activeText == key ? textSelectionStart : int.MaxValue;
            if (GUI.GetNameOfFocusedControl() == key && GUIUtility.keyboardControl != 0)
            {
                var editor = (TextEditor)GUIUtility.GetStateObject(typeof(TextEditor), GUIUtility.keyboardControl);
                activeText = key;
                textSelectionStart = Mathf.Clamp(Mathf.Min(editor.cursorIndex, editor.selectIndex), 0, text.Length);
                textSelectionLength = Mathf.Clamp(Mathf.Abs(editor.selectIndex - editor.cursorIndex), 0, text.Length - textSelectionStart);
                editStart = Mathf.Min(editStart, textSelectionStart);
            }
            if (changed) body = body.WithText(text, editStart);

            for (int i = 0; i < body.Spans.Count; i++)
            {
                int index = i;
                ObjectReferenceSpan span = body.Spans[i];
                Datum item = BranchPlan.Object(span.Id);
                string caption = body.Text.Substring(span.Start, span.Length);
                using (new EditorGUILayout.HorizontalScope())
                {
                    string label = item == null ? caption + " · 연결할 자료 없음" :
                        "↳ " + (caption == item.label ? "" : caption + " → ") + ObjectLabel(item);
                    if (GUILayout.Button(label, WrappedButton, GUILayout.MinWidth(0)))
                        ShowObjectMenu(BranchPlan.Objects, span.Id, selected => applyFromMenu(body.InsertReference(span.Start,
                            span.Length, selected.id, caption).ToSource()));
                    if (GUILayout.Button(new GUIContent("×", "본문에서 자료 연결 해제"), GUILayout.Width(25)))
                        return body.RemoveReference(index).ToSource();
                }
            }

            if (GUILayout.Button("본문에 자료 넣기", EditorStyles.miniButton))
            {
                int start = activeText == key ? Mathf.Clamp(textSelectionStart, 0, text.Length) : text.Length;
                int length = activeText == key ? Mathf.Clamp(textSelectionLength, 0, text.Length - start) : 0;
                string selection = text.Substring(start, length);
                ShowObjectMenu(BranchPlan.Objects, null, item =>
                {
                    string label = ObjectReferenceText.IsReferenceLabel(selection) ? selection : ReferenceLabel(item);
                    applyFromMenu(body.InsertReference(start, length, item.id, label).ToSource());
                    activeText = null;
                });
            }
            return changed ? body.ToSource() : source ?? "";
        }

        private string ObjectLabel(Datum item) => item.label + " · " + BranchPlan.SchemaName(item.schemaId);

        private static string ReferenceLabel(Datum item)
        {
            string label = (item.label ?? "").Replace('[', '［').Replace(']', '］').Replace('\r', ' ').Replace('\n', ' ');
            return string.IsNullOrWhiteSpace(label) ? "자료" : label;
        }

        private void ShowObjectMenu(IEnumerable<Datum> items, string selectedId, Action<Datum> choose, Parameter type = null)
        {
            var menu = new GenericMenu();
            foreach (var (item, label) in NamedObjects(items))
            {
                menu.AddItem(new GUIContent(label), item.id == selectedId, () =>
                {
                    Guard(() => choose(item));
                    Repaint();
                });
            }
            AddCreateObjectItems(menu, "새 자료 만들기/", type ?? new Parameter("", DataKind.Any), choose);
            menu.ShowAsContext();
        }

        private void AddCreateObjectItems(GenericMenu menu, string prefix, Parameter type, Action<Datum> bind)
        {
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
