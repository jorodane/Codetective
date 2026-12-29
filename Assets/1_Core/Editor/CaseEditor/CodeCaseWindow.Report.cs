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
        [SerializeField] private bool editingReport;
        [SerializeField] private int reportPage, reportQuestion, reportSlot, reportAlternative, reportCorrection;

        internal static void OpenReport(CodeCaseAsset asset)
        {
            Open(asset);
            Editing(asset)?.ShowReport();
        }

        private void ShowReport()
        {
            if (InsideConversation) LeaveConversation(selectBlock: false);
            ClearSelection();
            editingReport = true;
            connecting = "";
            inspectorScroll = Vector2.zero;
            Repaint();
        }

        private void DrawCaseReport()
        {
            GUILayout.Space(8);
            EditorGUILayout.LabelField("조사 보고서", EditorStyles.boldLabel);
            CaseReportForm form = document.report;
            if (form == null)
            {
                if (GUILayout.Button("보고서 만들기", EditorStyles.miniButton))
                    Change("Create investigation report", () => document.report = new CaseReportForm());
                return;
            }
            DrawReportStart(form);
            if (UsesActionFlow)
            {
                EditorGUILayout.LabelField("답안 제출 순서", EditorStyles.miniBoldLabel);
                CaseNode[] checkpoints = CodeCaseReportGraph.OrderedNodes(document);
                for (int i = 0; i < checkpoints.Length; i++)
                {
                    CaseNode node = checkpoints[i];
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button((i + 1) + " · " + node.DisplayName, WrappedButton, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true)))
                        { SelectNode(node); GUIUtility.ExitGUI(); }
                        int order = i + 1;
                        using (new EditorGUI.DisabledScope(i == 0))
                            if (GUILayout.Button("↑", EditorStyles.miniButton, GUILayout.Width(24)))
                            { Change("Reorder report checkpoints", () => CodeCaseReportGraph.Move(document, node.id, order - 1)); GUIUtility.ExitGUI(); }
                        using (new EditorGUI.DisabledScope(i == checkpoints.Length - 1))
                            if (GUILayout.Button("↓", EditorStyles.miniButton, GUILayout.Width(24)))
                            { Change("Reorder report checkpoints", () => CodeCaseReportGraph.Move(document, node.id, order + 1)); GUIUtility.ExitGUI(); }
                    }
                }
                if (GUILayout.Button("답안 노드 추가"))
                { AddNode(CaseNodeKind.Report, GraphPoint(canvasSize * 0.45f)); GUIUtility.ExitGUI(); }
                EditorGUILayout.HelpBox("노드의 제출 순서는 배치와 별개입니다. 앞 단계의 승인과 입력 연결이 충족되면 다음 답안이 열리고, 승인된 답안의 출력 연결이 해금됩니다.", MessageType.Info);
            }
            else
            {
                CaseReportPage page = DrawReportArray("페이지", form.pages, ref reportPage,
                    item => string.IsNullOrWhiteSpace(item.title) ? item.titleKey : item.title,
                    NewReportPage, items => Change("Edit report pages", () => form.pages = items));
                if (page != null) DrawReportPage(page, null);
            }
            DrawFinalReportEffects();
            if (GUILayout.Button("답안 제공 경로 검사")) CheckReportPaths();
        }

        private void DrawReportStart(CaseReportForm form)
        {
            CaseNode[] starts = document.nodes.Where(CodeCaseCompiler.CanStartReport).ToArray();
            string[] startIds = new[] { "" }.Concat(starts.Select(node => node.id)).ToArray();
            string[] startLabels = new[] { "자동 · 메일 확인/선택" }.Concat(starts.Select(NodeCaption)).ToArray();
            if (!string.IsNullOrEmpty(form.startNodeId) && !startIds.Contains(form.startNodeId))
            {
                startIds = startIds.Append(form.startNodeId).ToArray();
                startLabels = startLabels.Append("누락된 노드").ToArray();
            }
            int start = Mathf.Max(0, Array.IndexOf(startIds, form.startNodeId ?? ""));
            int next = EditorGUILayout.Popup("조사 착수", start, startLabels);
            if (next != start) Change("Set report availability", () => form.startNodeId = startIds[next]);
        }

        private void DrawFinalReportEffects()
        {
            GUILayout.Space(6);
            using (var serialized = new SerializedObject(this))
            {
                SerializedProperty settings = serialized.FindProperty(nameof(document)).FindPropertyRelative("report");
                Property(settings, "onComplete", "최종 제출 시 상태 변경");
                if (serialized.ApplyModifiedProperties()) Edited();
            }
        }

        private void CheckReportPaths()
        {
            var warnings = BranchPlan.ReportWarnings();
            SetStatus(warnings.Count == 0 ? "답안 · 모든 단계에 제출 전 제공 경로가 있습니다." :
                string.Join(" · ", warnings), warnings.Count == 0 ? MessageType.Info : MessageType.Warning);
        }

        private CaseReportPage NewReportPage() => new CaseReportPage
        { id = NewId("page"), title = "조사 내용", questions = new[] { NewReportQuestion() } };

        private void DrawReportNode(CaseNode node)
        {
            CaseNode[] checkpoints = CodeCaseReportGraph.OrderedNodes(document);
            int order = Array.IndexOf(checkpoints, node);
            int selected = EditorGUILayout.Popup("제출 순서", Mathf.Max(0, order),
                Enumerable.Range(1, checkpoints.Length).Select(number => number + " / " + checkpoints.Length).ToArray());
            if (selected != order)
            {
                Change("Reorder report checkpoint", () => CodeCaseReportGraph.Move(document, node.id, selected + 1));
                GUIUtility.ExitGUI();
            }
            if (node.reportPage == null)
            {
                if (GUILayout.Button("답안 페이지 만들기")) Change("Create report page", () => node.reportPage = NewReportPage());
                return;
            }
            CaseMail mail = document.EntryMail?.mail;
            if (order == checkpoints.Length - 1 && string.IsNullOrEmpty(mail?.profileId))
                EditorGUILayout.LabelField(string.IsNullOrEmpty(mail?.returnedCaseId) ? "최종 보고서" : "최종 보고서 · 추가 제출 (필수)", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("입력 연결 충족 → 답안 승인 → 출력 경로 해금", EditorStyles.wordWrappedLabel);
            DrawReportPage(node.reportPage, node);
            if (GUILayout.Button("답안 제공 경로 검사")) CheckReportPaths();
        }

        private void DrawReportPage(CaseReportPage page, CaseNode checkpoint)
        {
            using (new GUILayout.VerticalScope(GUI.skin.box))
            {
                ReportText("제목", page.title, value => page.title = value);
                ReportText("제목 번역 키", page.titleKey, value => page.titleKey = value);
                EditorGUILayout.LabelField("제출 후 남길 단서 · 다음 양식이 열리기 전까지", EditorStyles.wordWrappedMiniLabel);
                string lead = EditorGUILayout.TextArea(page.lead ?? "", WrappedTextArea, GUILayout.MinHeight(38));
                if (lead != (page.lead ?? "")) Change("Edit investigation lead", () => page.lead = lead);
                ReportText("단서 번역 키", page.leadKey, value => page.leadKey = value);
                CaseReportQuestion question = DrawReportArray("질문", page.questions, ref reportQuestion,
                    item => string.IsNullOrWhiteSpace(item.prompt) ? item.promptKey : item.prompt,
                    NewReportQuestion, items => Change("Edit report questions", () => page.questions = items));
                if (question != null) DrawReportQuestion(question, checkpoint);
            }
        }

        private CaseReportQuestion NewReportQuestion() => new CaseReportQuestion
        {
            id = NewId("question"), prompt = "", slots = new[] { NewReportSlot() }
        };

        private CaseReportSlot NewReportSlot() => new CaseReportSlot { id = NewId("slot") };

        private void DrawReportQuestion(CaseReportQuestion question, CaseNode checkpoint)
        {
            GUILayout.Space(4);
            EditorGUILayout.LabelField("질문 문구", EditorStyles.miniBoldLabel);
            string prompt = EditorGUILayout.TextArea(question.prompt ?? "", WrappedTextArea, GUILayout.MinHeight(46), GUILayout.ExpandWidth(true));
            if (prompt != (question.prompt ?? "")) Change("Edit report question", () => question.prompt = prompt);
            ReportText("질문 번역 키", question.promptKey, value => question.promptKey = value);

            CaseReportSlot slot = DrawReportArray("제출칸", question.slots, ref reportSlot, item => item.label,
                NewReportSlot, items => Change("Edit report slots", () => question.slots = items));
            if (slot == null) return;
            ReportText("제출칸 문구", slot.label, value => slot.label = value);
            ReportText("문구 번역 키", slot.labelKey, value => slot.labelKey = value);
            CaseReportCorrection correction = DrawReportArray("자료별 반려 안내", slot.corrections ?? Array.Empty<CaseReportCorrection>(),
                ref reportCorrection, item => BranchPlan.Label(item.entityId), () => new CaseReportCorrection(),
                items => Change("Edit corrections", () => slot.corrections = items));
            if (correction != null)
            {
                DrawObjectPicker(correction.entityId, "자료 선택", new Parameter("", DataKind.Any),
                    value => Change("Select rejected material", () => correction.entityId = value?.id ?? ""),
                    allowEmpty: true, fieldLabel: "반려 자료");
                ReportText("반려 사유", correction.message, value => correction.message = value);
                bool keep = EditorGUILayout.Toggle(new GUIContent("이전 승인 유지",
                    "과거에 이 칸에서 승인된 답안을 불러올 때만 유지합니다. 새 제출은 반려합니다."), correction.keepReceipt);
                if (keep != correction.keepReceipt) Change("Keep previously accepted answer", () => correction.keepReceipt = keep);
            }

            CaseReportAnswer alternative = DrawReportArray("인정 자료", slot.alternatives, ref reportAlternative,
                item => BranchPlan.Label(item.entityId), () => new CaseReportAnswer(),
                items => Change("Edit report alternatives", () => slot.alternatives = items));
            if (alternative == null) return;
            DrawObjectPicker(alternative.entityId, "자료 선택", new Parameter("", DataKind.Any),
                value => Change("Set report answer", () =>
                {
                    if (alternative.entityId == (value?.id ?? "")) return;
                    alternative.entityId = value?.id ?? "";
                    alternative.fields = Array.Empty<CaseReportField>();
                }), allowEmpty: true, fieldLabel: "인정 자료");
            ReportText("승인 시 조건 ID", alternative.acceptedTrigger, value => alternative.acceptedTrigger = value);
            bool alias = EditorGUILayout.Toggle("치환문 등록 필요", alternative.requireAlias);
            if (alias != alternative.requireAlias) Change("Require registered reference", () => alternative.requireAlias = alias);
            ReportText("속성 부족 안내", alternative.incompleteMessage, value => alternative.incompleteMessage = value);
            if (!string.IsNullOrEmpty(alternative.entityId)) DrawReportFields(slot, alternative, checkpoint);

            int covered = (slot.alternatives ?? Array.Empty<CaseReportAnswer>()).Count(answer => BranchPlan.ReportAnswerCovered(checkpoint, answer));
            EditorGUILayout.LabelField("제공 경로가 있는 인정 자료: " + covered + " / " + (slot.alternatives?.Length ?? 0), EditorStyles.wordWrappedLabel);
        }

        private void DrawReportFields(CaseReportSlot slot, CaseReportAnswer answer, CaseNode checkpoint)
        {
            DrawReportSourceRow("자료 발견", BranchPlan.ReportSources(checkpoint, answer.entityId));
            EditorGUILayout.Space(3);
            EditorGUILayout.LabelField("필수 관측 속성", EditorStyles.miniBoldLabel);
            foreach (VariableDefinition field in BranchPlan.InformationFields(answer.entityId))
            {
                CaseReportField requirement = (answer.fields ?? Array.Empty<CaseReportField>()).FirstOrDefault(item => field.Matches(item.code));
                string label = field.LabelFor(CommandLocale.Korean);
                if (string.IsNullOrWhiteSpace(label)) label = field.NameFor(CommandLocale.Korean);
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool required = EditorGUILayout.ToggleLeft(label, requirement != null, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
                    if (required != (requirement != null))
                    {
                        Change("Select report field", () =>
                        {
                            var fields = (answer.fields ?? Array.Empty<CaseReportField>()).Where(item => !field.Matches(item.code));
                            answer.fields = (required ? fields.Append(new CaseReportField { code = field.Code }) : fields).ToArray();
                        });
                        GUIUtility.ExitGUI();
                    }
                    if (requirement != null) DrawReportSources(BranchPlan.ReportSources(checkpoint, answer.entityId, requirement));
                }
                if (requirement == null) continue;

                bool match = EditorGUILayout.ToggleLeft("특정 관측값 요구", requirement.matchValue);
                var type = new Parameter(field.Code, field.Kind, field.SchemaId);
                if (match != requirement.matchValue)
                {
                    Change("Set report value condition", () =>
                    {
                        requirement.matchValue = match;
                        if (match && (requirement.expected == null || requirement.expected.kind == DataKind.Empty))
                        {
                            Datum initial = BranchPlan.InformationValue(answer.entityId, field.Code);
                            requirement.expected = initial.kind != DataKind.Empty ? initial : NewValue(ValueKind(type));
                        }
                    });
                    GUIUtility.ExitGUI();
                }
                if (requirement.matchValue)
                    DrawTypedValue("report/" + slot.id + "/" + reportAlternative + "/" + field.Code, type, requirement.expected,
                        value => Change("Edit required report value", () => requirement.expected = value), allowEmpty: false, fieldLabel: "인정 값");
            }
            foreach (CaseReportField missing in (answer.fields ?? Array.Empty<CaseReportField>()).Where(item =>
                !BranchPlan.InformationFields(answer.entityId).Any(field => field.Matches(item.code))))
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("누락된 속성 · " + missing.code, EditorStyles.wordWrappedLabel);
                    if (GUILayout.Button("−", EditorStyles.miniButton, GUILayout.Width(24)))
                        Change("Remove missing report field", () => answer.fields = answer.fields.Where(item => item != missing).ToArray());
                }
        }

        private void DrawReportSourceRow(string label, CaseReportSource[] sources)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(label, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
                DrawReportSources(sources);
            }
        }

        private void DrawReportSources(CaseReportSource[] sources)
        {
            string text = sources.Length == 0 ? "누락" : "✓ " + sources.Length + "곳";
            using (new EditorGUI.DisabledScope(sources.Length == 0))
                if (GUILayout.Button(new GUIContent(text, string.Join("\n", sources.Select(source => source.label))),
                    EditorStyles.miniButton, GUILayout.Width(66)))
                {
                    var menu = new GenericMenu();
                    foreach (CaseReportSource source in sources)
                    {
                        if (string.IsNullOrEmpty(source.nodeId)) menu.AddDisabledItem(new GUIContent(source.label));
                        else
                        {
                            CaseReportSource item = source;
                            menu.AddItem(new GUIContent(item.label.Replace("/", " · ")), false, () =>
                            {
                                CaseNode node = Node(item.nodeId);
                                if (node != null) SelectNode(node);
                            });
                        }
                    }
                    menu.ShowAsContext();
                }
        }

        private void ReportText(string label, string current, Action<string> set)
        {
            string value = EditorGUILayout.TextField(label, current ?? "");
            if (value != (current ?? "")) Change("Edit investigation report", () => set(value));
        }

        private T DrawReportArray<T>(string label, T[] items, ref int index, Func<T, string> caption, Func<T> create, Action<T[]> assign) where T : class
        {
            items ??= Array.Empty<T>();
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(label, EditorStyles.miniBoldLabel, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
                GUILayout.Label(items.Length.ToString(), EditorStyles.miniLabel, GUILayout.Width(26));
                if (GUILayout.Button(new GUIContent("+", label + " 추가"), EditorStyles.miniButton, GUILayout.Width(24)))
                {
                    T added = create();
                    assign(items.Append(added).ToArray());
                    index = items.Length;
                    GUIUtility.ExitGUI();
                    return null;
                }
            }
            if (items.Length == 0) return null;
            index = Mathf.Clamp(index, 0, items.Length - 1);
            int current = index;
            using (new EditorGUILayout.HorizontalScope())
            {
                index = EditorGUILayout.Popup(index, items.Select((item, i) =>
                {
                    string name = caption(item);
                    if (string.IsNullOrWhiteSpace(name)) return label + " " + (i + 1);
                    name = name.Replace('\n', ' ').Replace('/', '·');
                    return (i + 1) + " · " + (name.Length > 34 ? name.Substring(0, 34) + "…" : name);
                }).ToArray(), GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
                if (index != current)
                {
                    Repaint();
                    GUIUtility.ExitGUI();
                }
                int direction = 0;
                using (new EditorGUI.DisabledScope(index <= 0))
                    if (GUILayout.Button(new GUIContent("↑", "위로 이동"), EditorStyles.miniButton, GUILayout.Width(24))) direction = -1;
                using (new EditorGUI.DisabledScope(index >= items.Length - 1))
                    if (GUILayout.Button(new GUIContent("↓", "아래로 이동"), EditorStyles.miniButton, GUILayout.Width(24))) direction = 1;
                if (direction != 0)
                {
                    int destination = index + direction;
                    T[] reordered = items.ToArray();
                    (reordered[index], reordered[destination]) = (reordered[destination], reordered[index]);
                    assign(reordered);
                    index = destination;
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button(new GUIContent("−", label + " 제거"), EditorStyles.miniButton, GUILayout.Width(24)))
                {
                    int remove = index;
                    assign(items.Where((_, i) => i != remove).ToArray());
                    index = Mathf.Max(0, remove - 1);
                    GUIUtility.ExitGUI();
                    return null;
                }
            }
            return items[index];
        }
    }
}
