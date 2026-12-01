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
        private readonly Dictionary<string, bool> objectSections = new Dictionary<string, bool>(StringComparer.Ordinal);
        private string selectedField = "";
        private bool showLocalization;

        private EntitySchema[] ObjectSchemas() => BranchPlan.Schemas.All
            .OrderBy(schema => BranchPlan.SchemaName(schema.Id), StringComparer.Ordinal).ToArray();

        private void AddCaseObject()
        {
            var menu = new GenericMenu();
            foreach (EntitySchema schema in ObjectSchemas())
                menu.AddItem(new GUIContent(MenuText(BranchPlan.SchemaName(schema.Id))), dataType == schema.Id, () => Create(schema));
            menu.ShowAsContext();

            void Create(EntitySchema schema)
            {
                var item = new CaseObject { id = NewId("data"), schema = schema.Id, label = "새 " + BranchPlan.SchemaName(schema.Id) };
                Change("Add case object", () => document.objects.Add(item));
                if (dataType != AllData) dataType = item.schema;
                search = "";
                SelectObject(item);
            }
        }

        private void DrawCaseObject(CaseObject item)
        {
            EntitySchema schema = BranchPlan.Schemas.Find(item.schema);
            using (new GUILayout.VerticalScope(GUI.skin.box))
            {
                EditorGUILayout.LabelField("기본 정보", EditorStyles.boldLabel);
                EntitySchema[] choices = ObjectSchemas();
                string[] names = new[] { "자료형 선택" }.Concat(choices.Select(choice => BranchPlan.SchemaName(choice.Id))).ToArray();
                int current = Array.IndexOf(choices, schema) + 1;
                int selected = EditorGUILayout.Popup("자료형", current, names);
                if (selected != current && selected > 0)
                {
                    Change("Change case object type", () => item.schema = choices[selected - 1].Id);
                    if (dataType != AllData) dataType = item.schema;
                    selectedField = "";
                }
                string label = EditorGUILayout.TextField("표시 이름", item.label ?? "");
                if (label != (item.label ?? "")) Change("Rename case object", () => item.label = label);
                bool known = EditorGUILayout.Toggle("처음부터 알려짐", item.knownAtStart);
                if (known != item.knownAtStart) Change("Edit initial discovery", () => item.knownAtStart = known);
                showLocalization = EditorGUILayout.Foldout(showLocalization, "현지화", true);
                if (showLocalization)
                {
                    string labelKey = EditorGUILayout.TextField("번역 키", item.labelKey ?? "");
                    if (labelKey != (item.labelKey ?? "")) Change("Edit case object translation", () => item.labelKey = labelKey);
                }
            }

            if (schema == null)
            {
                EditorGUILayout.HelpBox("이 자료에 사용할 스키마를 위에서 선택하세요. 공용 스키마는 케이스 설정의 공용 세계에서 가져옵니다.", MessageType.Warning);
                return;
            }

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("초기 속성", EditorStyles.boldLabel);
            CaseField[] authored = item.fields ?? Array.Empty<CaseField>();
            var effective = new HashSet<VariableDefinition>(schema.EffectiveVariables.Where(field => field.Getter == null));
            foreach (EntitySchema section in schema.Lineage().Reverse())
            {
                VariableDefinition[] fields = section.Variables.Where(effective.Contains).ToArray();
                if (fields.Length == 0) continue;
                string sectionKey = item.id + "/" + section.Id;
                bool expanded = objectSections.TryGetValue(sectionKey, out bool stored) ? stored :
                    section == schema || fields.Any(field => FindBinding(authored, schema, field) != null);
                using (new GUILayout.VerticalScope(GUI.skin.box))
                {
                    bool open = EditorGUILayout.Foldout(expanded, BranchPlan.SchemaName(section.Id), true);
                    if (open != expanded) objectSections[sectionKey] = open;
                    if (!open) continue;
                    foreach (VariableDefinition field in fields)
                        DrawSchemaField(item, schema, field, FindBinding(authored, schema, field));
                }
            }

            foreach (CaseField field in authored.Where(field => field != null))
            {
                VariableDefinition definition = schema.FindVariable(field.code);
                if (definition != null && definition.Getter == null) continue;
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("현재 자료형에 없는 속성 · " + field.code, EditorStyles.wordWrappedLabel);
                    if (GUILayout.Button("제거", GUILayout.Width(42)))
                        Change("Remove unused case field", () => item.fields = item.fields.Where(entry => entry != field).ToArray());
                }
            }
        }

        private static CaseField FindBinding(CaseField[] authored, EntitySchema schema, VariableDefinition field) =>
            authored.LastOrDefault(entry => entry != null && schema.FindVariable(entry.code)?.Code == field.Code);

        private void DrawSchemaField(CaseObject item, EntitySchema schema, VariableDefinition field, CaseField binding)
        {
            var type = new Parameter(field.Code, field.Kind, field.SchemaId);
            Datum value = binding?.value ?? field.DefaultValue ?? Datum.Empty;
            string label = field.LabelFor(CommandLocale.Korean);
            if (string.IsNullOrWhiteSpace(label)) label = field.NameFor(CommandLocale.Korean);
            bool selected = selectedField == field.Code;
            if (DataRow(label, ValueSummary(value), selected, 26)) selectedField = selected ? "" : field.Code;
            if (!selected) return;

            using (new GUILayout.VerticalScope(GUI.skin.box))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(TypeLabel(type), EditorStyles.wordWrappedLabel, GUILayout.MinWidth(0));
                    if (binding != null && GUILayout.Button("기본값 복원", GUILayout.Width(74))) SetValue(null);
                }
                if (value.kind != DataKind.Empty && !AcceptsValue(type, value))
                {
                    EditorGUILayout.HelpBox("저장된 값의 자료형이 다릅니다. 값을 다시 선택하거나 기본값으로 돌리세요.", MessageType.Warning);
                    value = field.DefaultValue;
                }
                bool narrative = field.Code == "description" || field.Code == "content" || field.Code == "note";
                DrawTypedValue(item.id + "." + item.schema + "." + field.Code, type, value, SetValue, narrative: narrative, fieldLabel: label);
            }

            void SetValue(Datum next)
            {
                Change("Edit case object field", () =>
                {
                    var fields = (item.fields ?? Array.Empty<CaseField>()).Where(entry => entry != null &&
                        schema.FindVariable(entry.code)?.Code != field.Code);
                    if (next != null) fields = fields.Append(new CaseField { code = field.Code, value = next });
                    item.fields = fields.ToArray();
                });
            }
        }

        private string ValueSummary(Datum value)
        {
            switch (value.kind)
            {
                case DataKind.Empty: return "미설정";
                case DataKind.Boolean: return value.number != 0 ? "예" : "아니오";
                case DataKind.Number: return value.number.ToString(System.Globalization.CultureInfo.CurrentCulture);
                case DataKind.Text:
                    string text = ObjectReferenceText.PlainText(string.IsNullOrEmpty(value.text) ? value.label : value.text);
                    return string.IsNullOrWhiteSpace(text) ? "비어 있음" : text.Split('\n')[0];
                case DataKind.Array:
                case DataKind.Dictionary:
                    try { return (value.Elements.Length / (value.kind == DataKind.Dictionary ? 2 : 1)) + "개"; }
                    catch (CommandException) { return "확인 필요"; }
                default:
                    return BranchPlan.Object(value.id)?.label ?? (string.IsNullOrEmpty(value.id) ? "미설정" : "연결 확인");
            }
        }

        private string TypeLabel(Parameter type)
        {
            if (DataTypes.IsArray(type.SchemaId)) return TypeLabel(DataTypes.Parameter("", type.SchemaId.Substring(0, type.SchemaId.Length - 2))) + " 목록";
            string[] pair = DataTypes.DictionaryTypes(type.SchemaId);
            if (pair != null) return TypeLabel(DataTypes.Parameter("", pair[0])) + " → " + TypeLabel(DataTypes.Parameter("", pair[1]));
            if (!string.IsNullOrEmpty(type.SchemaId)) return BranchPlan.SchemaName(type.SchemaId);
            return CommandVocabulary.KindName(type.Kind, CommandLocale.Korean);
        }

        private bool AcceptsValue(Parameter type, Datum value)
        {
            try
            {
                return BranchPlan.Schemas.Accepts(type.Kind, type.SchemaId, value, id =>
                    BranchPlan.Schema(id) is EntitySchema actual ? new Entity(id, "", actual) : null);
            }
            catch (CommandException) { return false; }
        }
    }
}
