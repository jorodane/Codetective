using System;
using System.Collections.Generic;
using Codetective.Gameplay;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    // IDs remain stable when the library is reordered or a display name changes.
    [CustomPropertyDrawer(typeof(VisitorActionRef))]
    internal sealed class VisitorActionRefDrawer : PropertyDrawer
    {
        public override void OnGUI(Rect rect, SerializedProperty property, GUIContent label)
        {
            var profile = property.serializedObject.targetObject as CharacterProfileAsset;
            var library = profile?.manner.routine?.library;
            var id = property.FindPropertyRelative("id");
            if (library == null || property.serializedObject.isEditingMultipleObjects)
            {
                EditorGUI.PropertyField(rect, id, label);
                return;
            }
            string path = property.propertyPath;
            var pool = path.Contains(".idle.") ? library.idle :
                path.Contains(".speaking.") ? library.speaking :
                path.Contains(".listening.") ? library.listening : library.seats;
            label = EditorGUI.BeginProperty(rect, label, property);
            var choices = new GestureChoices("없음");
            choices.Add(pool, "", true);
            choices.Draw(rect, label, id);
            EditorGUI.EndProperty();
        }
    }

    internal sealed class GestureChoices
    {
        private readonly List<string> ids = new List<string> { "" };
        private readonly List<string> labels;

        public GestureChoices(string first) => labels = new List<string> { first };

        public void Add(string id, string label)
        {
            if (string.IsNullOrEmpty(id) || ids.Contains(id)) return;
            ids.Add(id);
            labels.Add(label);
        }

        public void Add(VisitorGesture[] pool, string prefix, bool automatic = false)
        {
            foreach (var gesture in pool ?? Array.Empty<VisitorGesture>())
            {
                if (gesture == null || !gesture.HasPose || (automatic && gesture.cueOnly)) continue;
                Add(gesture.id, prefix + (string.IsNullOrEmpty(gesture.title) ? gesture.id : gesture.title));
            }
        }

        public void Draw(Rect rect, GUIContent label, SerializedProperty id)
        {
            string current = id.stringValue ?? "";
            if (!ids.Contains(current)) Add(current, "미등록 · " + current);
            int selected = ids.IndexOf(current);
            int next = EditorGUI.Popup(rect, label, selected, labels.ConvertAll(title => new GUIContent(title)).ToArray());
            if (next >= 0 && next != selected) id.stringValue = ids[next];
        }
    }
}
