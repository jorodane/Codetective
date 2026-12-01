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
        private static readonly DataKind[] ValueKinds =
            { DataKind.Empty, DataKind.Text, DataKind.Number, DataKind.Boolean, DataKind.Entity, DataKind.Array, DataKind.Dictionary };
        private static readonly string[] ValueKindLabels = ValueKinds.Select(kind => CommandVocabulary.KindName(kind, CommandLocale.Korean)).ToArray();
        private readonly Dictionary<string, DictionaryEntryDraft> dictionaryDrafts = new Dictionary<string, DictionaryEntryDraft>();

        private sealed class DictionaryEntryDraft
        {
            public Datum Key = Datum.Empty;
            public Datum Value = Datum.Empty;
        }

        private static DataKind ValueKind(Parameter type)
        {
            if (DataTypes.IsArray(type.SchemaId)) return DataKind.Array;
            if (DataTypes.DictionaryTypes(type.SchemaId) != null) return DataKind.Dictionary;
            return string.IsNullOrEmpty(type.SchemaId) ? type.Kind : DataKind.Entity;
        }

        private void DrawTypedValue(string path, Parameter type, Datum value, Action<Datum> assign, bool allowEmpty = true,
            bool narrative = false, string fieldLabel = "값")
        {
            value ??= Datum.Empty;
            DataKind kind = ValueKind(type);
            if (kind == DataKind.Any)
            {
                kind = value.CanReferenceEntity ? DataKind.Entity : value.kind;
                int current = Mathf.Max(0, Array.IndexOf(ValueKinds, kind));
                int next = EditorGUILayout.Popup("값 형식", current, ValueKindLabels);
                if (next != current)
                {
                    DataKind selection = ValueKinds[next];
                    if (selection == DataKind.Entity)
                        ShowObjectMenu(BranchPlan.Objects, null, assign);
                    else if (selection != DataKind.Empty || allowEmpty)
                        assign(NewValue(selection));
                    return;
                }
            }

            switch (kind)
            {
                case DataKind.Empty: break;
                case DataKind.Text:
                    string text = value.kind == DataKind.Text ? (string.IsNullOrEmpty(value.text) ? value.label : value.text) ?? "" : "";
                    string edited = narrative || ObjectReferenceText.Parse(text).Spans.Count > 0
                        ? DrawLinkedText(path, text, 52, next => assign(Datum.Text(next, value.textKey)))
                        : EditorGUILayout.TextArea(text, WrappedTextArea, GUILayout.ExpandWidth(true));
                    string key = value.textKey ?? "";
                    if (narrative) key = EditorGUILayout.TextField("번역 키", key);
                    bool setEmpty = value.kind == DataKind.Empty && GUILayout.Button("빈 글로 설정", EditorStyles.miniButton);
                    if (edited != text || key != (value.textKey ?? "") || setEmpty) assign(Datum.Text(edited, key));
                    break;
                case DataKind.Number:
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        double number = EditorGUILayout.DelayedDoubleField(new GUIContent(fieldLabel), value.number);
                        bool setNumber = value.kind == DataKind.Empty && GUILayout.Button("설정", GUILayout.Width(42));
                        if (number != value.number || setNumber) assign(Datum.Number(number));
                    }
                    break;
                case DataKind.Boolean:
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        bool state = EditorGUILayout.Toggle("값", value.number != 0);
                        bool setBoolean = value.kind == DataKind.Empty && GUILayout.Button("설정", GUILayout.Width(42));
                        if (state != (value.number != 0) || setBoolean) assign(Datum.Boolean(state));
                    }
                    break;
                case DataKind.Array:
                case DataKind.Dictionary:
                    DrawTypedCollection(path, type, kind, value, assign);
                    break;
                case DataKind.Task:
                case DataKind.Protocol:
                    EditorGUILayout.LabelField("실행 중에 기록되는 값", EditorStyles.miniLabel);
                    break;
                default:
                    DrawObjectPicker(value.id, "자료 선택", type, selected => assign(selected ?? Datum.Empty), allowEmpty);
                    break;
            }
        }

        private void DrawObjectPicker(string id, string emptyLabel, Parameter type, Action<Datum> assign, bool allowEmpty = true)
        {
            Datum item = BranchPlan.Object(id);
            using (new EditorGUILayout.HorizontalScope())
            {
                string label = item != null ? ObjectLabel(item) : string.IsNullOrEmpty(id) ? emptyLabel : "연결할 자료 없음";
                if (GUILayout.Button(label, WrappedButton, GUILayout.MinWidth(0)))
                    ShowObjectMenu(BranchPlan.Objects.Where(value => AcceptsValue(type, value)), id, assign);
                if (allowEmpty && !string.IsNullOrEmpty(id) && GUILayout.Button(new GUIContent("×", "자료 연결 해제"), GUILayout.Width(25)))
                    assign(null);
            }
        }

        private void DrawTypedCollection(string path, Parameter type, DataKind kind, Datum value, Action<Datum> assign)
        {
            Datum[] items;
            try { items = value.kind == kind ? value.Elements : Array.Empty<Datum>(); }
            catch (CommandException error)
            {
                EditorGUILayout.HelpBox(error.Message, MessageType.Warning);
                if (GUILayout.Button("비우기", EditorStyles.miniButton)) assign(NewValue(kind));
                return;
            }

            bool isDictionary = kind == DataKind.Dictionary;
            string[] pair = DataTypes.DictionaryTypes(type.SchemaId);
            Parameter entryType = DataTypes.IsArray(type.SchemaId) ? DataTypes.Parameter("", type.SchemaId.Substring(0, type.SchemaId.Length - 2)) :
                pair != null ? DataTypes.Parameter("", pair[1]) : new Parameter("", DataKind.Any);
            Parameter keyType = pair != null ? DataTypes.Parameter("", pair[0]) : new Parameter("", DataKind.Any);
            int stride = isDictionary ? 2 : 1;

            for (int i = 0; i < items.Length; i += stride)
            {
                int index = i;
                using (new GUILayout.VerticalScope(GUI.skin.box))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label((i / stride + 1).ToString(), EditorStyles.miniLabel);
                        GUILayout.FlexibleSpace();
                        if (GUILayout.Button(new GUIContent("×", "항목 제거"), GUILayout.Width(25)))
                        {
                            Save(items.Take(index).Concat(items.Skip(index + stride)));
                            foreach (string child in dictionaryDrafts.Keys.Where(key => key.StartsWith(path + "/", StringComparison.Ordinal)).ToArray())
                                dictionaryDrafts.Remove(child);
                        }
                    }
                    if (isDictionary)
                    {
                        EditorGUILayout.LabelField("키", EditorStyles.miniLabel);
                        DrawTypedValue(path + "/" + i + "/key", keyType, items[i], next => Replace(index, next), allowEmpty: false);
                        EditorGUILayout.LabelField("값", EditorStyles.miniLabel);
                    }
                    DrawTypedValue(path + "/" + i, entryType, items[i + stride - 1], next => Replace(index + stride - 1, next), allowEmpty: false);
                }
            }

            if (isDictionary)
            {
                DrawNewDictionaryEntry(path, keyType, entryType, (key, entry) =>
                    assign(CollectionValue.Create(kind, items.Append(key).Append(entry))));
                return;
            }
            if (!GUILayout.Button("항목 추가", EditorStyles.miniButton)) return;
            DataKind elementKind = ValueKind(entryType);
            Datum initial = NewValue(elementKind);
            if (initial.kind == DataKind.Empty && elementKind != DataKind.Empty)
                ShowObjectMenu(BranchPlan.Objects.Where(item => AcceptsValue(entryType, item)), null, next => Save(items.Append(next)));
            else Save(items.Append(initial));

            void Save(IEnumerable<Datum> next) => Guard(() => assign(CollectionValue.Create(kind, next)));
            void Replace(int index, Datum next)
            {
                Datum[] updated = items.ToArray();
                updated[index] = next;
                Save(updated);
            }
        }

        private void DrawNewDictionaryEntry(string path, Parameter keyType, Parameter valueType, Action<Datum, Datum> add)
        {
            if (!dictionaryDrafts.TryGetValue(path, out DictionaryEntryDraft draft))
            {
                if (GUILayout.Button("항목 추가", EditorStyles.miniButton))
                    dictionaryDrafts[path] = new DictionaryEntryDraft { Key = NewValue(ValueKind(keyType)), Value = NewValue(ValueKind(valueType)) };
                return;
            }
            using (new GUILayout.VerticalScope(GUI.skin.box))
            {
                EditorGUILayout.LabelField("키", EditorStyles.miniLabel);
                DrawTypedValue(path + "/new-key", keyType, draft.Key, next => draft.Key = next, allowEmpty: false);
                EditorGUILayout.LabelField("값", EditorStyles.miniLabel);
                DrawTypedValue(path + "/new-value", valueType, draft.Value, next => draft.Value = next, allowEmpty: false);
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(draft.Key.kind == DataKind.Empty || draft.Value.kind == DataKind.Empty))
                        if (GUILayout.Button("추가"))
                            Guard(() =>
                            {
                                add(draft.Key, draft.Value);
                                dictionaryDrafts.Remove(path);
                            });
                    if (GUILayout.Button("취소")) dictionaryDrafts.Remove(path);
                }
            }
        }

        private static Datum NewValue(DataKind kind)
        {
            switch (kind)
            {
                case DataKind.Text:
                case DataKind.Any: return Datum.Text("");
                case DataKind.Number: return Datum.Number(0);
                case DataKind.Boolean: return Datum.Boolean(false);
                case DataKind.Array: return Datum.List();
                case DataKind.Dictionary: return Datum.Dict();
                default: return Datum.Empty;
            }
        }
    }
}
