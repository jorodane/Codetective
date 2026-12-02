using System;
using System.Collections.Generic;
using System.Globalization;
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
        private readonly HashSet<string> expandedCollections = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, DictionaryEntryDraft> dictionaryDrafts = new Dictionary<string, DictionaryEntryDraft>();
        private GUIStyle collectionCount;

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
                int next = EditorGUILayout.Popup(fieldLabel, current, ValueKindLabels);
                if (next != current)
                {
                    DataKind selection = ValueKinds[next];
                    if (selection == DataKind.Entity)
                        ShowReferenceMenu(type, null, assign);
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
                    string edited;
                    string key = value.textKey ?? "";
                    if (narrative || text.Contains("\n") || ObjectReferenceText.Parse(text).Spans.Count > 0)
                    {
                        EditorGUILayout.LabelField(fieldLabel);
                        edited = DrawLinkedText(path, text, 44, next => assign(Datum.Text(next, value.textKey)));
                        key = EditorGUILayout.TextField("번역 키", key);
                    }
                    else edited = EditorGUILayout.TextField(fieldLabel, text);
                    if (edited != text || key != (value.textKey ?? "")) assign(Datum.Text(edited, key));
                    break;
                case DataKind.Number:
                    CultureInfo culture = CultureInfo.CurrentCulture;
                    string currentNumber = value.kind == DataKind.Number ? value.number.ToString("R", culture) : "";
                    string numberText = EditorGUILayout.DelayedTextField(fieldLabel, currentNumber);
                    if (numberText != currentNumber)
                    {
                        if (allowEmpty && string.IsNullOrWhiteSpace(numberText)) assign(Datum.Empty);
                        else if (double.TryParse(numberText, NumberStyles.Float, culture, out double number) &&
                            !double.IsNaN(number) && !double.IsInfinity(number)) assign(Datum.Number(number));
                        else SetStatus(fieldLabel + "에 숫자를 입력하세요.", MessageType.Warning);
                    }
                    break;
                case DataKind.Boolean:
                    bool state = EditorGUILayout.Toggle(fieldLabel, value.number != 0);
                    if (state != (value.number != 0)) assign(Datum.Boolean(state));
                    break;
                case DataKind.Array:
                case DataKind.Dictionary:
                    DrawTypedCollection(path, type, kind, value, assign, fieldLabel);
                    break;
                case DataKind.Task:
                case DataKind.Protocol:
                    EditorGUILayout.LabelField(fieldLabel, "실행 중에 기록되는 값");
                    break;
                default:
                    DrawObjectPicker(value.id, "자료 선택", type, selected => assign(selected ?? Datum.Empty), allowEmpty, fieldLabel);
                    break;
            }
        }

        private void DrawTypedCollection(string path, Parameter type, DataKind kind, Datum value, Action<Datum> assign, string label)
        {
            Datum[] items = Array.Empty<Datum>();
            string problem = "";
            try { if (value.kind == kind) items = value.Elements; }
            catch (CommandException error)
            {
                problem = error.Message;
            }

            bool isDictionary = kind == DataKind.Dictionary;
            int stride = isDictionary ? 2 : 1;
            string[] pair = DataTypes.DictionaryTypes(type.SchemaId);
            Parameter entryType = DataTypes.IsArray(type.SchemaId) ? DataTypes.Parameter("", type.SchemaId.Substring(0, type.SchemaId.Length - 2)) :
                pair != null ? DataTypes.Parameter("", pair[1]) : new Parameter("", DataKind.Any);
            Parameter keyType = pair != null ? DataTypes.Parameter("", pair[0]) : new Parameter("", DataKind.Any);

            Rect header = EditorGUILayout.GetControlRect(false, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
            const float buttonWidth = 24, countWidth = 36, gap = 4;
            Rect plus = new Rect(header.xMax - buttonWidth, header.y, buttonWidth, header.height);
            Rect count = new Rect(plus.x - gap - countWidth, header.y, countWidth, header.height);
            Rect foldout = new Rect(header.x, header.y, Mathf.Max(0, count.x - gap - header.x), header.height);
            int dropControl = GUIUtility.GetControlID(FocusType.Passive, header);

            if (!isDictionary && string.IsNullOrEmpty(problem) && HandleReferenceDrop(header, dropControl, entryType, item =>
                {
                    Save(items.Append(item));
                    expandedCollections.Add(path);
                })) return;

            bool expanded = EditorGUI.Foldout(foldout, expandedCollections.Contains(path), new GUIContent(label), true);
            collectionCount ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight, clipping = TextClipping.Clip };
            GUI.Label(count, new GUIContent(string.IsNullOrEmpty(problem) ? (items.Length / stride).ToString() : "!", problem), collectionCount);
            using (new EditorGUI.DisabledScope(!string.IsNullOrEmpty(problem)))
            {
                if (GUI.Button(plus, new GUIContent("+", "항목 추가"), EditorStyles.miniButton))
                {
                    expandedCollections.Add(path);
                    if (isDictionary)
                    {
                        if (!dictionaryDrafts.ContainsKey(path))
                            dictionaryDrafts[path] = new DictionaryEntryDraft { Key = NewValue(ValueKind(keyType)), Value = NewValue(ValueKind(entryType)) };
                    }
                    else
                    {
                        DataKind elementKind = ValueKind(entryType);
                        Datum initial = NewValue(elementKind);
                        if (initial.kind == DataKind.Empty && elementKind != DataKind.Empty)
                            ShowReferenceMenu(entryType, null, next => Save(items.Append(next)), anchor: plus);
                        else Save(items.Append(initial));
                    }
                    Repaint();
                    return;
                }
            }
            DrawReferenceDropBorder(header, dropControl);

            if (!expanded)
            {
                expandedCollections.Remove(path);
                return;
            }
            expandedCollections.Add(path);
            if (!string.IsNullOrEmpty(problem))
            {
                EditorGUILayout.HelpBox(problem, MessageType.Warning);
                if (GUILayout.Button("비우기", EditorStyles.miniButton)) assign(NewValue(kind));
                return;
            }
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
                        DrawTypedValue(path + "/" + i + "/key", keyType, items[i], next => Replace(index, next),
                            allowEmpty: false, fieldLabel: "키");
                    }
                    DrawTypedValue(path + "/" + i, entryType, items[i + stride - 1], next => Replace(index + stride - 1, next), allowEmpty: false);
                }
            }

            if (isDictionary)
                DrawNewDictionaryEntry(path, keyType, entryType, (key, entry) =>
                    assign(CollectionValue.Create(kind, items.Append(key).Append(entry))));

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
            if (!dictionaryDrafts.TryGetValue(path, out DictionaryEntryDraft draft)) return;
            using (new GUILayout.VerticalScope(GUI.skin.box))
            {
                DrawTypedValue(path + "/new-key", keyType, draft.Key, next => draft.Key = next, allowEmpty: false, fieldLabel: "키");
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
