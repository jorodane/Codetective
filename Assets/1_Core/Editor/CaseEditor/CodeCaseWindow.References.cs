using System;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    public sealed partial class CodeCaseWindow
    {
        private const string ReferenceDragKey = "Codetective.CaseReference";
        private GUIStyle referenceSelector;
        private bool inspectorPointerVisible;

        private sealed class ReferenceDrag
        {
            public CodeCaseDocument Document;
            public string Id;
        }

        private void StartReferenceDrag(Datum item)
        {
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.SetGenericData(ReferenceDragKey, new ReferenceDrag { Document = document, Id = item.id });
            DragAndDrop.StartDrag(item.label);
        }

        private Datum DraggedReference() => DragAndDrop.GetGenericData(ReferenceDragKey) is ReferenceDrag drag &&
            drag.Document == document ? BranchPlan.Object(drag.Id) : null;

        private void ResetReferenceDragTarget(Event input)
        {
            if (input.type != EventType.DragUpdated && input.type != EventType.DragPerform && input.type != EventType.DragExited) return;
            if (DragAndDrop.GetGenericData(ReferenceDragKey) is ReferenceDrag)
            {
                DragAndDrop.visualMode = DragAndDropVisualMode.Rejected;
                DragAndDrop.activeControlID = 0;
                Repaint();
            }
        }

        private void DrawObjectPicker(string id, string emptyLabel, Parameter type, Action<Datum> assign,
            bool allowEmpty = true, string fieldLabel = "", string displayLabel = null)
        {
            Datum item = BranchPlan.Object(id);
            Rect field = EditorGUILayout.GetControlRect(!string.IsNullOrEmpty(fieldLabel), GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
            if (!string.IsNullOrEmpty(fieldLabel))
                field = EditorGUI.PrefixLabel(field, new GUIContent(fieldLabel));
            Rect selector = new Rect(field.xMax - 19, field.y, 19, field.height);
            int control = GUIUtility.GetControlID(FocusType.Keyboard, field);
            Event input = Event.current;
            bool hovered = inspectorPointerVisible && field.Contains(input.mousePosition);

            if (input.type == EventType.Repaint)
            {
                dataIcon ??= EditorGUIUtility.IconContent("ScriptableObject Icon").image;
                string caption = displayLabel ?? (item != null ? ObjectLabel(item) :
                    string.IsNullOrEmpty(id) ? emptyLabel : "연결할 자료 없음");
                var content = new GUIContent(caption, item != null ? dataIcon : null, item == null ? id ?? "" : ObjectLabel(item));
                bool receiving = hovered && DragAndDrop.activeControlID == control;
                EditorStyles.objectField.Draw(field, content, control, receiving, hovered);
                referenceSelector ??= GUI.skin.FindStyle("ObjectFieldButton") ??
                    EditorGUIUtility.GetBuiltinSkin(EditorSkin.Inspector).FindStyle("ObjectFieldButton");
                GUIStyle button = referenceSelector ?? EditorStyles.miniButton;
                button.Draw(button.margin.Remove(selector), referenceSelector == null ? new GUIContent("◎") : GUIContent.none,
                    control, receiving, hovered && selector.Contains(input.mousePosition));
            }

            if (HandleReferenceDrop(field, control, type, assign) || !GUI.enabled) return;
            if (input.type == EventType.MouseDown && hovered && input.button == 0)
            {
                GUIUtility.keyboardControl = control;
                EditorGUIUtility.editingTextField = false;
                input.Use();
                if (selector.Contains(input.mousePosition) || item == null)
                    ShowReferenceMenu(type, id, assign, allowEmpty, field);
                else PingReference(item.id);
            }
            else if (input.type == EventType.KeyDown && GUIUtility.keyboardControl == control)
            {
                if (input.keyCode == KeyCode.Delete || input.keyCode == KeyCode.Backspace)
                {
                    if (allowEmpty) AssignReference(assign, null);
                    input.Use();
                }
                else if (input.keyCode == KeyCode.Return || input.keyCode == KeyCode.Space)
                {
                    input.Use();
                    ShowReferenceMenu(type, id, assign, allowEmpty, field);
                }
            }
        }

        private void ShowReferenceMenu(Parameter type, string id, Action<Datum> assign, bool allowEmpty = false, Rect? anchor = null) =>
            ShowObjectMenu(BranchPlan.Objects.Where(value => AcceptsValue(type, value)), id, assign, type, allowEmpty, anchor);

        private void SetSerializedReference(string path, Datum item)
        {
            using var edits = new SerializedObject(this);
            SerializedProperty target = edits.FindProperty(path);
            if (target == null) return;
            Datum value = item ?? Datum.Empty;
            SerializedProperty id = target.FindPropertyRelative("id");
            if (item != null && id.stringValue == value.id) return;
            id.stringValue = value.id;
            if (item != null) target.FindPropertyRelative("kind").enumValueIndex = (int)value.kind;
            target.FindPropertyRelative("label").stringValue = value.label;
            target.FindPropertyRelative("labelKey").stringValue = document.objects.Find(candidate => candidate?.id == value.id)?.labelKey ?? value.labelKey;
            target.FindPropertyRelative("text").stringValue = value.text;
            target.FindPropertyRelative("textKey").stringValue = value.textKey;
            target.FindPropertyRelative("schemaId").stringValue = value.schemaId;
            if (edits.ApplyModifiedProperties()) Edited();
        }

        private bool HandleReferenceDrop(Rect field, int control, Parameter type, Action<Datum> assign)
        {
            Event input = Event.current;
            if (!GUI.enabled || !inspectorPointerVisible || !field.Contains(input.mousePosition) ||
                input.type != EventType.DragUpdated && input.type != EventType.DragPerform) return false;
            Datum item = DraggedReference();
            if (item == null) return false;
            bool accepted = AcceptsValue(type, item);
            bool perform = input.type == EventType.DragPerform;
            DragAndDrop.visualMode = accepted ? DragAndDropVisualMode.Link : DragAndDropVisualMode.Rejected;
            DragAndDrop.activeControlID = accepted && !perform ? control : 0;
            if (accepted && perform)
            {
                DragAndDrop.AcceptDrag();
                AssignReference(assign, item);
            }
            input.Use();
            Repaint();
            return accepted && perform;
        }

        private void AssignReference(Action<Datum> assign, Datum value)
        {
            // SerializedProperty owners finish their current GUI pass before a dropped reference is applied.
            CodeCaseDocument target = document;
            EditorApplication.delayCall += () =>
            {
                if (this == null || document != target) return;
                Guard(() => assign(value));
                Repaint();
            };
        }

        private void DrawReferenceDropBorder(Rect field, int control)
        {
            if (Event.current.type == EventType.Repaint && DragAndDrop.activeControlID == control &&
                inspectorPointerVisible && field.Contains(Event.current.mousePosition))
                DrawBorder(field, new Color(0.43f, 0.74f, 0.83f));
        }
    }
}
