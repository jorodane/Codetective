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
        private static readonly string[] CheckKinds = { "조건 기록", "발견한 자료", "확보한 증거", "관측 정보", "치환 참조", "세계 속성" };
        private float inspectorContentWidth;
        private GUIStyle inspectorColumn, wrappedButton, wrappedTextArea;
        private GUIStyle dataRowTitle, dataRowDetail;

        private void DrawInspector(Rect area)
        {
            GUILayout.BeginArea(area);
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
                GUILayout.Label("인스펙터", EditorStyles.miniBoldLabel);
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
                        if (item != null && selectedNodes.Count == 0) DrawObjectInspector(item);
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
            EditorGUILayout.LabelField(item.label, EditorStyles.wordWrappedLabel);
            DrawCaseObject(item);
            EditorGUILayout.Space(10);
            if (!UsesMailGraph && GUILayout.Button("이 자료로 명령 만들기"))
                AddNode(CaseNodeKind.Command, GraphPoint(canvasSize * 0.35f));
            if (GUILayout.Button("자료 삭제", EditorStyles.miniButton))
                Change("Remove case object", () =>
                {
                    document.objects.Remove(item);
                    selectedObject = "";
                });
        }

        private bool DataRow(string title, string detail, bool selected, float height = 31)
        {
            dataRowTitle ??= new GUIStyle(EditorStyles.label) { clipping = TextClipping.Clip };
            dataRowDetail ??= new GUIStyle(EditorStyles.miniLabel) { clipping = TextClipping.Clip, alignment = TextAnchor.MiddleRight };
            Rect row = GUILayoutUtility.GetRect(0f, height, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                Color fill = selected ? new Color(0.23f, 0.36f, 0.44f) : row.Contains(Event.current.mousePosition) ?
                    new Color(0.23f, 0.26f, 0.29f) : new Color(0.19f, 0.21f, 0.23f);
                EditorGUI.DrawRect(row, fill);
                EditorGUI.DrawRect(new Rect(row.x, row.yMax - 1, row.width, 1), new Color(0.29f, 0.32f, 0.35f));
                if (selected) EditorGUI.DrawRect(new Rect(row.x, row.y, 2, row.height - 1), new Color(0.43f, 0.74f, 0.83f));
            }
            float detailWidth = Mathf.Min(row.width * 0.46f, Mathf.Max(30, dataRowDetail.CalcSize(new GUIContent(detail)).x + 8));
            GUI.Label(new Rect(row.x + 9, row.y, Mathf.Max(0, row.width - detailWidth - 18), row.height), new GUIContent(title, title), dataRowTitle);
            GUI.Label(new Rect(row.xMax - detailWidth - 9, row.y, detailWidth, row.height), new GUIContent(detail, detail), dataRowDetail);
            return GUI.Button(row, GUIContent.none, GUIStyle.none);
        }

        private GUIStyle WrappedButton => wrappedButton ??= new GUIStyle(GUI.skin.button) { wordWrap = true, stretchWidth = true, fixedHeight = 0 };
        private GUIStyle WrappedTextArea => wrappedTextArea ??= new GUIStyle(EditorStyles.textArea) { wordWrap = true };

        private void DrawSelectedNode(SerializedProperty content)
        {
            if (selectedNodes.Count > 1)
            {
                EditorGUILayout.LabelField("노드 " + selectedNodes.Count + "개 선택", EditorStyles.boldLabel);
                if (GUILayout.Button("선택 삭제")) DeleteSelection();
                return;
            }
            int index = document.nodes.FindIndex(item => item != null && item.id == selectedNode);
            if (index < 0)
            {
                EditorGUILayout.LabelField("그래프에서 노드를 선택하거나 아래에서 자료를 선택하세요.", EditorStyles.wordWrappedLabel);
                return;
            }
            CaseNode node = document.nodes[index];
            EditorGUILayout.LabelField(UsesMailGraph && !UsesActionFlow && node.kind == CaseNodeKind.Command ? "권한 해금" : KindName(node.kind), EditorStyles.boldLabel);
            SerializedProperty field = content.FindPropertyRelative("nodes").GetArrayElementAtIndex(index);
            if (!UsesActionFlow || node.kind != CaseNodeKind.Command)
                Property(field, "title", node.kind == CaseNodeKind.MailChoice ? "버튼 문구" : "이름");
            switch (node.kind)
            {
                case CaseNodeKind.Mail: DrawEntryMail(field, node); break;
                case CaseNodeKind.MailChoice:
                    DrawFlowChildren(node, CaseNodeKind.Conversation, "대화 시작 연결", false);
                    DrawInformationButton(node);
                    break;
                case CaseNodeKind.Conversation: DrawConversation(node); break;
                case CaseNodeKind.Dialogue: DrawDialogue(field, node); break;
                case CaseNodeKind.Information:
                    EditorGUILayout.LabelField(BranchPlan.Label(node.informationId), EditorStyles.boldLabel);
                    EditorGUILayout.LabelField(BranchPlan.SchemaName(BranchPlan.Object(node.informationId)?.schemaId ?? ""), EditorStyles.miniLabel);
                    break;
                case CaseNodeKind.Command: DrawCommand(field, node); break;
                case CaseNodeKind.Response: DrawResponse(field, node); break;
                case CaseNodeKind.Condition: DrawCondition(field.FindPropertyRelative("condition")); break;
                case CaseNodeKind.Outcome:
                    Property(field, "priority", "결과 우선순위");
                    Property(field, "outcome", "다음 케이스로 전달할 변경");
                    break;
            }

            if (UsesActionFlow && (node.kind == CaseNodeKind.Information || node.kind == CaseNodeKind.All))
                DrawUnlockedCommands(node);
            else if (UsesMailGraph && !UsesActionFlow && CanGrantAt(node)) DrawGrantButton(node);
            DrawConnections(node);
            EditorGUILayout.Space(8);
            if (node.kind != CaseNodeKind.Mail && GUILayout.Button("노드 삭제")) DeleteSelection();
        }

        private void DrawCommand(SerializedProperty field, CaseNode node)
        {
            if (UsesActionFlow)
            {
                EditorGUILayout.LabelField(CallCaption(node, node.command.argumentIds), EditorStyles.wordWrappedLabel);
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
                    AddNode(CaseNodeKind.Response, new Vector2(node.x + NodeSize.x + 80, node.y + NodeSize.y + 30));
                if (GUILayout.Button("테스트 입력에 넣기"))
                    OpenTestWindow(node.command.targetId + "." + node.command.code + "()");
            }
        }

        private void DrawResponse(SerializedProperty field, CaseNode node)
        {
            CaseNode grant = UsesMailGraph ? BranchPlan.Grant(node) : null;
            string[] arguments = UsesActionFlow && grant != null ? grant.command.argumentIds : node.response.argumentIds;
            if (grant != null) EditorGUILayout.LabelField(CallCaption(grant, arguments), EditorStyles.wordWrappedLabel);
            Property(field, "priority", "우선순위");
            SerializedProperty response = field.FindPropertyRelative("response");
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
                AddNode(CaseNodeKind.Command, new Vector2(node.x + NodeSize.x + 80, node.y), node);
            if (grant == null) return;
            if (GUILayout.Button(UsesActionFlow ? "조건부 응답 추가" : "이 명령의 조건부 실행안 추가"))
                CreateCall(grant, arguments, new Vector2(node.x, node.y + NodeSize.y + 24), node.priority + 1);
            DrawTestCommand(grant, arguments);
        }

        private void DrawTestCommand(CaseNode command, string[] arguments)
        {
            if (GUILayout.Button("테스트 입력에 넣기"))
                OpenTestWindow(command.command.targetId + "." + BranchPlan.Template(command)?.NameFor(CommandLocale.Korean) + "(" +
                    string.Join(", ", arguments ?? Array.Empty<string>()) + ")");
        }

        private void DrawCondition(SerializedProperty check)
        {
            SerializedProperty kind = check.FindPropertyRelative("kind");
            kind.enumValueIndex = EditorGUILayout.Popup("검사", Mathf.Clamp(kind.enumValueIndex, 0, CheckKinds.Length - 1), CheckKinds);
            CaseCheckKind mode = (CaseCheckKind)kind.enumValueIndex;
            if (mode == CaseCheckKind.Flag || mode == CaseCheckKind.Reference)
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

        private void DrawObjectId(SerializedProperty id, string title, bool allowRawId = false)
        {
            if (UsesMailGraph && !allowRawId)
            {
                string path = id.propertyPath;
                EditorGUILayout.LabelField(title);
                DrawObjectPicker(id.stringValue, "자료 선택", new Parameter("", DataKind.Any),
                    item => SetSerializedText(path, item?.id ?? ""));
                return;
            }
            string[] ids = document.objects.Where(item => item != null).Select(item => item.id).ToArray();
            if (ids.Length > 0)
            {
                string[] labels = new[] { "직접 입력 / 공용 자료" }.Concat(document.objects.Where(item => item != null)
                    .Select(item => item.label + " (" + item.schema + ")")).ToArray();
                int previous = Array.IndexOf(ids, id.stringValue) + 1;
                int selected = EditorGUILayout.Popup(title, previous, labels);
                if (selected > 0 && selected != previous) id.stringValue = ids[selected - 1];
            }
            EditorGUILayout.PropertyField(id, new GUIContent(ids.Length == 0 ? title : "고정 ID"));
        }

        private void DrawValue(SerializedProperty value)
        {
            SerializedProperty type = value.FindPropertyRelative("kind");
            EditorGUILayout.PropertyField(type, new GUIContent("자료형"));
            switch ((DataKind)type.enumValueIndex)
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
                default: Property(value, "id", "참조 ID"); break;
            }
        }

        private void DrawConnections(CaseNode node)
        {
            EditorGUILayout.Space(8);
            foreach (CaseLink link in document.links.Where(link => link != null && (link.from == node.id || link.to == node.id)).ToArray())
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    string other = link.to == node.id ? link.from : link.to;
                    string label = Node(other)?.DisplayName ?? other;
                    EditorGUILayout.LabelField((link.to == node.id ? "← " : "→ ") + label, EditorStyles.wordWrappedLabel, GUILayout.MinWidth(0));
                    if (GUILayout.Button("끊기", GUILayout.Width(44))) Change("Disconnect case nodes", () => document.links.Remove(link));
                }
            }
        }

        private static void Property(SerializedProperty parent, string name, string label) =>
            EditorGUILayout.PropertyField(parent.FindPropertyRelative(name), new GUIContent(label), true);
    }
}
