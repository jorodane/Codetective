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
        [SerializeField] private ScriptableObject consultationAsset;
        private bool IsConsultationAsset => consultationAsset != null;
        [SerializeField] private KernelScenarioDefinition consultationScenario;
        private bool IsWalkInPlan => consultationAsset is ClinicDayPlanAsset plan && consultationScenario != null &&
            (consultationScenario.storyVisits ?? Array.Empty<ClinicDayPlanAsset>()).Contains(plan);
        private bool IsConsultationPool => consultationAsset is ConsultationPoolAsset;
        private bool IsStandaloneGraph => IsConversationAsset || IsConsultationAsset;

        internal static bool CanOpenConsultationAsset(ScriptableObject asset) =>
            asset is ConsultationPoolAsset || asset is ClinicDayPlanAsset ||
            asset is StoryMailAsset mail && mail.message?.HasReservation == true && mail.message.reservation?.appointment != null;

        public static void OpenConsultation(ScriptableObject asset)
        {
            CodeCaseWindow window = GetWindow<CodeCaseWindow>("Case Editor");
            if (window.CanSwitchDocument()) window.Guard(() => window.LoadConsultationAsset(asset));
            window.Focus();
        }

        private void LoadConsultationAsset(ScriptableObject asset, bool keepParents = false)
        {
            CodeCaseDocument draft;
            if (asset is ConsultationPoolAsset pool)
                draft = CodeCaseConsultationGraph.CreateDraft(pool.episodes, pool.name, pool.editorLayout);
            else if (asset is ClinicDayPlanAsset day)
                draft = CodeCaseConsultationGraph.CreateDraft(day.plan.appointments, day.name, day.editorLayout);
            else if (asset is StoryMailAsset mail && CanOpenConsultationAsset(mail))
                draft = CodeCaseConsultationGraph.CreateDraft(new[] { mail.message.reservation.appointment }, mail.name, mail.consultationLayout);
            else throw new CommandException("상담 에셋을 선택하세요.");
            consultationScenario = null;
            consultationItems = null;
            foreach (string guid in AssetDatabase.FindAssets("t:KernelScenarioDefinition"))
            {
                KernelScenarioDefinition scenario = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                if (scenario == null) continue;
                bool contains = asset is ConsultationPoolAsset p &&
                        (scenario.consultationPools ?? Array.Empty<ConsultationPoolAsset>()).Contains(p) ||
                    asset is ClinicDayPlanAsset d && ((scenario.clinicDays ?? Array.Empty<ClinicDayPlanAsset>()).Contains(d) ||
                        (scenario.storyVisits ?? Array.Empty<ClinicDayPlanAsset>()).Contains(d)) ||
                    asset is StoryMailAsset m && (scenario.mail ?? Array.Empty<StoryMailAsset>()).Contains(m);
                if (!contains) continue;
                consultationScenario = scenario;
                if (scenario.worldData != null)
                    draft.previewWorldGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(scenario.worldData));
                break;
            }
            Undo.ClearUndo(this);
            if (!keepParents) ClearGraphParents();
            ClearSelection();
            openConversationId = ""; connecting = dragging = ""; graphOwners = null; branchPlan = null;
            conversationAsset = null; conversationAssetBasis = null;
            consultationAsset = asset; document = draft;
            assetGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset));
            document.id = "consultation_" + assetGuid;
            savedSource = JsonUtility.ToJson(asset);
            inlineObjectEditors.Clear(); dictionaryDrafts.Clear(); pendingCaptionPopup = null; ResetBrowser();
            graphClipboardFocus = true;
            RememberCleanDocument();
            pan = new Vector2(36, 36); zoom = 1; focusEntry = false; frameGraph = true;
            SetStatus("상담 그래프 · 상담 시작 노드를 더블클릭하여 대사와 선택지를 편집하세요.");
        }

        private void ValidateConsultationDraft()
        {
            ValidateConsultationMotions();
            ValidateExchangeItems();
            if (consultationAsset is ConsultationPoolAsset pool)
            {
                if (!CommandParser.IsIdentifier(pool.poolId)) throw new CommandException("상담 모음의 ID를 지정하세요.");
                CodeCaseConsultationGraph.BuildPool(document);
            }
            else if (consultationAsset is ClinicDayPlanAsset day)
                CodeCaseConsultationGraph.BuildAppointments(document, day.plan.appointments, scheduled: !IsWalkInPlan);
            else if (consultationAsset is StoryMailAsset mail)
                CodeCaseConsultationGraph.BuildAppointments(document, new[] { mail.message.reservation.appointment });
        }

        private void SaveConsultationAsset()
        {
            if (JsonUtility.ToJson(consultationAsset) != savedSource)
                throw new CommandException("상담 에셋이 다른 곳에서 변경됐습니다. 다시 열어 주세요.");
            // Compile first; an invalid draft must not overwrite the asset.
            ValidateConsultationDraft();
            CaseCardLayout[] layout = CodeCaseGraphLayout.Capture(document);
            Undo.RecordObject(consultationAsset, "Save consultation graph");
            if (consultationAsset is ConsultationPoolAsset pool)
            {
                pool.episodes = CodeCaseConsultationGraph.BuildPool(document);
                pool.editorLayout = layout;
            }
            else if (consultationAsset is ClinicDayPlanAsset day)
            {
                day.plan.appointments = CodeCaseConsultationGraph.BuildAppointments(document, day.plan.appointments, scheduled: !IsWalkInPlan);
                day.editorLayout = layout;
            }
            else if (consultationAsset is StoryMailAsset mail)
            {
                mail.message.reservation.appointment = CodeCaseConsultationGraph.BuildAppointments(document,
                    new[] { mail.message.reservation.appointment }).Single();
                mail.consultationLayout = layout;
            }
            EditorUtility.SetDirty(consultationAsset);
            AssetDatabase.SaveAssets();
            savedSource = JsonUtility.ToJson(consultationAsset);
        }

        private void AddConsultationEpisode(Vector2 at)
        {
            if (!IsConsultationPool || InsideConversation) return;
            int suffix = 1;
            while (document.nodes.Any(node => node?.kind == CaseNodeKind.Conversation && node.consultationKey == "episode_" + suffix)) suffix++;
            at = FreePosition(at, CaseNodeKind.Conversation, "");
            CaseNode root = null;
            Change("Add consultation episode", () => root = CodeCaseConsultationGraph.AddEpisode(document, "episode_" + suffix, at.x, at.y));
            OpenConversation(root);
        }

        private void OpenLinkedConsultationPool(string id, string sourceId)
        {
            ConsultationPoolAsset pool = AssetDatabase.FindAssets("t:ConsultationPoolAsset")
                .Select(guid => AssetDatabase.LoadAssetAtPath<ConsultationPoolAsset>(AssetDatabase.GUIDToAssetPath(guid)))
                .FirstOrDefault(asset => asset != null && asset.poolId == id);
            if (pool == null) { SetStatus("연결된 상담 에피소드 모음을 찾을 수 없습니다: " + id, MessageType.Warning); return; }
            EnterLinkedGraph(pool, sourceId);
        }

        private void DrawConsultationRoot(SerializedProperty field, CaseNode node)
        {
            EditorGUILayout.LabelField(IsConsultationPool ? "상담 에피소드" : node.DisplayName, EditorStyles.boldLabel);
            if (IsConsultationPool)
            {
                EditorGUI.BeginChangeCheck();
                Property(field, "consultationKey", "에피소드 ID");
                if (EditorGUI.EndChangeCheck())
                    field.FindPropertyRelative("title").stringValue = field.FindPropertyRelative("consultationKey").stringValue;
            }
            else
            {
                DrawBooking(field, node);
                Property(field, "consultationArrivalDelaySeconds", "입실 대기 시간 (초)");
                Property(field, "consultationGreeting", "입실 인사");
                Property(field, "consultationFarewell", "마무리 인사");
                SerializedProperty rules = field.FindPropertyRelative("visitRules");
                Property(rules, "condition", "방문 조건");
                Property(rules, "onArrival", "입실 시");
                Property(rules, "onCompleted", "상담 완료 시");
                Property(rules, "onTimeLimit", "시간 초과 시");
                Property(rules, "securityIntervention", "퇴실 시 보안 개입 연출");
            }
            if (!string.IsNullOrEmpty(node.consultationPoolId))
            {
                EditorGUILayout.LabelField("에피소드 모음", node.consultationPoolId);
                if (GUILayout.Button("상담 에피소드 모음 열기", WrappedButton))
                {
                    if (field.serializedObject.ApplyModifiedProperties()) Edited();
                    OpenLinkedConsultationPool(node.consultationPoolId, node.id);
                }
                return;
            }
            if (GUILayout.Button(InsideConversation ? "상위 그래프로 돌아가기" : "상담 그래프 열기"))
            {
                if (InsideConversation) LeaveConversation();
                else OpenConversation(node);
            }
            DrawFlowChildren(node, CaseNodeKind.Dialogue, "첫 상담 대사 추가", false);
        }

        internal static readonly string[] ExpressionLabels = { "차분함", "미소", "걱정", "생각에 잠김", "궁금함", "단호함" };

        private void DrawConsultationLine(SerializedProperty field, CaseNode node)
        {
            SerializedProperty step = field.FindPropertyRelative("dialogueStep");
            SerializedProperty lines = step.FindPropertyRelative("lines");
            if (lines.arraySize == 0) AppendLine(lines);
            DrawLinkedText(lines.GetArrayElementAtIndex(0).FindPropertyRelative("text"), 85);
            SerializedProperty data = field.FindPropertyRelative("consultationLine");
            var emotion = data.FindPropertyRelative("emotion");
            emotion.enumValueIndex = EditorGUILayout.Popup("표정", emotion.enumValueIndex, ExpressionLabels);
            DrawConsultationMotion(data.FindPropertyRelative("motionId"));
            DrawOpeningGesture(node, data.FindPropertyRelative("gestureId"));
            if (!IsConsultationPool)
            {
                EditorGUILayout.Space(6);
                DrawReactions(data.FindPropertyRelative("reactions"));
                EditorGUILayout.LabelField("수집 가능한 단서", EditorStyles.boldLabel);
                Property(data, "keyword", "단서 이름");
                Property(data, "fact", "단서 ID");
                Property(data, "dataName", "치환 이름");
                Property(data, "kind", "자료형");
            }
            SerializedProperty labels = data.FindPropertyRelative("responses");
            SerializedProperty answers = step.FindPropertyRelative("answers");
            SerializedProperty outcomes = data.FindPropertyRelative("responseRoutes");
            EditorGUILayout.Space(6);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("응답 선택지  " + labels.arraySize + "개", EditorStyles.boldLabel);
                if (GUILayout.Button("+", GUILayout.Width(27)))
                {
                    int index = labels.arraySize;
                    labels.arraySize++;
                    labels.GetArrayElementAtIndex(index).stringValue = "";
                    AppendConsultationAnswer(answers);
                    AppendChoiceOutcome(outcomes);
                }
            }
            for (int i = 0; i < labels.arraySize; i++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("−", GUILayout.Width(24)))
                    {
                        labels.DeleteArrayElementAtIndex(i);
                        if (i < outcomes.arraySize) outcomes.DeleteArrayElementAtIndex(i);
                        answers.DeleteArrayElementAtIndex(i--); continue;
                    }
                    EditorGUILayout.PropertyField(labels.GetArrayElementAtIndex(i), new GUIContent("선택지 " + (i + 1)));
                }
                if (i >= answers.arraySize) continue;
                SerializedProperty answer = answers.GetArrayElementAtIndex(i);
                SerializedProperty next = answer.FindPropertyRelative("nextStepId"), end = answer.FindPropertyRelative("endConversation");
                CaseNode[] choices = document.nodes.Where(candidate => candidate?.kind == CaseNodeKind.Dialogue &&
                    candidate.id != node.id && Owner(candidate) == Owner(node)).ToArray();
                string[] captions = new[] { "공통 다음 대사", "상담 종료" }.Concat(choices.Select(ShortDialogue)).ToArray();
                int selected = end.boolValue ? 1 : 0;
                if (!end.boolValue && !string.IsNullOrEmpty(next.stringValue))
                {
                    int index = Array.FindIndex(choices, candidate => candidate.id == next.stringValue);
                    if (index >= 0) selected = index + 2;
                }
                int route = EditorGUILayout.Popup("다음 대사", selected, captions);
                if (route != selected)
                {
                    end.boolValue = route == 1; next.stringValue = route >= 2 ? choices[route - 2].id : "";
                }
                if (!IsConsultationPool)
                {
                    while (outcomes.arraySize <= i) AppendChoiceOutcome(outcomes);
                    DrawChoiceOutcome(outcomes.GetArrayElementAtIndex(i));
                }
                if (GUILayout.Button("+ 이 응답의 다음 대사", WrappedButton))
                {
                    field.serializedObject.ApplyModifiedProperties();
                    CreateAnswerStep(node, i);
                    return;
                }
            }
            DrawFlowChildren(node, CaseNodeKind.Dialogue, "공통 다음 대사 추가", false);
            if (!DefaultDialogueChildren(node).Any()) EditorGUILayout.LabelField("공통 연결 없음 · 상담 종료", EditorStyles.wordWrappedLabel);
        }

        private void DrawReactions(SerializedProperty reactions)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("기억에 따른 대사  " + reactions.arraySize + "개", EditorStyles.boldLabel);
                if (GUILayout.Button("+", GUILayout.Width(27)))
                {
                    int index = reactions.arraySize++;
                    var added = reactions.GetArrayElementAtIndex(index);
                    added.FindPropertyRelative("trigger").stringValue = "";
                    added.FindPropertyRelative("sentence").stringValue = "";
                }
            }
            if (reactions.arraySize == 0) return;
            EditorGUILayout.HelpBox("위에서부터 처음 일치하는 기록의 대사를 사용합니다. 응답과 다음 대사는 그대로입니다.", MessageType.None);
            for (int i = 0; i < reactions.arraySize; i++)
            {
                var row = reactions.GetArrayElementAtIndex(i);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("−", GUILayout.Width(24)))
                    {
                        reactions.DeleteArrayElementAtIndex(i--);
                        continue;
                    }
                    var flag = row.FindPropertyRelative("trigger");
                    EditorGUILayout.PropertyField(flag, new GUIContent("기록 ID"));
                    if (GUILayout.Button("물건", GUILayout.Width(48)))
                    {
                        string path = flag.propertyPath;
                        var menu = new GenericMenu();
                        foreach (var item in ConsultationSupplies())
                        {
                            string trigger = KernelRuntime.SupplyGivenTrigger(item.Key);
                            menu.AddItem(new GUIContent("건넨 비품/" + item.Value), flag.stringValue == trigger, () => SetSerializedText(path, trigger));
                        }
                        foreach (var gift in ExchangeItems(ConsultationExchange.Keepsake))
                        {
                            string trigger = KernelRuntime.KeepsakeTrigger(gift.Key);
                            menu.AddItem(new GUIContent("받은 기념품/" + gift.Value), flag.stringValue == trigger, () => SetSerializedText(path, trigger));
                        }
                        if (menu.GetItemCount() == 0) menu.AddDisabledItem(new GUIContent("등록된 물건 없음"));
                        menu.ShowAsContext();
                    }
                }
                DrawLinkedText(row.FindPropertyRelative("sentence"), 56);
            }
        }

        private static void AppendConsultationAnswer(SerializedProperty answers)
        {
            int suffix = 1;
            while (Enumerable.Range(0, answers.arraySize).Any(index =>
                answers.GetArrayElementAtIndex(index).FindPropertyRelative("key").stringValue == "a" + suffix)) suffix++;
            int index = answers.arraySize++;
            SerializedProperty answer = answers.GetArrayElementAtIndex(index);
            answer.FindPropertyRelative("key").stringValue = "a" + suffix;
            answer.FindPropertyRelative("nextStepId").stringValue = "";
            answer.FindPropertyRelative("endConversation").boolValue = false;
            answer.FindPropertyRelative("reply").arraySize = 0;
        }
    }
}
