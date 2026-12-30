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
        private static readonly string[] CheckKinds = { "조건 기록", "발견한 자료", "확보한 증거", "관측 정보", "치환 참조", "세계 속성", "노출도 이상", "의심도 이상", "프로그램 실행 중", "상담소에 실물 있음", "Thread 소지" };
        private static readonly int[] CheckKindIds = { 0, 1, 2, 3, 4, 5, (int)CaseCheckKind.Exposure, (int)CaseCheckKind.Suspicion, (int)CaseCheckKind.ProgramRunning, (int)CaseCheckKind.AtHeadquarters, (int)CaseCheckKind.CarriedByThread };
        private float inspectorContentWidth;
        private GUIStyle inspectorColumn, wrappedButton, wrappedTextArea, informationPreview;

        private void DrawInspector(Rect area)
        {
            inspectorPointerVisible = area.Contains(Event.current.mousePosition);
            GUILayout.BeginArea(area);
            GUIStyle scrollbar = GUI.skin.verticalScrollbar;
            inspectorContentWidth = Mathf.Floor(area.width - scrollbar.fixedWidth - scrollbar.margin.left - 12);
            inspectorColumn ??= new GUIStyle();
            inspectorColumn.fixedWidth = inspectorContentWidth;
            inspectorScroll.x = 0;
            inspectorScroll = EditorGUILayout.BeginScrollView(inspectorScroll, false, true, GUIStyle.none, scrollbar, GUIStyle.none);
            float previousLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = Mathf.Clamp(inspectorContentWidth * 0.40f, 90, 185);
            try
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(6);
                    using (new GUILayout.VerticalScope(inspectorColumn))
                    {
                        if (!string.IsNullOrEmpty(status) && statusType != MessageType.Info)
                            EditorGUILayout.HelpBox(status, statusType);
                        CaseObject item = document.objects.Find(candidate => candidate?.id == selectedObject);
                        if (materialPreview || materialView == MaterialView.Map && item == null) DrawMaterialSummary();
                        else if (editingReport) DrawCaseReport();
                        else if (item != null && selectedNodes.Count == 0) DrawObjectInspector(item);
                        else
                        {
                            using var serialized = new SerializedObject(this);
                            DrawSelectedNode(serialized.FindProperty(nameof(document)));
                            if (serialized.ApplyModifiedProperties()) Edited();
                        }
                    }
                }
            }
            finally
            {
                EditorGUIUtility.labelWidth = previousLabelWidth;
                EditorGUILayout.EndScrollView();
                GUILayout.EndArea();
            }
        }

        private void DrawObjectInspector(CaseObject item)
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField(BranchPlan.Label(item.id), EditorStyles.boldLabel);
            var view = ViewFor(item);
            if (view != MaterialView.Graph && view != materialView &&
                GUILayout.Button(MaterialTitles[(int)view] + " 열기", EditorStyles.miniButton))
            {
                OpenMaterial(view, item);
                GUIUtility.ExitGUI();
            }
            if (!IsStandaloneGraph) DrawUsages(item);
            DrawCaseObject(item);
            if (!UsesMailGraph && GUILayout.Button("이 자료로 명령 만들기"))
                AddNode(CaseNodeKind.Command, GraphPoint(canvasSize * 0.35f));
        }

        private GUIStyle WrappedButton => wrappedButton ??= new GUIStyle(GUI.skin.button) { wordWrap = true, stretchWidth = true, fixedHeight = 0 };
        private GUIStyle WrappedTextArea => wrappedTextArea ??= new GUIStyle(EditorStyles.textArea) { wordWrap = true };

        private void DrawPhaseField()
        {
            CaseNode[] selection = selectedNodes.Select(Node).Where(n => n != null).ToArray();
            if (selection.Length == 0) return;
            string phase = selection[0].phase ?? "";
            void Assign(string value) => Change("Group investigation phase", () =>
            {
                foreach (var member in selection) member.phase = value;
                RevealPhase(selection[0]);
            });
            using var row = new EditorGUILayout.HorizontalScope();
            bool mixed = EditorGUI.showMixedValue;
            EditorGUI.showMixedValue = selection.Any(n => (n.phase ?? "") != phase);
            EditorGUI.BeginChangeCheck();
            string edited = EditorGUILayout.DelayedTextField("국면 · 편집용", phase, GUILayout.MinWidth(0));
            bool changed = EditorGUI.EndChangeCheck();
            EditorGUI.showMixedValue = mixed;
            if (changed) Assign(edited.Trim());
            if (!GUILayout.Button("선택", EditorStyles.miniButton, GUILayout.Width(40))) return;
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("미지정"), phase.Length == 0, () => Assign(""));
            foreach (string name in OuterNodes().Select(n => n.phase).Where(s => !string.IsNullOrEmpty(s)).Distinct().OrderBy(s => s))
                menu.AddItem(new GUIContent(MenuText(name)), name == phase, () => Assign(name));
            menu.ShowAsContext();
        }

        private void DrawSelectedNode(SerializedProperty content)
        {
            if (!IsStandaloneGraph && !InsideConversation && selectedNodes.Count > 0) DrawPhaseField();
            if (selectedNodes.Count > 1)
            {
                EditorGUILayout.LabelField("노드 " + selectedNodes.Count + "개 선택", EditorStyles.boldLabel);
                DrawRouteCheck();
                return;
            }
            int index = document.nodes.FindIndex(item => item != null && item.id == selectedNode);
            if (index < 0)
            {
                EditorGUILayout.LabelField("그래프에서 노드를 선택하거나 아래에서 자료를 선택하세요.", EditorStyles.wordWrappedLabel);
                return;
            }
            CaseNode node = document.nodes[index];
            EditorGUILayout.LabelField(IsConsultationAsset ? node.kind == CaseNodeKind.Conversation ? "상담 시작" : "상담 대사" :
                UsesMailGraph && !UsesActionFlow && node.kind == CaseNodeKind.Command ? "권한 해금" : KindName(node.kind), EditorStyles.boldLabel);
            SerializedProperty field = content.FindPropertyRelative("nodes").GetArrayElementAtIndex(index);
            if (!IsConsultationAsset && node.kind != CaseNodeKind.Information && node.kind != CaseNodeKind.Report && (!UsesActionFlow || node.kind != CaseNodeKind.Command))
                Property(field, "title", node.kind == CaseNodeKind.MailChoice ? "기본 버튼 문구" : "이름");
            switch (node.kind)
            {
                case CaseNodeKind.Mail: DrawEntryMail(field, node); break;
                case CaseNodeKind.MailChoice:
                    Property(field, "titleKey", "버튼 번역 키");
                    DrawFlowChildren(node, CaseNodeKind.Conversation, "대화 시작 연결", false);
                    DrawInformationButton(node);
                    break;
                case CaseNodeKind.Conversation: DrawConversation(field, node); break;
                case CaseNodeKind.Dialogue: DrawDialogue(field, node); break;
                case CaseNodeKind.Information:
                    DrawInformationInspector(node);
                    break;
                case CaseNodeKind.Report:
                    DrawReportNode(node);
                    DrawInformationButton(node);
                    break;
                case CaseNodeKind.Command: DrawCommand(field, node); break;
                case CaseNodeKind.Response: DrawResponse(field, node); break;
                case CaseNodeKind.Condition: DrawCondition(field.FindPropertyRelative("condition")); break;
                case CaseNodeKind.Outcome:
                    Property(field, "priority", "결과 우선순위");
                    Property(field, "outcome", "다음 케이스로 전달할 변경");
                    break;
            }

            DrawRouteCheck();
            if (!IsStandaloneGraph && UsesActionFlow && BranchPlan.CanOfferCommands(node))
                DrawUnlockedCommands(node);
            else if (UsesMailGraph && !UsesActionFlow && CanGrantAt(node)) DrawGrantButton(node);
        }

        private void DrawInformationInspector(CaseNode node)
        {
            DrawObjectPicker(node.informationId, "자료 선택", new Parameter("", DataKind.Any),
                value =>
                {
                    if (value.id == node.informationId) return;
                    Change("Set case discovery", () =>
                    {
                        node.informationId = value.id;
                        node.informationFields = Array.Empty<string>();
                    });
                }, allowEmpty: false, fieldLabel: "획득 자료");

            VariableDefinition[] fields = BranchPlan.InformationFields(node.informationId).ToArray();
            if (fields.Length == 0) return;
            var prior = new HashSet<string>(BranchPlan.RevealedBefore(node, node.informationId), StringComparer.Ordinal);
            string[] configured = node.informationFields ?? Array.Empty<string>();
            informationPreview ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight, clipping = TextClipping.Clip };
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("공개할 속성", EditorStyles.boldLabel);
            foreach (VariableDefinition field in fields)
            {
                bool known = prior.Contains(field.Code);
                bool identity = field.Code == "name";
                bool authored = configured.Any(field.Matches);
                string label = field.LabelFor(CommandLocale.Korean);
                if (string.IsNullOrWhiteSpace(label)) label = field.NameFor(CommandLocale.Korean);
                string preview = InformationValuePreview(node.informationId, field.Code);
                Rect row = EditorGUILayout.GetControlRect(false, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
                float labelWidth = Mathf.Min(EditorGUIUtility.labelWidth + 14, row.width * 0.58f);
                Rect check = new Rect(row.x, row.y, labelWidth, row.height);
                Rect detail = new Rect(check.xMax + 4, row.y, Mathf.Max(0, row.width - labelWidth - 4), row.height);
                bool next;
                using (new EditorGUI.DisabledScope(known || identity))
                    next = EditorGUI.ToggleLeft(check, new GUIContent(label, preview), known || identity || authored);
                GUI.Label(detail, new GUIContent(known ? "이미 공개" : identity ? "기본 인식" : preview, preview), informationPreview);
                if (!known && !identity && next != authored)
                {
                    Change("Choose revealed field", () =>
                    {
                        IEnumerable<string> remaining = (node.informationFields ?? Array.Empty<string>()).Where(code => !field.Matches(code));
                        node.informationFields = (next ? remaining.Append(field.Code) : remaining).ToArray();
                    });
                }
            }

            foreach (string code in configured.Where(code => !fields.Any(field => field.Matches(code))))
                if (!EditorGUILayout.ToggleLeft((code ?? "") + " (속성 없음)", true))
                    Change("Remove missing revealed field", () => node.informationFields = configured.Where(value => value != code).ToArray());
        }

        private string InformationValuePreview(string id, string field)
        {
            try
            {
                Datum value = BranchPlan.InformationValue(id, field);
                switch (value.kind)
                {
                    case DataKind.Empty: return "미설정";
                    case DataKind.Array: return value.Elements.Length + "개";
                    case DataKind.Dictionary: return value.Elements.Length / 2 + "개";
                    case DataKind.Boolean: return value.number != 0 ? "참" : "거짓";
                    case DataKind.Text:
                        string text = BranchPlan.Text(value.textKey, string.IsNullOrEmpty(value.text) ? value.label : value.text);
                        return string.IsNullOrWhiteSpace(text) ? "빈 값" : text;
                    default: return value.CanReferenceEntity && string.IsNullOrEmpty(value.id) ? "미설정" :
                        value.CanReferenceEntity ? BranchPlan.Label(value.id) : value.ToString();
                }
            }
            catch (CommandException) { return "확인 필요"; }
        }

        private void DrawCommand(SerializedProperty field, CaseNode node)
        {
            if (UsesActionFlow)
            {
                EditorGUILayout.LabelField(CallCaption(node, node.command.argumentIds), EditorStyles.wordWrappedLabel);
                var operation = BranchPlan.Template(node);
                if (operation?.Code == "compare" && node.command.argumentIds?.Length == 1)
                {
                    string other = node.command.argumentIds[0];
                    var reverse = document.nodes.FirstOrDefault(n => n != node && n.kind == CaseNodeKind.Command &&
                        n.command?.targetId == other && n.command.templateKey == operation.Key &&
                        n.command.argumentIds?.Length == 1 && n.command.argumentIds[0] == node.command.targetId);
                    using (new EditorGUI.DisabledScope(!node.command.unordered && (reverse != null || other == node.command.targetId)))
                        Property(field.FindPropertyRelative("command"), "unordered", "입력 순서 무관");
                    if (reverse != null && GUILayout.Button("반대 방향 명령으로 이동", WrappedButton))
                    { JumpToNode(reverse); GUIUtility.ExitGUI(); }
                    else if (node.command.unordered)
                        EditorGUILayout.LabelField("양쪽에서 같은 응답, 변경 사항과 실행 기록을 사용합니다.", EditorStyles.wordWrappedMiniLabel);
                }
                if (operation?.DispatchToThread == true || operation?.IsProgramRun == true)
                    Property(field.FindPropertyRelative("command"), "workMinutes", operation.IsProgramRun ? "분석 시간 (분, 0은 3분)" : "작업 시간 (분, 0은 기본값)");
                if (operation?.IsProgramRun == true)
                {
                    Property(field.FindPropertyRelative("command"), "programStep", "작업 이름 (선택)");
                    Property(field.FindPropertyRelative("command"), "workRamKB", "추가 RAM (KB)");
                    var program = document.objects.Find(item => item.id == node.command.targetId);
                    var files = (node.command.argumentIds ?? Array.Empty<string>()).Select(id => document.objects.Find(item => item.id == id)).ToArray();
                    if (program != null && files.Length == operation.Parameters.Length && files.All(file => file != null))
                    {
                        long kb = files.Sum(file => (long)file.diskKB);
                        string sizes = string.Join(" + ", files.Select(file => file.diskKB));
                        long ram = (long)program.diskKB + node.command.workRamKB;
                        bool invalid = kb > KernelRuntime.DiskCapacityKB || node.command.workRamKB < 0 || ram > KernelRuntime.RamCapacityKB;
                        string mode = ram > KernelRuntime.BackgroundRamKB ? "명령 입력 중지 · 현장 보고 보관" : "명령 입력 가능";
                        EditorGUILayout.HelpBox($"A   {sizes} = {kb} / {KernelRuntime.DiskCapacityKB} KB\nB{Math.Max(1, program.programDisk):00}   프로그램 {program.diskKB} + 임시 {program.scratchKB} KB" +
                            $"\nRAM   {ram} / {KernelRuntime.RamCapacityKB} KB   ·   " + (invalid ? "용량 확인" : mode),
                            invalid ? MessageType.Error : MessageType.None);
                    }
                }
                if (CodeCaseBranchPlan.CanTargetPart(BranchPlan.Template(node)))
                    DrawInspectionResponse(field.FindPropertyRelative("command").FindPropertyRelative("toolPartId"), node.command.targetId, true);
                if (CanSendExistingCommand(node) && GUILayout.Button("상위로 보내기"))
                {
                    SendCommandToParent(node);
                    return;
                }
                DrawFlowChildren(node, CaseNodeKind.Response, "명령 응답 추가");
                DrawTestCommand(node, node.command.argumentIds);
                return;
            }
            SerializedProperty command = field.FindPropertyRelative("command");
            if (UsesMailGraph)
            {
                EditorGUILayout.LabelField(GrantCaption(node), EditorStyles.wordWrappedLabel);
                Property(command, "dispatchToThread", "Thread 배정");
                if (command.FindPropertyRelative("dispatchToThread").boolValue) Property(command, "minutes", "소요 시간 (분)");
                DrawGeneratedCalls(node);
                return;
            }
            DrawObjectId(command.FindPropertyRelative("targetId"), "대상");
            Property(command, "code", "명령 이름");
            Property(command, "names", "언어별 명령 이름");
            Property(command, "parameters", "매개변수");
            Property(command, "overrides", "상속된 명령 재정의");
            Property(command, "dispatchToThread", "Thread 배정");
            if (command.FindPropertyRelative("dispatchToThread").boolValue) Property(command, "minutes", "소요 시간 (분)");
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("실행안 추가"))
                    AddNode(CaseNodeKind.Response, new Vector2(node.x + GraphNodeSize(node).x + 80, node.y + GraphNodeSize(node).y + 30));
                if (GUILayout.Button("테스트 입력에 넣기"))
                    OpenTestWindow(node.command.targetId + "." + node.command.code + "()");
            }
        }

        private void DrawResponse(SerializedProperty field, CaseNode node)
        {
            CaseNode grant = UsesMailGraph ? BranchPlan.Grant(node) : null;
            string[] arguments = UsesActionFlow && grant != null ? grant.command.argumentIds : node.response.argumentIds;
            if (grant != null) EditorGUILayout.LabelField(CallCaption(grant, arguments), EditorStyles.wordWrappedLabel);
            if (CanSendExistingCommand(node) && GUILayout.Button("이 명령 분기를 상위로 보내기"))
            {
                SendCommandToParent(node);
                return;
            }
            Property(field, "priority", "우선순위");
            SerializedProperty response = field.FindPropertyRelative("response");
            if (UsesActionFlow && grant != null && BranchPlan.Template(grant)?.Code == "combine")
            {
                string[] products = BranchPlan.Children(node).Where(child => child.kind == CaseNodeKind.Information)
                    .Select(child => child.informationId).Where(id => id != grant.command.targetId &&
                        !arguments.Contains(id) && BranchPlan.Schema(id)?.Kind == DataKind.Item).Distinct().ToArray();
                SerializedProperty selected = response.FindPropertyRelative("productId");
                string[] options = new[] { "" }.Concat(products).ToArray();
                string automatic = products.Length == 1 ? "자동 · " + BranchPlan.Label(products[0]) :
                    products.Length == 0 ? "완성품 없음" : "완성품 선택";
                int current = Array.IndexOf(options, selected.stringValue);
                int index = EditorGUILayout.Popup("조합 결과", current,
                    new[] { automatic }.Concat(products.Select(BranchPlan.Label)).ToArray());
                if (index >= 0 && index != current) selected.stringValue = options[index];
            }
            if (UsesActionFlow && grant != null && BranchPlan.Template(grant)?.Code == "examine")
                DrawInspectionResponse(response.FindPropertyRelative("partId"), grant.command.targetId);
            if (UsesActionFlow && grant != null && BranchPlan.Template(grant)?.Code == "inspectPhoto")
                DrawPhotoRegion(response.FindPropertyRelative("photoRegion"), grant.command.targetId);
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("출력", EditorStyles.boldLabel);
            DrawValue(response.FindPropertyRelative("result"));
            if (UsesMailGraph) DrawInformationButton(node);
            else
            {
                Property(response, "argumentIds", "일치할 인자 대상 ID");
                Property(response, "discoveries", "발견할 자료 ID");
            }
            Property(response, "reports", "보고 / 관측 정보");
            Property(response, "writes", "세계 속성 변경");
            Property(response, "memberChanges", "다음에 사용할 명령·속성");
            Property(response, "onExecute", "수행 시 조건·증거·치환문 변경");
            Property(response, "onReport", "보고 수신 시 조건·증거·치환문 변경");
            if (!UsesMailGraph && GUILayout.Button("이 보고로 열리는 명령 추가"))
                AddNode(CaseNodeKind.Command, new Vector2(node.x + GraphNodeSize(node).x + 80, node.y), node);
            if (grant == null) return;
            if (GUILayout.Button(UsesActionFlow ? "조건부 응답 추가" : "이 명령의 조건부 실행안 추가"))
                CreateCall(grant, arguments, new Vector2(node.x, node.y + GraphNodeSize(node).y + 24), node.priority + 1);
            DrawTestCommand(grant, arguments);
        }

        private void DrawTestCommand(CaseNode command, string[] arguments)
        {
            if (GUILayout.Button("테스트 입력에 넣기"))
                OpenTestWindow(BranchPlan.CommandCaption(command.command, arguments, useIds: true));
        }

        private void DrawCondition(SerializedProperty check)
        {
            SerializedProperty kind = check.FindPropertyRelative("kind");
            kind.intValue = EditorGUILayout.IntPopup("검사", kind.intValue, CheckKinds, CheckKindIds);
            CaseCheckKind mode = (CaseCheckKind)kind.enumValueIndex;
            if (mode == CaseCheckKind.Exposure || mode == CaseCheckKind.Suspicion)
            {
                check.FindPropertyRelative("subject").stringValue = mode.ToString();
                SerializedProperty expected = check.FindPropertyRelative("expected");
                expected.FindPropertyRelative("kind").intValue = (int)DataKind.Number;
                Property(expected, "number", "기준값");
            }
            else if (mode == CaseCheckKind.AtHeadquarters || mode == CaseCheckKind.CarriedByThread)
                DrawObjectId(check.FindPropertyRelative("subject"), "물건", schema: "Item");
            else if (mode == CaseCheckKind.ProgramRunning)
            {
                DrawObjectId(check.FindPropertyRelative("subject"), "프로그램", schema: "Program");
                DrawObjectId(check.FindPropertyRelative("field"), "입력 파일 (선택)", schema: "DigitalFile");
            }
            else if (mode == CaseCheckKind.Flag || mode == CaseCheckKind.Reference)
                Property(check, "subject", mode == CaseCheckKind.Flag ? "조건 ID" : "치환문 이름");
            else DrawObjectId(check.FindPropertyRelative("subject"), "자료", allowRawId: mode == CaseCheckKind.Evidence);
            if (mode == CaseCheckKind.Observation || mode == CaseCheckKind.WorldField)
            {
                Property(check, "field", "속성");
                if (mode == CaseCheckKind.WorldField || !string.IsNullOrEmpty(check.FindPropertyRelative("field").stringValue))
                    DrawValue(check.FindPropertyRelative("expected"));
            }
            Property(check, "negate", "조건 부정");
        }

        private void DrawObjectId(SerializedProperty id, string title, bool allowRawId = false, string schema = "")
        {
            string path = id.propertyPath;
            DrawObjectPicker(id.stringValue, "자료 선택", new Parameter("", DataKind.Any, schema),
                item => SetSerializedText(path, item?.id ?? ""), fieldLabel: title);
            if (!UsesMailGraph || allowRawId)
                EditorGUILayout.PropertyField(id, new GUIContent("고정 ID"));
        }

        private void DrawValue(SerializedProperty value)
        {
            SerializedProperty type = value.FindPropertyRelative("kind");
            EditorGUILayout.PropertyField(type, new GUIContent("자료형"));
            DataKind kind = (DataKind)type.enumValueIndex;
            switch (kind)
            {
                case DataKind.Empty: break;
                case DataKind.Text:
                    DrawLinkedText(value.FindPropertyRelative("text"), 62);
                    Property(value, "textKey", "번역 키");
                    break;
                case DataKind.Number: Property(value, "number", "값"); break;
                case DataKind.Boolean:
                    SerializedProperty number = value.FindPropertyRelative("number");
                    number.doubleValue = EditorGUILayout.Toggle("값", number.doubleValue != 0) ? 1 : 0;
                    break;
                case DataKind.Array:
                case DataKind.Dictionary: Property(value, "collection", "모음"); break;
                default:
                    if (Datum.Ref(kind, "", "").CanReferenceEntity)
                    {
                        SerializedProperty id = value.FindPropertyRelative("id");
                        string path = value.propertyPath;
                        DrawObjectPicker(id.stringValue, "자료 선택", new Parameter("", kind),
                            item => SetSerializedReference(path, item), fieldLabel: "자료");
                        if (!UsesMailGraph || !string.IsNullOrEmpty(id.stringValue) && BranchPlan.Object(id.stringValue) == null)
                            Property(value, "id", "참조 ID");
                    }
                    else Property(value, "id", "참조 ID");
                    break;
            }
        }

        private static void Property(SerializedProperty parent, string name, string label) =>
            EditorGUILayout.PropertyField(parent.FindPropertyRelative(name), new GUIContent(label), true);
    }
}
