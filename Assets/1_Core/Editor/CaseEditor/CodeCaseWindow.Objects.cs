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
            var menu = new GenericMenu();
            foreach (EntitySchema schema in ObjectSchemas())
                menu.AddItem(new GUIContent(MenuText(BranchPlan.SchemaName(schema.Id))), dataType == schema.Id, () => CreateObject(schema));
            AddSharedObjectItems(menu);
            menu.ShowAsContext();
        }

        private void AddSharedObjectItems(GenericMenu menu)
        {
            if (IsStandaloneGraph) return;
            if (!document.objects.Any(item => item.id == "hq"))
                menu.AddItem(new GUIContent("공유 자료/작전망/지휘소"), false,
                    () => ImportReference(new CaseObject { id = "hq", schema = "Place", label = "지휘소" }));
            foreach (CodeCaseDocument source in OtherCaseDocuments())
            {
                var texts = new ContentTextCatalog();
                try { texts.Install(source.translations); }
                catch (CommandException) { continue; }
                foreach (CaseObject item in source.objects.Where(item => item != null && !item.shared))
                {
                    string caption = texts.Resolve(item.labelKey, item.label, "ko");
                    string path = "공유 자료/" + MenuText(source.title) + "/" + MenuText(caption) + "  (" + item.id + ")";
                    if (document.objects.Any(existing => existing.id == item.id)) menu.AddDisabledItem(new GUIContent(path));
                    else menu.AddItem(new GUIContent(path), false, () => ImportReference(item, source, texts));
                }
            }
        }

        private System.Collections.Generic.IEnumerable<CodeCaseDocument> OtherCaseDocuments()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:CodeCaseAsset"))
            {
                if (guid == assetGuid) continue;
                var asset = AssetDatabase.LoadAssetAtPath<CodeCaseAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (asset == null) continue;
                CodeCaseDocument source;
                try { source = asset.Read(); }
                catch (CommandException) { continue; }
                yield return source;
            }
        }

        private void ImportReference(CaseObject source, CodeCaseDocument owner = null, ContentTextCatalog texts = null)
        {
            CaseObject SharedCopy(CaseObject original)
            {
                CaseObject copy = JsonUtility.FromJson<CaseObject>(JsonUtility.ToJson(original));
                // Keep the source's fallback readable in an isolated preview without duplicating global translation rows.
                if (texts != null) copy.label = texts.Resolve(original.labelKey, original.label, "ko");
                copy.shared = true;
                copy.knownAtStart = false;
                return copy;
            }
            CaseObject item = SharedCopy(source);
            // An isolated preview has no preceding chapter to resolve the private voice references.
            string[] speakers = (item.recording ?? Array.Empty<RecordingSegment>())
                .Where(s => s != null && s.kind == RecordingPart.Speech && !string.IsNullOrEmpty(s.speakerId))
                .Select(s => s.speakerId).Distinct().ToArray();
            CaseObject[] missing = owner?.objects.Where(o => speakers.Contains(o.id) && BranchPlan.Object(o.id) == null)
                .Select(SharedCopy).ToArray() ?? Array.Empty<CaseObject>();
            Change("Reference campaign object", () =>
            {
                document.objects.AddRange(missing);
                document.objects.Add(item);
            });
            if (dataType != AllData) dataType = item.schema;
            search = "";
            SelectObject(item);
        }

        private void CreateObject(EntitySchema schema, Action<Datum> bind = null)
        {
            var item = new CaseObject { id = NewId("data"), schema = schema.Id, label = "새 " + BranchPlan.SchemaName(schema.Id) };
            if (LibraryFile.IsProgram(schema)) { item.diskKB = 128; item.scratchKB = 64; item.programDisk = 1; }
            else if (LibraryFile.IsFile(schema)) item.diskKB = 256;
            Datum reference = ObjectReference(schema, item.id, item.label);
            Change("Add case object", () =>
            {
                document.objects.Add(item);
                bind?.Invoke(reference);
            });
            if (dataType != AllData) dataType = item.schema;
            search = "";
            SelectObject(item);
        }

        private static Datum ObjectReference(EntitySchema schema, string id = "", string label = "")
        {
            Datum reference = Datum.Ref(schema.Kind, id, label);
            reference.schemaId = schema.Id;
            return reference;
        }

        private CommandLocale materialLocale = CommandLocale.Korean;

        private void DrawMaterialNames(CaseObject item)
        {
            string key = EditorGUILayout.DelayedTextField(new GUIContent("번역 키", "비워 두고 번역 문구를 입력하면 이 자료에 고유한 키를 만듭니다."),
                item.labelKey ?? "");
            if (key != (item.labelKey ?? "")) Change("Link object translation", () => item.labelKey = key.Trim());
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("언어", GUILayout.Width(EditorGUIUtility.labelWidth - 4));
                if (GUILayout.Toggle(materialLocale == CommandLocale.Korean, "한국어", EditorStyles.miniButtonLeft))
                    materialLocale = CommandLocale.Korean;
                if (GUILayout.Toggle(materialLocale == CommandLocale.English, "English", EditorStyles.miniButtonRight))
                    materialLocale = CommandLocale.English;
            }
            var row = BranchPlan.ObjectTranslation(item, materialLocale);
            string current = row?.text ?? "";
            string caption = EditorGUILayout.TextField("번역 문구", current, GUILayout.MinWidth(0));
            if (caption != current)
                Change("Edit object translation", () => BranchPlan.SetObjectTranslation(item, materialLocale, caption));
            if (string.IsNullOrEmpty(item.labelKey))
                EditorGUILayout.LabelField("문구를 입력하면 번역 키가 자동으로 생깁니다.", EditorStyles.wordWrappedMiniLabel);
            else if (document.objects.Any(o => o != null && o != item && o.labelKey == item.labelKey))
                EditorGUILayout.LabelField("이 키를 공유하는 자료의 번역도 함께 바뀝니다.", EditorStyles.wordWrappedMiniLabel);

            string old = CommandVocabulary.Name("", item.names ?? Array.Empty<LocalizedCommandName>(), materialLocale);
            using (new EditorGUILayout.HorizontalScope())
            {
                string next = EditorGUILayout.DelayedTextField(new GUIContent("명령어 이름", "터미널에서 입력할 이름입니다. 플레이어가 저장한 암호는 그대로 유지됩니다."),
                    old, GUILayout.MinWidth(0));
                string basis = caption.Length > 0 ? caption : materialLocale == CommandLocale.Korean ? item.label ?? "" : "";
                string suggestion = string.Concat(basis.Where(c => !char.IsWhiteSpace(c)));
                using (new EditorGUI.DisabledScope(suggestion.Length == 0 || suggestion == old))
                    if (GUILayout.Button(new GUIContent("문구 사용", suggestion), EditorStyles.miniButton, GUILayout.Width(60)))
                        next = suggestion;
                if (next != old) Guard(() => Change("Edit command name", () => BranchPlan.SetObjectCommandName(item, materialLocale, next)));
            }
            if (string.IsNullOrEmpty(old)) EditorGUILayout.LabelField("명령어 이름이 비어 있어 기본 이름은 자료 ID입니다.", EditorStyles.wordWrappedMiniLabel);
        }

        private void DrawCaseObject(CaseObject item)
        {
            EntitySchema schema = BranchPlan.Schemas.Find(item.schema);
            EditorGUILayout.LabelField("자료형", BranchPlan.SchemaName(item.schema));
            if (!IsStandaloneGraph && !item.shared) DrawMaterialNames(item);
            bool shared = EditorGUILayout.Toggle("기존 자료와 ID 공유", item.shared);
            if (shared != item.shared) Change("Edit shared identity", () => item.shared = shared);
            if (shared) EditorGUILayout.HelpBox("같은 ID의 원본이 있으면 그 자료와 관측 기록을 그대로 사용합니다. 아래 속성은 단독 테스트용입니다.", MessageType.Info);
            bool known = EditorGUILayout.Toggle("처음부터 알려짐", item.knownAtStart);
            if (known != item.knownAtStart) Change("Edit initial discovery", () => item.knownAtStart = known);

            if (schema == null)
            {
                EditorGUILayout.HelpBox("이 자료형을 찾을 수 없습니다. Unity Inspector에서 공용 세계를 확인하세요.", MessageType.Warning);
                return;
            }

            if (LibraryFile.IsProgram(schema) || LibraryFile.IsFile(schema))
            {
                bool program = LibraryFile.IsProgram(schema);
                int disk = program ? Math.Max(1, item.programDisk) : 0;
                if (program)
                {
                    int number = EditorGUILayout.IntField("B 디스켓 번호", disk);
                    if (number != disk) Change("Assign program disk", () => item.programDisk = Math.Max(1, number));
                }
                int size = EditorGUILayout.IntField("파일 크기 (KB)", item.diskKB);
                int scratch = LibraryFile.IsProgram(schema) ? EditorGUILayout.IntField("임시 공간 (KB)", item.scratchKB) : 0;
                if (item.diskKB != size || item.scratchKB != scratch)
                    Change("Edit disk usage", () => { item.diskKB = size; item.scratchKB = scratch; });
                if (size < 1 || scratch < 0 || (long)size + scratch > (program ? KernelRuntime.ProgramCapacityKB : KernelRuntime.DiskCapacityKB))
                    EditorGUILayout.HelpBox("파일 크기와 작업 공간이 디스크에 들어가는지 확인하세요.", MessageType.Warning);
                EditorGUILayout.LabelField(LibraryFile.IsProgram(schema)
                    ? "프로그램과 입력 파일의 정보 획득 노드를 선택해 실행 명령을 만드세요. 파일 두 개를 선택하면 대조할 수 있습니다. 응답에 연결한 자료는 분석이 끝나면 공개됩니다."
                    : "원본을 확보하면 자료실에 복사할 수 있습니다. 같은 파일에 이름을 더 붙여도 용량은 같습니다.", EditorStyles.wordWrappedMiniLabel);
            }
            DrawFieldMapSettings(item, schema);
            if (EvidenceLayout.Supports(schema)) DrawInspection(item, schema.Kind == DataKind.Document);
            if (schema.IsA(BranchPlan.Schemas.Require("Recording"))) DrawRecording(item);
            EditorGUILayout.Space(5);
            CaseField[] authored = item.fields ?? Array.Empty<CaseField>();
            foreach (VariableDefinition field in schema.EffectiveVariables.Where(field => field.Getter == null).OrderBy(IsNarrative))
                DrawSchemaField(item, schema, field, FindBinding(authored, schema, field));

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

        private static bool IsNarrative(VariableDefinition field) => field.Code == "description" || field.Code == "content" || field.Code == "note";

        private static readonly string[] GenderOptions = { "남", "여" };

        private void DrawSchemaField(CaseObject item, EntitySchema schema, VariableDefinition field, CaseField binding)
        {
            var type = new Parameter(field.Code, field.Kind, field.SchemaId);
            Datum value = binding?.value ?? field.DefaultValue ?? Datum.Empty;
            string label = field.LabelFor(CommandLocale.Korean);
            if (string.IsNullOrWhiteSpace(label)) label = field.NameFor(CommandLocale.Korean);
            if (schema.Kind == DataKind.Photo && field.Code == "image")
            {
                DrawPhotoAsset(item, value, SetValue);
                return;
            }
            if (field.Code == "gender" && type.Kind == DataKind.Text && schema.Lineage().Any(parent => parent.Id == "Person"))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.PrefixLabel(label);
                    string current = (value.text ?? "").Trim().ToLowerInvariant();
                    int selected = current == "남" || current == "남성" || current == "male" ? 0 :
                        current == "여" || current == "여성" || current == "female" ? 1 : -1;
                    int next = GUILayout.Toolbar(selected, GenderOptions, EditorStyles.miniButton);
                    if (next >= 0 && next != selected) SetValue(Datum.Text(GenderOptions[next]));
                }
                return;
            }

            DrawTypedValue(item.id + "." + field.Code, type, value, SetValue, narrative: IsNarrative(field), fieldLabel: label);

            void SetValue(Datum next)
            {
                Change("Edit case object field", () =>
                {
                    var fields = (item.fields ?? Array.Empty<CaseField>()).Where(entry => entry != null &&
                        schema.FindVariable(entry.code)?.Code != field.Code);
                    if (next != null && next.kind != DataKind.Empty) fields = fields.Append(new CaseField { code = field.Code, value = next });
                    item.fields = fields.ToArray();
                });
            }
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
