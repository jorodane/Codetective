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
        private EntitySchema[] ObjectSchemas() => BranchPlan.Schemas.All
            .OrderBy(schema => BranchPlan.SchemaName(schema.Id), StringComparer.Ordinal).ToArray();

        private void AddCaseObject()
        {
            if (BranchPlan.Schemas.Find(dataType) is EntitySchema selected)
            {
                Create(selected);
                return;
            }
            var menu = new GenericMenu();
            foreach (EntitySchema schema in ObjectSchemas())
                menu.AddItem(new GUIContent(MenuText(BranchPlan.SchemaName(schema.Id))), false, () => Create(schema));
            menu.ShowAsContext();

            void Create(EntitySchema schema)
            {
                var item = new CaseObject { id = NewId("data"), schema = schema.Id, label = "새 " + BranchPlan.SchemaName(schema.Id) };
                Change("Add case object", () => document.objects.Add(item));
                selectedObject = item.id;
                search = "";
            }
        }

        private void DrawCaseObject(CaseObject item)
        {
            EntitySchema schema = BranchPlan.Schemas.Find(item.schema);
            EntitySchema[] choices = ObjectSchemas();
            string[] names = new[] { "자료형 선택" }.Concat(choices.Select(choice => BranchPlan.SchemaName(choice.Id))).ToArray();
            int current = Array.IndexOf(choices, schema) + 1;
            int selected = EditorGUILayout.Popup("자료형", current, names);
            if (selected != current && selected > 0)
            {
                Change("Change case object type", () => item.schema = choices[selected - 1].Id);
                if (dataType != "전체") dataType = item.schema;
            }

            string label = EditorGUILayout.TextField("표시 이름", item.label ?? "");
            if (label != (item.label ?? "")) Change("Rename case object", () => item.label = label);
            string labelKey = EditorGUILayout.TextField("번역 키", item.labelKey ?? "");
            if (labelKey != (item.labelKey ?? "")) Change("Edit case object translation", () => item.labelKey = labelKey);
            bool known = EditorGUILayout.Toggle("처음부터 알려짐", item.knownAtStart);
            if (known != item.knownAtStart) Change("Edit initial discovery", () => item.knownAtStart = known);

            if (schema == null)
            {
                EditorGUILayout.HelpBox("이 자료에 사용할 스키마를 위에서 선택하세요. 공용 스키마는 케이스 설정의 공용 세계에서 가져옵니다.", MessageType.Warning);
                return;
            }

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("초기 속성", EditorStyles.boldLabel);
            CaseField[] authored = item.fields ?? Array.Empty<CaseField>();
            foreach (VariableDefinition field in schema.EffectiveVariables.Where(field => field.Getter == null))
            {
                var type = new Parameter(field.Code, field.Kind, field.SchemaId);
                CaseField binding = authored.LastOrDefault(entry => entry != null && schema.FindVariable(entry.code)?.Code == field.Code);
                Datum value = binding?.value ?? field.DefaultValue;
                string fieldLabel = field.LabelFor(CommandLocale.Korean);
                if (string.IsNullOrWhiteSpace(fieldLabel)) fieldLabel = field.NameFor(CommandLocale.Korean);
                EditorGUILayout.Space(4);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(fieldLabel + " · " + TypeLabel(type), EditorStyles.wordWrappedLabel, GUILayout.MinWidth(0));
                    if (binding != null && GUILayout.Button("기본값", GUILayout.Width(52))) SetValue(null);
                }
                bool useTextArea = field.Code == "description" || field.Code == "content" || field.Code == "note";
                if (value != null && value.kind != DataKind.Empty && !AcceptsValue(type, value))
                {
                    EditorGUILayout.HelpBox("저장된 값의 자료형이 다릅니다. 올바른 값을 지정하거나 기본값으로 되돌리세요.", MessageType.Warning);
                    value = field.DefaultValue;
                }
                DrawTypedValue(item.id + "." + item.schema + "." + field.Code, type, value, SetValue, narrative: useTextArea);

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
