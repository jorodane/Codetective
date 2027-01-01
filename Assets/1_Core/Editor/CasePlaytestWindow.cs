using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    // This editor lives outside the case editor asmdef because only the running
    // scene (Assembly-CSharp) knows when the player has paused or returned to title.
    internal sealed class CasePlaytestWindow : EditorWindow
    {
        [Serializable] private sealed class Segment
        {
            public string campaignId, caseId, pageId;
            public float seconds;
            public int commands, failures, rejections, insufficientSlots, interest, clarity;
            public int hypothesis, approach;
            public bool accepted;
        }

        // The observer fills these in after asking the player. A successful
        // submission alone cannot tell us whether they changed their mind.
        private static readonly string[] Hypotheses = { "미확인", "처음 가설을 세움", "기존 가설을 유지함", "기존 가설을 바꿈", "가설 없이 진행함" };
        private static readonly string[] Approaches = { "미확인", "근거를 떠올리고 시도함", "목록을 보고 연결을 떠올림", "가능한 조합을 차례로 시도함", "진행자의 도움을 받음" };

        [SerializeField] private List<Segment> rows = new List<Segment>();
        [SerializeField] private bool recording;
        private KernelRuntime current;
        private Segment active;
        private Vector2 scroll;
        [SerializeField] private KernelScenarioDefinition scenario;
        private string audit;
        private MessageType auditType;

        [MenuItem("Tools/Codetective/Playtest")]
        private static void Open() => GetWindow<CasePlaytestWindow>("플레이테스트");

        private void OnEnable()
        {
            KernelGameController.PlaytestFrame += Sample;
            if (scenario == null)
            {
                var controller = FindFirstObjectByType<KernelGameController>();
                scenario = controller != null ? controller.CurrentScenario :
                    AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/TrialScenario.asset");
            }
        }
        private void OnDisable()
        {
            KernelGameController.PlaytestFrame -= Sample;
            Detach();
        }

        private void Detach()
        {
            if (current == null) return;
            current.TerminalCommandEvaluated -= Command;
            current.ReportEvaluated -= Submission;
            current = null;
            active = null;
        }

        private void Sample(KernelRuntime runtime, float delta)
        {
            if (!recording || runtime == null) return;
            if (runtime != current)
            {
                Detach();
                current = runtime;
                current.TerminalCommandEvaluated += Command;
                current.ReportEvaluated += Submission;
            }
            var phase = runtime.CurrentInvestigation();
            if (string.IsNullOrEmpty(phase.Case)) { active = null; return; }
            if (active == null || active.accepted || active.caseId != phase.Case || active.pageId != phase.Page)
                active = GetSegment(phase.Case, phase.Page);
            active.seconds += delta;
        }

        private Segment GetSegment(string id, string page)
        {
            // Two campaigns can use the same case and page IDs.
            string campaign = current?.CampaignId ?? "";
            var row = rows.LastOrDefault(r => (r.campaignId ?? "") == campaign && r.caseId == id && r.pageId == page && !r.accepted);
            if (row != null) return row;
            row = new Segment { campaignId = campaign, caseId = id, pageId = page };
            rows.Add(row);
            return row;
        }

        private void Command(bool ok)
        {
            if (!recording || active == null || active.accepted) return;
            active.commands++;
            if (!ok) active.failures++;
        }

        private void Submission(string id, string page, int insufficient)
        {
            if (!recording) return;
            Segment row = GetSegment(id, page);
            if (insufficient == 0) row.accepted = true;
            else { row.rejections++; row.insufficientSlots += insufficient; }
        }

        private void OnInspectorUpdate()
        {
            if (!EditorApplication.isPlaying) Detach();
            if (recording) Repaint();
        }

        private void OnGUI()
        {
            if (!EditorApplication.isPlaying)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var selected = (KernelScenarioDefinition)EditorGUILayout.ObjectField(scenario, typeof(KernelScenarioDefinition), false);
                    if (selected != scenario) { scenario = selected; audit = null; }
                    using (new EditorGUI.DisabledScope(scenario == null))
                        if (GUILayout.Button("캠페인 검증", GUILayout.Width(112))) Audit();
                }
                if (!string.IsNullOrEmpty(audit)) EditorGUILayout.HelpBox(audit, auditType);
            }
            EditorGUILayout.HelpBox("Play 모드에서 측정을 켜세요. 게임에 포커스가 있는 조사 시간만 셉니다. 동시 진행 시간과 명령은 본편에, 제출은 각 양식에 기록됩니다. 입력 내용과 답안은 수집하지 않습니다.", MessageType.Info);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(recording ? "측정 중지" : "측정 시작"))
                {
                    recording = !recording;
                    if (!recording) Detach();
                }
                using (new EditorGUI.DisabledScope(rows.Count == 0))
                {
                    if (GUILayout.Button("CSV 저장")) Export();
                    if (GUILayout.Button("기록 초기화") && EditorUtility.DisplayDialog("플레이테스트", "이 창의 기록을 지울까요?", "지우기", "취소"))
                    { rows.Clear(); active = null; }
                }
            }
            EditorGUILayout.LabelField($"조사 {TimeSpan.FromSeconds(rows.Sum(r => r.seconds)):hh\\:mm\\:ss}  /  승인 {rows.Count(r => r.accepted)}  /  반려 {rows.Sum(r => r.rejections)}");
            EditorGUILayout.LabelField("평가 1~5점 · 0은 미평가 · 가설과 풀이 방식은 플레이어에게 듣고 선택", EditorStyles.wordWrappedMiniLabel);
            using (var area = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = area.scrollPosition;
                foreach (Segment row in rows)
                {
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        string prefix = string.IsNullOrEmpty(row.campaignId) ? "" : row.campaignId + "  /  ";
                        EditorGUILayout.LabelField($"{prefix}{row.caseId}  /  {row.pageId}   {(row.accepted ? "승인" : "진행 중")}   {row.seconds:0}초", EditorStyles.boldLabel);
                        EditorGUILayout.LabelField($"명령 {row.commands}   오류 {row.failures}   반려 {row.rejections}   부족한 칸 누계 {row.insufficientSlots}");
                        row.interest = EditorGUILayout.IntSlider("계속 조사하고 싶었나", row.interest, 0, 5);
                        row.clarity = EditorGUILayout.IntSlider("결론에 납득이 갔나", row.clarity, 0, 5);
                        row.hypothesis = EditorGUILayout.Popup("가설의 변화", row.hypothesis, Hypotheses);
                        row.approach = EditorGUILayout.Popup("풀이 방식", row.approach, Approaches);
                    }
                }
            }
        }

        private void Audit()
        {
            try
            {
                // Install together first to catch missing shared originals, delivery hooks and duplicate IDs.
                var catalog = scenario.CreateRuntime();
                CodeCaseDocument[] documents = scenario.ReadCaseDocuments();
                var warnings = new List<string>();
                int pages = 0, slots = 0;
                foreach (CodeCaseDocument document in documents)
                {
                    var graph = new CodeCaseCompiler(document);
                    var plan = new CodeCaseBranchPlan(document, catalog);
                    var checkpoints = CodeCaseReportGraph.OrderedNodes(document);
                    pages += checkpoints.Length;
                    slots += checkpoints.Sum(n => n.reportPage.questions.Sum(q => q.slots.Length));
                    warnings.AddRange(graph.Warnings().Concat(plan.ReportWarnings())
                        .Concat(document.nodes.Where(n => !plan.IsReachable(n)).Select(n => "도달 경로 없음 · " + n.DisplayName))
                        .Select(message => document.title + " / " + message));
                }
                audit = $"저장된 그래프 {documents.Length}개 · 보고서 {pages}쪽 · 제출칸 {slots}개 · 경고 {warnings.Count}건";
                if (warnings.Count != 0) audit += "\n" + string.Join("\n", warnings.Take(5));
                auditType = warnings.Count == 0 ? MessageType.Info : MessageType.Warning;
            }
            catch (Exception ex) { audit = ex.Message; auditType = MessageType.Error; }
        }

        private void Export()
        {
            string path = EditorUtility.SaveFilePanel("플레이테스트 저장", "", "case-playtest", "csv");
            if (string.IsNullOrEmpty(path)) return;
            var lines = new List<string> { "case,page,seconds,commands,errors,rejections,insufficient_slots,accepted,interest,clarity,hypothesis,approach,campaign" };
            foreach (Segment r in rows)
                lines.Add(FormattableString.Invariant($"{r.caseId},{r.pageId},{r.seconds:F1},{r.commands},{r.failures},{r.rejections},{r.insufficientSlots},{r.accepted},{r.interest},{r.clarity},{Hypotheses[r.hypothesis]},{Approaches[r.approach]},{r.campaignId}"));
            File.WriteAllLines(path, lines);
        }
    }
}
