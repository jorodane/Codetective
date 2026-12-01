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
        private static readonly string[] Tabs = { "자료", "노드", "케이스", "테스트" };
        private static readonly string[] MainTypes = { "전체", "Person", "Place", "Item", "Keyword", "Document", "Statement", "Event", "Organization", "Photo" };
        private static readonly string[] CheckKinds = { "조건 기록", "발견한 자료", "확보한 증거", "관측 정보", "치환 참조", "세계 속성" };
        [SerializeField] private string dataType = "전체";
        [SerializeField] private string search = "";
        private float inspectorContentWidth;
        private GUIStyle inspectorColumn, wrappedButton, wrappedTextArea;
        private readonly List<string> testLog = new List<string>();
        private string testCommand = "";

        private void DrawInspector(Rect area)
        {
            GUILayout.BeginArea(area);
            tab = GUILayout.Toolbar(tab, Tabs, EditorStyles.toolbarButton);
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
                        if (tab == 0) DrawObjects();
                        else if (tab == 3) DrawTesting();
                        else
                        {
                            using var serialized = new SerializedObject(this);
                            SerializedProperty content = serialized.FindProperty(nameof(document));
                            if (tab == 1) DrawSelectedNode(content);
                            else DrawCaseSettings(content);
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

        private void DrawObjects()
        {
            string[] supported = MainTypes.Concat(BranchPlan.Schemas.All.Select(schema => schema.Id).OrderBy(id => id, StringComparer.Ordinal))
                .Concat(document.objects.Where(item => item != null).Select(item => item.schema))
                .Where(id => !string.IsNullOrEmpty(id)).Distinct(StringComparer.Ordinal).ToArray();
            if (!supported.Contains(dataType)) dataType = "전체";
            DrawTypeTabs(supported);
            search = EditorGUILayout.TextField("검색", search);
            if (GUILayout.Button("자료 추가")) AddCaseObject();
            foreach (CaseObject item in document.objects.Where(item => item != null && (dataType == "전체" || item.schema == dataType) &&
                (string.IsNullOrWhiteSpace(search) || (item.label ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)))
            {
                if (GUILayout.Toggle(selectedObject == item.id, item.label + " · " + BranchPlan.SchemaName(item.schema), WrappedButton))
                    selectedObject = item.id;
            }

            CaseObject current = document.objects.Find(item => item != null && item.id == selectedObject && (dataType == "전체" || item.schema == dataType));
            if (current == null) return;
            EditorGUILayout.Space(8);
            DrawCaseObject(current);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (!UsesMailGraph && GUILayout.Button("이 자료로 명령 만들기"))
                    AddNode(CaseNodeKind.Command, GraphPoint(canvasSize * 0.35f));
                if (GUILayout.Button("자료 삭제", GUILayout.Width(76)))
                    Change("Remove case object", () => document.objects.Remove(current));
            }
        }

        private GUIStyle WrappedButton => wrappedButton ??= new GUIStyle(GUI.skin.button) { wordWrap = true, stretchWidth = true, fixedHeight = 0 };
        private GUIStyle WrappedTextArea => wrappedTextArea ??= new GUIStyle(EditorStyles.textArea) { wordWrap = true };

        private void DrawTypeTabs(string[] schemaIds)
        {
            const float gap = 3;
            float rowHeight = EditorGUIUtility.singleLineHeight + 4;
            var style = EditorStyles.toolbarButton;
            int row = 0;
            float left = 0;
            var tabs = new List<(string id, GUIContent label, Rect rect)>();
            foreach (string id in schemaIds)
            {
                string name = BranchPlan.SchemaName(id);
                var label = new GUIContent(name, name);
                float width = Mathf.Min(inspectorContentWidth, Mathf.Max(46, Mathf.Ceil(style.CalcSize(label).x + 12)));
                if (left > 0 && left + width > inspectorContentWidth) { row++; left = 0; }
                tabs.Add((id, label, new Rect(left, row * (rowHeight + gap), width, rowHeight)));
                left += width + gap;
            }
            Rect bounds = GUILayoutUtility.GetRect(inspectorContentWidth, (row + 1) * (rowHeight + gap));
            foreach (var entry in tabs)
            {
                Rect rect = entry.rect;
                rect.position += bounds.position;
                if (GUI.Toggle(rect, dataType == entry.id, entry.label, style)) dataType = entry.id;
            }
        }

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
                EditorGUILayout.LabelField("그래프에서 편집할 노드를 선택하세요.", EditorStyles.wordWrappedLabel);
                return;
            }
            CaseNode node = document.nodes[index];
            EditorGUILayout.LabelField(UsesMailGraph && node.kind == CaseNodeKind.Command ? "권한 해금" : KindName(node.kind), EditorStyles.boldLabel);
            SerializedProperty field = content.FindPropertyRelative("nodes").GetArrayElementAtIndex(index);
            Property(field, "title", "이름");
            switch (node.kind)
            {
                case CaseNodeKind.Mail: DrawEntryMail(field, node); break;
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

            if (UsesMailGraph && CanGrantAt(node)) DrawGrantButton(node);
            if (previewGraph != null) DrawConditionStatus(node);
            DrawConnections(node);
            EditorGUILayout.Space(8);
            if (node.kind != CaseNodeKind.Mail && GUILayout.Button("노드 삭제")) DeleteSelection();
        }

        private void DrawCommand(SerializedProperty field, CaseNode node)
        {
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
                {
                    testCommand = node.command.targetId + "." + node.command.code + "()";
                    tab = 3;
                }
            }
        }

        private void DrawResponse(SerializedProperty field, CaseNode node)
        {
            CaseNode grant = UsesMailGraph ? BranchPlan.Grant(node) : null;
            if (grant != null) EditorGUILayout.LabelField(CallCaption(grant, node.response.argumentIds), EditorStyles.wordWrappedLabel);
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
            if (GUILayout.Button("이 명령의 조건부 실행안 추가"))
                CreateCall(grant, node.response.argumentIds, new Vector2(node.x, node.y + NodeSize.y + 24), node.priority + 1);
            if (GUILayout.Button("테스트 입력에 넣기"))
            {
                testCommand = grant.command.targetId + "." + BranchPlan.Template(grant)?.NameFor(CommandLocale.Korean) + "(" +
                    string.Join(", ", node.response.argumentIds) + ")";
                tab = 3;
            }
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

        private void DrawCaseSettings(SerializedProperty content)
        {
            Property(content, "title", "케이스 이름");
            Property(content, "initialState", "초기 조건과 상태");
            Property(content, "initialObservations", "초기 관측 정보");
            Property(content, "translations", "번역 문구");
            EditorGUI.BeginChangeCheck();
            sharedWorld = (WorldDefinition)EditorGUILayout.ObjectField("테스트용 공용 세계", sharedWorld, typeof(WorldDefinition), false);
            if (EditorGUI.EndChangeCheck())
            {
                branchPlan = null;
                StopPreview();
            }
        }

        private void StartPreview()
        {
            Guard(() =>
            {
                KernelRuntime runtime = CreatePreviewRuntime();
                var graph = new CodeCaseCompiler(document);
                StopPreview();
                preview = runtime;
                previewGraph = graph;
                runtime.Message += LogPreview;
                tab = 3;
                inspectorScroll = Vector2.zero;
                SetStatus("테스트 상태 초기화");
            });
        }

        private void StopPreview()
        {
            if (preview != null) preview.Message -= LogPreview;
            preview = null;
            previewGraph = null;
            checkpoint = null;
            testLog.Clear();
        }

        private void DrawTesting()
        {
            if (preview == null)
            {
                if (GUILayout.Button("테스트 시작")) StartPreview();
                return;
            }
            EditorGUILayout.LabelField(preview.ClockText, EditorStyles.boldLabel);
            EditorGUILayout.LabelField("발견 " + preview.Discoveries.Count + " · 관측 " + preview.Observations.Count + " · 증거 " + preview.Evidence.Count);
            if (UsesMailGraph)
            {
                string id = CodeCaseCompiler.MailId(document.id);
                StoryMail entry = preview.Inbox(Mailbox.Kernel).FirstOrDefault(mail => mail.id == id);
                EditorGUILayout.LabelField(entry == null ? "시작 메일 수신 대기" : preview.IsMailRead(id) ? "시작 메일 확인 완료" : entry.subject);
                if (entry != null && !preview.IsMailRead(id) && GUILayout.Button("시작 메일 읽기"))
                    PreviewChange(() => preview.ReadMail(id));
                if (entry == null && preview.Day < document.EntryMail.mail.day)
                {
                    if (preview.IsDayEnded)
                    {
                        if (GUILayout.Button("다음 날")) PreviewChange(() => preview.NextDay());
                    }
                    else if (GUILayout.Button("마감까지 진행")) PreviewChange(() => preview.Tick(1080 - preview.Minute));
                }
            }
            if (preview.GetTrigger("case." + document.id + ".resolved"))
                EditorGUILayout.HelpBox("케이스 결과가 기록됐습니다.", MessageType.Info);
            testCommand = EditorGUILayout.TextField("명령", testCommand);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(testCommand)))
                    if (GUILayout.Button("실행")) PreviewChange(() =>
                    {
                        LogPreview("> " + testCommand);
                        ExecutionResult result = preview.Execute(testCommand);
                        LogPreview((result.Success ? "" : "오류 · ") + result.Message);
                    });
                if (GUILayout.Button("1분 진행")) PreviewChange(() => preview.Tick(1));
                if (GUILayout.Button("5분 진행")) PreviewChange(() => preview.Tick(5));
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("상태 기억")) checkpoint = preview.Capture();
                using (new EditorGUI.DisabledScope(checkpoint == null))
                    if (GUILayout.Button("기억한 상태로")) PreviewChange(() => preview.Restore(checkpoint));
                if (GUILayout.Button("초기화")) StartPreview();
            }
            if (Node(selectedNode) is CaseNode node) DrawConditionStatus(node);
            EditorGUILayout.Space(6);
            foreach (string line in testLog) EditorGUILayout.LabelField(line, EditorStyles.wordWrappedLabel);
        }

        private void PreviewChange(Action action)
        {
            Guard(() =>
            {
                var before = new HashSet<string>(AvailableCommandNodes().Select(node => node.id));
                var reports = document.nodes.Where(node => node.kind == CaseNodeKind.Response &&
                    !preview.GetTrigger(CodeCaseCompiler.ReportFlag(document.id, node.id))).ToArray();
                var discoveries = new HashSet<string>(preview.Discoveries.Select(item => item.entityId));
                var evidence = new HashSet<string>(preview.Evidence.Select(item => item.Id));
                int lastObservation = preview.Observations.Select(item => item.number).DefaultIfEmpty().Max();
                int lastWorldEvent = preview.WorldHistory.Select(item => item.number).DefaultIfEmpty().Max();
                action();
                foreach (CaseNode variant in reports.Where(node => preview.GetTrigger(CodeCaseCompiler.ReportFlag(document.id, node.id))))
                    LogPreview("실행안 완료 · " + variant.DisplayName);
                foreach (DiscoveryRecord item in preview.Discoveries.Where(item => !discoveries.Contains(item.entityId)))
                    LogPreview("발견 · " + preview.DisplayName(preview.Entity(item.entityId)));
                foreach (ObservationRecord item in preview.Observations.Where(item => item.number > lastObservation && item.field != "id" && item.field != "name"))
                    LogPreview("관측 · " + preview.ObservationText(item));
                foreach (WorldEventRecord item in preview.WorldHistory.Where(item => item.number > lastWorldEvent && !string.IsNullOrEmpty(item.field)))
                    LogPreview("세계 변경 · " + item.subjectId + "." + item.field + " → " + preview.Format(item.after));
                evidence.ExceptWith(preview.Evidence.Select(item => item.Id));
                foreach (string id in evidence) LogPreview("증거 회수 · " + id);
                foreach (CaseNode opened in AvailableCommandNodes().Where(node => !before.Contains(node.id)))
                    LogPreview("새 명령 · " + opened.DisplayName);
                Repaint();
            });
        }

        private IEnumerable<CaseNode> AvailableCommandNodes() => document.nodes.Where(node => node.kind == CaseNodeKind.Command &&
            preview.CaseCommandDenial(node.command.targetId, document.id + "." + node.id) == null);

        private void DrawConditionStatus(CaseNode node)
        {
            EditorGUILayout.Space(6);
            StoryCondition condition = previewGraph.Conditions(node);
            bool[] matches = condition.EvaluateChecks(preview);
            for (int i = 0; i < matches.Length; i++)
                EditorGUILayout.LabelField((matches[i] ? "충족 · " : "대기 · ") + condition.checks[i].Description, EditorStyles.wordWrappedLabel);
            if (node.kind != CaseNodeKind.Command) return;
            string denial = preview.CaseCommandDenial(node.command.targetId, document.id + "." + node.id);
            if (denial != null) EditorGUILayout.LabelField("대기 · " + denial, EditorStyles.wordWrappedLabel);
            foreach (CaseNode variant in previewGraph.Responses(node))
            {
                bool eligible = denial == null && previewGraph.Conditions(variant).Matches(preview) &&
                    (!UsesMailGraph || variant.response.argumentIds.All(preview.CanLinkObject));
                bool completed = preview.GetTrigger(CodeCaseCompiler.ReportFlag(document.id, variant.id));
                string caption = (eligible ? "실행 조건 충족" : "실행 조건 대기") + " · " + variant.DisplayName + (completed ? " ✓" : "");
                EditorGUILayout.LabelField(caption, EditorStyles.wordWrappedLabel);
            }
        }

        private void LogPreview(string message)
        {
            if (testLog.Count == 60) testLog.RemoveAt(0);
            testLog.Add(ObjectReferenceText.PlainText(message));
        }

        private static void Property(SerializedProperty parent, string name, string label) =>
            EditorGUILayout.PropertyField(parent.FindPropertyRelative(name), new GUIContent(label), true);
    }
}
