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
        [SerializeField] private string openConversationId = "";
        [SerializeField] private Vector2 outerGraphPan;
        [SerializeField] private float outerGraphZoom = 1;
        [SerializeField] private TerminalConversationAsset conversationAsset;
        [SerializeField] private TerminalConversationDefinition conversationAssetBasis;
        [SerializeField] private string savedConversationTranslations;
        [SerializeField] private string savedConversationLayout;
        [Serializable] private sealed class TranslationDraft { public TextTranslation[] rows; }
        [Serializable] private sealed class LayoutDraft { public CaseCardLayout[] cards; }
        private Dictionary<string, string> graphOwners;

        private bool IsConversationAsset => conversationAsset != null;
        private bool InsideConversation => document != null && !string.IsNullOrEmpty(openConversationId) && Node(openConversationId)?.kind == CaseNodeKind.Conversation;
        private Dictionary<string, string> GraphOwners => graphOwners ??= CodeCaseConversationGraph.Owners(document);
        private string Owner(CaseNode node) => node?.kind == CaseNodeKind.Conversation ? node.id :
            node != null && GraphOwners.TryGetValue(node.id, out string id) ? id : "";
        // The root is a completion event on the outer graph, and the entry
        // anchor inside its own graph. New branches inherit the source's scope.
        private string GraphScope(CaseNode node) => node == null || node.kind == CaseNodeKind.Conversation ?
            InsideConversation && (node == null || node.id == openConversationId) ? openConversationId : "" : Owner(node);
        private IEnumerable<CaseNode> OuterNodes() => document.nodes.Where(node => node != null && !GraphOwners.ContainsKey(node.id));
        private IEnumerable<CaseNode> NodesInScope(string ownerId) => string.IsNullOrEmpty(ownerId) ? OuterNodes() :
            document.nodes.Where(node => node != null && (node.id == ownerId ||
                GraphOwners.TryGetValue(node.id, out string owner) && owner == ownerId));
        private IEnumerable<CaseNode> GraphNodes() => InsideConversation ? NodesInScope(openConversationId) :
            OuterNodes().Where(node => !IsFolded(node));

        private CaseNode VisibleEndpoint(CaseNode node)
        {
            if (node == null) return null;
            if (InsideConversation) return node.id == openConversationId ||
                GraphOwners.TryGetValue(node.id, out string owner) && owner == openConversationId ? node : null;
            // Exported commands and legacy boundary links project their
            // internal endpoint onto the outer conversation card.
            return GraphOwners.TryGetValue(node.id, out string block) ? Node(block) : node;
        }

        private IEnumerable<(CaseLink Link, CaseNode From, CaseNode To, float Bend)> VisibleWires()
        {
            var projected = CodeCaseConversationGraph.Links(document).Where(link => link != null)
                .Select(link => (Link: link, From: VisibleEndpoint(Node(link.from)),
                    To: VisibleEndpoint(Node(link.to)) ?? ExitFor(Node(link.to))?.Target))
                .Where(item => item.From != null && item.To != null && item.From != item.To && !IsFolded(item.From) && !IsFolded(item.To));
            // Multiple internal prerequisites share the same projected outer
            // ports. Keep the wires separately visible and separately editable.
            foreach (var group in projected.GroupBy(item => (item.From.id, item.To.id)))
            {
                var wires = group.ToArray();
                for (int i = 0; i < wires.Length; i++)
                    yield return (wires[i].Link, wires[i].From, wires[i].To,
                        (i - (wires.Length - 1) * 0.5f) * 30 * Mathf.Clamp(zoom, 0.55f, 1.25f));
            }
        }

        private void OpenConversation(CaseNode root)
        {
            if (root?.kind != CaseNodeKind.Conversation || openConversationId == root.id) return;
            if (IsConsultationAsset && !string.IsNullOrEmpty(root.consultationPoolId))
            {
                OpenLinkedConsultationPool(root.consultationPoolId, root.id);
                return;
            }
            if (InsideConversation) LeaveConversation(false);
            ClearSelection(); connecting = dragging = ""; selecting = false;
            outerGraphPan = pan; outerGraphZoom = zoom;
            openConversationId = root.id;
            FocusNode(root);
            focusEntry = false; frameGraph = true;
            Repaint();
        }

        private void LeaveConversation(bool selectBlock = true)
        {
            if (string.IsNullOrEmpty(openConversationId)) return;
            CaseNode root = Node(openConversationId);
            ClearSelection(); connecting = dragging = ""; selecting = false;
            openConversationId = "";
            pan = outerGraphPan; zoom = outerGraphZoom > 0 ? outerGraphZoom : 1;
            frameGraph = false;
            if (selectBlock && root != null) FocusNode(root);
            Repaint();
        }

        private void NavigateToNode(CaseNode node)
        {
            if (node != null && GraphOwners.TryGetValue(node.id, out string owner))
            {
                if (owner != openConversationId) OpenConversation(Node(owner));
            }
            else if (InsideConversation && node?.id != openConversationId) LeaveConversation(false);
        }

        private IEnumerable<CaseNode> DefaultDialogueChildren(CaseNode parent) =>
            document.links.Where(link => link?.from == parent.id).Select(link => Node(link.to)).Where(node => node?.kind == CaseNodeKind.Dialogue);

        private Rect ConversationEditButton(Rect rect) => new Rect(rect.x + 12 * zoom, rect.yMax - 32 * zoom, rect.width - 38 * zoom, 24 * zoom);

        private void DrawConversationCardFooter(CaseNode node, Rect rect)
        {
            CaseConversationSettings settings = CodeCaseConversationGraph.Settings(node);
            CaseNode[] members = document.nodes.Where(member => member != null &&
                GraphOwners.TryGetValue(member.id, out string owner) && owner == node.id).ToArray();
            int steps = members.Count(member => member.kind == CaseNodeKind.Dialogue);
            int branches = members.Length - steps;
            if (IsConsultationAsset)
            {
                bool poolReference = !string.IsNullOrEmpty(node.consultationPoolId);
                GUI.Label(new Rect(rect.x + 12 * zoom, rect.y + 42 * zoom, rect.width - 24 * zoom, 24 * zoom),
                    poolReference ? "무작위 상담 · " + node.consultationPoolId : steps + "개 상담 대사", cardCaption);
                Rect open = ConversationEditButton(rect);
                EditorGUI.DrawRect(open, new Color(0.23f, 0.34f, 0.35f));
                GUI.Label(open, poolReference ? "에피소드 모음 열기 →" : InsideConversation ? "← 상담 목록" : "상담 그래프 열기 →", cardButton);
                EditorGUIUtility.AddCursorRect(open, MouseCursor.Link);
                return;
            }
            string connection = settings.disconnectPolicy == TerminalDisconnectPolicy.Locked ? "중단 불가" :
                settings.disconnectPolicy == TerminalDisconnectPolicy.Abandon ? "중단 시 종료" :
                settings.redialSeconds > 0 ? "자동 재연결" : "수동 재연결";
            GUI.Label(new Rect(rect.x + 12 * zoom, rect.y + 62 * zoom, rect.width - 24 * zoom, 24 * zoom),
                steps + "개 대사 · " + branches + "개 조사 노드 · " + connection, cardCaption);
            Rect button = ConversationEditButton(rect);
            EditorGUI.DrawRect(button, new Color(0.23f, 0.34f, 0.35f));
            GUI.Label(button, InsideConversation ? "← 상위 그래프" : "대화 블럭 열기  →", cardButton);
            EditorGUIUtility.AddCursorRect(button, MouseCursor.Link);
        }

        private void DrawConversationSettings(SerializedProperty field, CaseNode node)
        {
            SerializedProperty settings = field.FindPropertyRelative("conversationSettings");
            EditorGUILayout.LabelField("연결 정책", EditorStyles.boldLabel);
            SerializedProperty disconnect = settings.FindPropertyRelative("disconnectPolicy");
            disconnect.enumValueIndex = EditorGUILayout.Popup("연결 중단", disconnect.enumValueIndex,
                new[] { "가능 · 다시 연결", "불가", "가능 · 대화 종료" });
            if ((TerminalDisconnectPolicy)disconnect.enumValueIndex == TerminalDisconnectPolicy.Resume)
            {
                SerializedProperty delay = settings.FindPropertyRelative("redialSeconds");
                int method = EditorGUILayout.Popup("재연결 방식", delay.doubleValue > 0 ? 1 : 0, new[] { "수동 전화", "자동 연결 요청" });
                if (method == 0) delay.doubleValue = 0;
                else
                {
                    if (delay.doubleValue <= 0) delay.doubleValue = 3;
                    delay.doubleValue = Math.Max(0.1, EditorGUILayout.DelayedDoubleField("대기 시간 (초)", delay.doubleValue));
                }
                SerializedProperty resume = settings.FindPropertyRelative("resumePolicy");
                resume.enumValueIndex = EditorGUILayout.Popup("이어지는 위치", resume.enumValueIndex, new[] { "중단한 위치 / 답변 대기", "현재 단계 처음" });
            }
            Property(settings, "introductionTitle", "연결 시 표제");
            Property(settings, "introductionSubtitle", "연결 시 부제");
            Property(settings, "pauseWorld", "대사 중 시간 정지");
            Property(settings, "stayConnected", "대사 후 질문 받기");
            if (!settings.FindPropertyRelative("stayConnected").boolValue)
                Property(settings, "keepEndScreen", "나갈 때까지 종료 화면 유지");
            Property(settings, "advanceWithEnter", "Enter로 다음 대사");
            Property(settings, "onComplete", "완료 시 상태 변경");
            if ((TerminalDisconnectPolicy)disconnect.enumValueIndex == TerminalDisconnectPolicy.Abandon)
                Property(settings, "onCancel", "중단 시 상태 변경");
            EditorGUILayout.Space(6);
            if (GUILayout.Button(InsideConversation ? "상위 그래프로 돌아가기" : "대화 블럭 열기", WrappedButton))
            {
                if (InsideConversation) LeaveConversation();
                else OpenConversation(node);
            }
        }

        private void DrawDialogueStep(SerializedProperty field, CaseNode node)
        {
            SerializedProperty step = field.FindPropertyRelative("dialogueStep");
            DrawLines(step.FindPropertyRelative("lines"), "대사");
            SerializedProperty goal = step.FindPropertyRelative("goal");
            SerializedProperty kind = goal.FindPropertyRelative("kind");
            EditorGUILayout.Space(6);
            kind.enumValueIndex = EditorGUILayout.Popup("단계 진행", kind.enumValueIndex, new[]
            { "대사 이후", "도움말 명령", "기존 선언 (호환)", "자료 연결", "명령 실행", "치환 삭제", "상태 조건" });
            TerminalGoalKind mode = (TerminalGoalKind)kind.enumValueIndex;
            if (mode == TerminalGoalKind.BindReference || mode == TerminalGoalKind.Invoke)
                DrawObjectId(goal.FindPropertyRelative("targetId"), "대상");
            if (mode == TerminalGoalKind.BindReference || mode == TerminalGoalKind.Invoke || mode == TerminalGoalKind.Free || mode == TerminalGoalKind.Allocate)
                Property(goal, "dataName", "치환 이름");
            if (mode == TerminalGoalKind.Invoke)
            {
                Property(goal, "operation", "명령 이름");
                Property(goal, "argumentCount", "인수 수 (-1: 모두)");
                Property(goal, "preferVariable", "치환 우선");
            }
            if (mode == TerminalGoalKind.StoryCondition) Property(goal, "condition", "진행 조건");
            if (mode != TerminalGoalKind.None) Property(goal, "acceptExisting", "이미 충족되면 진행");
            DrawAnswers(step.FindPropertyRelative("answers"), node);
            Property(step, "onComplete", "단계 완료 시 상태 변경");
            if (IsConversationAsset)
            {
                Property(step, "discoveries", "획득 자료 ID");
                Property(step, "reports", "관측 정보");
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("공통 다음 단계", EditorStyles.boldLabel);
            CaseNode next = DefaultDialogueChildren(node).FirstOrDefault();
            if (next == null) EditorGUILayout.LabelField("연결 없음 · 대화 종료", EditorStyles.wordWrappedLabel);
            else if (GUILayout.Button("→ " + next.DisplayName, WrappedButton)) SelectNode(next);
            if (next == null && GUILayout.Button("다음 단계 추가")) AddNode(CaseNodeKind.Dialogue, NextColumn(node), node);
            if (!IsConversationAsset) DrawDeliveredInformation(node);
        }

        private void DrawLines(SerializedProperty lines, string title)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(title + "  " + lines.arraySize + "개", EditorStyles.miniBoldLabel);
                if (GUILayout.Button("+", GUILayout.Width(27))) AppendLine(lines);
            }
            for (int i = 0; i < lines.arraySize; i++)
            {
                SerializedProperty line = lines.GetArrayElementAtIndex(i);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField((i + 1).ToString(), GUILayout.Width(22));
                    if (GUILayout.Button("−", GUILayout.Width(26))) { lines.DeleteArrayElementAtIndex(i--); continue; }
                    Property(line, "speaker", "화자");
                }
                Property(line, "speakerKey", "화자 번역 키");
                SerializedProperty translatedSpeaker = TutorialTranslationProperty(line, line.FindPropertyRelative("speakerKey").stringValue);
                if (translatedSpeaker != null) EditorGUILayout.PropertyField(translatedSpeaker, new GUIContent("화자 (한국어)"));
                Property(line, "textKey", "번역 키");
                SerializedProperty translated = TutorialTranslationProperty(line, line.FindPropertyRelative("textKey").stringValue);
                if (translated != null) EditorGUILayout.LabelField("한국어 번역 문구", EditorStyles.miniLabel);
                DrawLinkedText(translated ?? line.FindPropertyRelative("text"), 46);
                SerializedProperty extra = line.FindPropertyRelative("emotion");
                Property(line, "emotion", "감정");
                if ((TerminalEmotion)extra.enumValueIndex != TerminalEmotion.Normal)
                    Property(line, "effectSeconds", "효과 시간");
            }
        }

        private static void AppendLine(SerializedProperty lines)
        {
            int index = lines.arraySize;
            lines.arraySize++;
            SerializedProperty line = lines.GetArrayElementAtIndex(index);
            foreach (string key in new[] { "text", "textKey", "speaker", "speakerKey" }) line.FindPropertyRelative(key).stringValue = "";
            line.FindPropertyRelative("charactersPerSecond").doubleValue = 32;
            line.FindPropertyRelative("pauseAfter").doubleValue = 0.7;
            line.FindPropertyRelative("effectSeconds").doubleValue = 0.55;
            line.FindPropertyRelative("emotion").enumValueIndex = 0;
        }

        private void DrawAnswers(SerializedProperty answers, CaseNode node)
        {
            EditorGUILayout.Space(6);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("답변 분기  " + answers.arraySize + "개", EditorStyles.miniBoldLabel);
                if (GUILayout.Button("+", GUILayout.Width(27)))
                {
                    var keys = new HashSet<string>(CodeCaseConversationGraph.Step(node).answers.Select(answer => answer.key), StringComparer.OrdinalIgnoreCase);
                    int suffix = 1;
                    while (keys.Contains("a" + suffix)) suffix++;
                    int index = answers.arraySize;
                    answers.arraySize++;
                    SerializedProperty item = answers.GetArrayElementAtIndex(index);
                    item.FindPropertyRelative("key").stringValue = "a" + suffix;
                    item.FindPropertyRelative("nextStepId").stringValue = "";
                    item.FindPropertyRelative("endConversation").boolValue = false;
                    item.FindPropertyRelative("reply").arraySize = 0;
                    SerializedProperty effects = item.FindPropertyRelative("effects");
                    foreach (string key in new[] { "triggers", "quests", "withdrawEvidence", "releaseReferences" }) effects.FindPropertyRelative(key).arraySize = 0;
                }
            }
            if (answers.arraySize > 0 && CodeCaseConversationGraph.Step(node).goal.kind != TerminalGoalKind.None)
                EditorGUILayout.HelpBox("한 단계에서는 명령 진행 조건과 답변 분기 중 하나를 사용하세요.", MessageType.Warning);
            for (int i = 0; i < answers.arraySize; i++)
            {
                SerializedProperty answer = answers.GetArrayElementAtIndex(i);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("−", GUILayout.Width(26))) { answers.DeleteArrayElementAtIndex(i--); continue; }
                    Property(answer, "key", "답변 키");
                }
                SerializedProperty next = answer.FindPropertyRelative("nextStepId"), end = answer.FindPropertyRelative("endConversation");
                CaseNode[] choices = document.nodes.Where(candidate => candidate?.kind == CaseNodeKind.Dialogue &&
                    candidate.id != node.id && Owner(candidate) == Owner(node)).ToArray();
                var choicesText = new[] { "공통 다음 단계", "대화 종료" }.Concat(choices.Select(candidate => candidate.DisplayName + " · " +
                    ShortDialogue(candidate))).ToArray();
                int selected = end.boolValue ? 1 : 0;
                if (!end.boolValue && !string.IsNullOrEmpty(next.stringValue))
                {
                    int found = Array.FindIndex(choices, candidate => candidate.id == next.stringValue);
                    if (found >= 0) selected = found + 2;
                }
                int route = EditorGUILayout.Popup("다음 단계", selected, choicesText);
                if (route != selected)
                {
                    end.boolValue = route == 1;
                    next.stringValue = route >= 2 ? choices[route - 2].id : "";
                }
                if (GUILayout.Button("+ 이 답변의 다음 단계", WrappedButton))
                {
                    int index = i;
                    answers.serializedObject.ApplyModifiedProperties();
                    CreateAnswerStep(node, index);
                    return;
                }
                DrawLines(answer.FindPropertyRelative("reply"), "응답 직후 대사");
                Property(answer, "effects", "답변 효과");
                EditorGUILayout.Space(4);
            }
        }

        private static string ShortDialogue(CaseNode node)
        {
            string text = ObjectReferenceText.PlainText(CodeCaseConversationGraph.PrimaryLine(node)?.text).Replace('\n', ' ');
            return text.Length > 24 ? text.Substring(0, 24) + "…" : text;
        }

        private void CreateAnswerStep(CaseNode source, int answerIndex, Vector2? location = null)
        {
            TerminalConversationStep step = CodeCaseConversationGraph.Step(source);
            if (answerIndex >= step.answers.Length || string.IsNullOrEmpty(Owner(source))) return;
            string owner = Owner(source);
            Vector2 at = FreePosition(location ?? NextColumn(source) + new Vector2(0, 120f * (answerIndex + 1)), CaseNodeKind.Dialogue, owner);
            var next = new CaseNode { id = NewId("step"), kind = CaseNodeKind.Dialogue, title = "대사", conversationId = owner, x = at.x, y = at.y };
            next.consultationNode = source.consultationNode;
            if (next.consultationNode) next.title = "상담 대사";
            next.dialogueStep = CodeCaseConversationGraph.Step(next);
            Change("Add answer branch", () =>
            {
                document.nodes.Add(next);
                step.answers[answerIndex].nextStepId = next.id;
                step.answers[answerIndex].endConversation = false;
            });
            SelectNode(next);
        }

        private void DrawDeliveredInformation(CaseNode source)
        {
            string scope = GraphScope(source);
            foreach (CaseNode info in BranchPlan.Children(source).Where(node => node.kind == CaseNodeKind.Information && GraphScope(node) == scope))
                if (GUILayout.Button("→ " + BranchPlan.Label(info.informationId) + "  [획득]", WrappedButton)) SelectNode(info);
            DrawInformationButton(source);
        }

        public static void Open(TerminalConversationAsset asset)
        {
            CodeCaseWindow window = GetWindow<CodeCaseWindow>("Case Editor");
            if (window.CanSwitchDocument()) window.Guard(() => window.LoadConversationAsset(asset));
            window.Focus();
        }

        private void LoadConversationAsset(TerminalConversationAsset asset)
        {
            if (asset == null || asset.conversation == null) throw new CommandException("대화 에셋이 비어 있습니다.");
            CodeCaseDocument draft = CodeCaseConversationGraph.CreateDraft(asset.conversation, asset.name, asset.editorLayout);
            draft.translations = (asset.textTables ?? Array.Empty<ContentTextTableAsset>()).Where(table => table != null).Distinct()
                .SelectMany(table => table.entries ?? Array.Empty<TextTranslation>()).Select(row => row.Copy()).ToArray();
            foreach (string guid in AssetDatabase.FindAssets("t:KernelScenarioDefinition"))
            {
                KernelScenarioDefinition scenario = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                if (scenario != null && (scenario.terminalConversations ?? Array.Empty<TerminalConversationAsset>()).Contains(asset) && scenario.worldData != null)
                {
                    draft.previewWorldGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(scenario.worldData));
                    break;
                }
            }
            Undo.ClearUndo(this);
            ClearGraphParents();
            ClearSelection(); openConversationId = ""; graphOwners = null; branchPlan = null;
            document = draft; conversationAsset = asset; conversationAssetBasis = asset.conversation.Copy();
            consultationAsset = null;
            savedConversationTranslations = TranslationSnapshot(draft.translations);
            savedConversationLayout = LayoutSnapshot(asset.editorLayout);
            assetGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset)); savedSource = JsonUtility.ToJson(asset.conversation);
            document.id = "conversation_" + assetGuid;
            inlineObjectEditors.Clear(); dictionaryDrafts.Clear(); pendingCaptionPopup = null; ResetBrowser();
            graphClipboardFocus = true;
            pan = new Vector2(36, 36); zoom = 1;
            OpenConversation(draft.nodes.First(node => node.kind == CaseNodeKind.Conversation));
            RememberCleanDocument();
            SetStatus("대화 에셋 · 사건과 동일한 단계/분기 편집기");
        }

        private TextTranslation TutorialTranslation(string key)
        {
            if (!IsConversationAsset || string.IsNullOrEmpty(key)) return null;
            return (document.translations ?? Array.Empty<TextTranslation>()).FirstOrDefault(row => row != null &&
                row.key == key && string.Equals(row.language, "ko", StringComparison.OrdinalIgnoreCase));
        }

        private SerializedProperty TutorialTranslationProperty(SerializedProperty owner, string key)
        {
            TextTranslation row = TutorialTranslation(key);
            if (row == null) return null;
            int index = Array.IndexOf(document.translations, row);
            return owner.serializedObject.FindProperty(nameof(document)).FindPropertyRelative("translations")
                .GetArrayElementAtIndex(index).FindPropertyRelative("text");
        }

        private static string TranslationSnapshot(TextTranslation[] rows) => JsonUtility.ToJson(new TranslationDraft { rows = rows });
        private static string LayoutSnapshot(CaseCardLayout[] cards) =>
            JsonUtility.ToJson(new LayoutDraft { cards = cards ?? Array.Empty<CaseCardLayout>() });
        private static string NormalizeLayoutSnapshot(string snapshot)
        {
            if (string.IsNullOrEmpty(snapshot)) return snapshot;
            // An open editor draft may predate additional layout-only fields.
            try { return LayoutSnapshot(JsonUtility.FromJson<LayoutDraft>(snapshot)?.cards); }
            catch (ArgumentException) { return snapshot; }
        }

        private void SaveConversationTranslations()
        {
            TextTranslation[] draft = document.translations ?? Array.Empty<TextTranslation>();
            ContentTextTableAsset[] tables = (conversationAsset.textTables ?? Array.Empty<ContentTextTableAsset>())
                .Where(table => table != null).Distinct().ToArray();
            TextTranslation[] existing = tables.SelectMany(table => table.entries ?? Array.Empty<TextTranslation>()).ToArray();
            if (TranslationSnapshot(draft) == TranslationSnapshot(existing)) return;
            if (TranslationSnapshot(existing) != savedConversationTranslations)
                throw new CommandException("대화의 번역 테이블이 다른 곳에서 변경됐습니다. 다시 열어 주세요.");
            if (tables.Length == 0) throw new CommandException("번역 문구를 저장할 텍스트 테이블을 대화 에셋에 연결하세요.");
            var catalog = new ContentTextCatalog();
            catalog.Install(draft);
            (string, string) Key(TextTranslation row) => (row.key, ContentTextCatalog.Locale(row.language));
            var byKey = draft.ToDictionary(Key);
            var originalKeys = new HashSet<(string, string)>(existing.Select(Key));
            foreach (ContentTextTableAsset table in tables)
            {
                TextTranslation[] rows = (table.entries ?? Array.Empty<TextTranslation>())
                    .Select(row => byKey.TryGetValue(Key(row), out TextTranslation edited) ? edited.Copy() : row.Copy()).ToArray();
                if (table == tables[0])
                    rows = rows.Concat(draft.Where(row => !originalKeys.Contains(Key(row))).Select(row => row.Copy())).ToArray();
                if (TranslationSnapshot(table.entries) == TranslationSnapshot(rows)) continue;
                Undo.RecordObject(table, "Save conversation translations");
                table.entries = rows;
                EditorUtility.SetDirty(table);
            }
            savedConversationTranslations = TranslationSnapshot(tables.SelectMany(table => table.entries).ToArray());
        }

        private void SaveConversationAsset()
        {
            if (JsonUtility.ToJson(conversationAsset.conversation) != savedSource)
                throw new CommandException("대화 에셋이 다른 곳에서 변경됐습니다. 다시 열어 주세요.");
            if (!string.IsNullOrEmpty(savedConversationLayout) &&
                LayoutSnapshot(conversationAsset.editorLayout) != NormalizeLayoutSnapshot(savedConversationLayout))
                throw new CommandException("대화의 그래프 배치가 다른 곳에서 변경됐습니다. 다시 열어 주세요.");
            CaseNode root = document.nodes.Single(node => node.kind == CaseNodeKind.Conversation);
            TerminalConversationDefinition definition = CodeCaseConversationGraph.BuildDefinition(document, root, conversationAssetBasis);
            SaveConversationTranslations();
            Undo.RecordObject(conversationAsset, "Save conversation block");
            conversationAsset.conversation = definition;
            conversationAsset.editorLayout = CodeCaseGraphLayout.Capture(document);
            EditorUtility.SetDirty(conversationAsset);
            AssetDatabase.SaveAssets();
            conversationAssetBasis = definition.Copy(); savedSource = JsonUtility.ToJson(definition);
            savedConversationLayout = LayoutSnapshot(conversationAsset.editorLayout);
        }
    }
}
