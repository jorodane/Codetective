using System;
using System.Linq;
using Codetective.Gameplay;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    public sealed partial class CodeCaseWindow
    {
        private bool showUsages;
        private CodeCaseBranchPlan usagePlan, checkedPlan;
        private string usageId, checkedSelection;
        private CaseObjectUsage[] usages;
        private CaseRouteCheck routeCheck;
        private static readonly string[] UsageNames = { "획득 경로", "사용처", "보고서 제출칸", "참조하는 자료" };

        private void JumpToNode(CaseNode node)
        {
            SelectNode(node);
            frameGraph = focusEntry = false;
            zoom = Mathf.Max(zoom, 0.75f);
            pan += canvasSize * 0.5f - NodeRect(node).center;
            graphClipboardFocus = true;
            Repaint();
        }

        private void DrawUsages(CaseObject item)
        {
            showUsages = EditorGUILayout.Foldout(showUsages, "획득 경로와 사용처", true);
            if (!showUsages) return;
            if (usagePlan != BranchPlan || usageId != item.id)
            {
                try { usages = BranchPlan.ObjectUsages(item.id).OrderBy(u => u.kind).ToArray(); }
                catch (Codetective.Operations.CommandException error)
                {
                    EditorGUILayout.HelpBox("사용처를 확인할 수 없습니다. " + error.Message, MessageType.Warning);
                    return;
                }
                usageId = item.id;
                usagePlan = BranchPlan;
            }
            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            if (usages.Length == 0) EditorGUILayout.LabelField("연결된 자료나 노드가 없습니다.", EditorStyles.wordWrappedMiniLabel);
            DrawRouteCheck(item);
            foreach (var group in usages.GroupBy(u => u.kind))
            {
                EditorGUILayout.LabelField(UsageNames[(int)group.Key] + "  " + group.Count(), EditorStyles.miniBoldLabel);
                foreach (var use in group)
                {
                    var node = use.nodeId == null ? null : Node(use.nodeId);
                    string text = (use.reachable ? "" : "[경로 미확인] ") + use.detail;
                    if (node != null)
                    {
                        string context = GraphOwners.TryGetValue(node.id, out string owner) ? Node(owner)?.DisplayName : node.phase;
                        string prefix = string.IsNullOrEmpty(context) ? "" : context + " · ";
                        if (GUILayout.Button(prefix + NodeCaption(node) + "  /  " + text, WrappedButton))
                        { JumpToNode(node); GUIUtility.ExitGUI(); }
                    }
                    else if (use.objectId != null && document.objects.Find(o => o?.id == use.objectId) is CaseObject other)
                    {
                        if (GUILayout.Button(text, WrappedButton))
                        { SelectObject(other); PingReference(other.id); GUIUtility.ExitGUI(); }
                    }
                    else EditorGUILayout.LabelField(text, EditorStyles.wordWrappedLabel);
                }
            }
        }

        private void DrawRouteCheck(CaseObject item = null)
        {
            if (!UsesActionFlow || IsStandaloneGraph || !document.HasReport) return;
            var actions = item == null ? selectedNodes.Select(Node).Where(BranchPlan.CanExcludeAction).ToArray() :
                usages.Where(u => u.kind == CaseUsageKind.Use && u.nodeId != null).Select(u => Node(u.nodeId))
                    .Where(node => node?.kind == CaseNodeKind.Command).Distinct().ToArray();
            if (actions.Length == 0) return;
            string selection = (item?.id ?? "") + "\n" + string.Join("\n", actions.Select(c => c.id));
            string label = item == null ? "선택한 조사 노드" : "이 자료를 쓰는 명령";
            if (GUILayout.Button(label + " " + actions.Length + "개 제외하고 보고서 검사", WrappedButton))
                Guard(() =>
                {
                    routeCheck = BranchPlan.CheckWithoutActions(actions.Select(c => c.id));
                    checkedPlan = BranchPlan;
                    checkedSelection = selection;
                });
            if (checkedPlan != BranchPlan || checkedSelection != selection || routeCheck == null) return;
            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            EditorGUILayout.LabelField("그래프 기준 예상 경로입니다. 실시간 조건, 소요 시간과 용량은 검사하지 않습니다.", EditorStyles.wordWrappedMiniLabel);
            if (routeCheck.truncated)
                EditorGUILayout.HelpBox("선택지별 처음 256개 대화 경로만 검사했습니다. 다른 경로가 남아 있을 수 있습니다.", MessageType.Warning);
            bool previousBlocked = false;
            foreach (var page in routeCheck.pages)
            {
                string result = page.after ? "제출 가능" : !page.before ? "기존 경로도 막힘" :
                    previousBlocked ? "앞 답안에서 중단" : "제외 후 막힘";
                string pageLabel = "[" + result + "]  " + page.title;
                if (page.nodeId != null && Node(page.nodeId) is CaseNode checkpoint)
                {
                    if (GUILayout.Button(pageLabel, WrappedButton))
                    { JumpToNode(checkpoint); GUIUtility.ExitGUI(); }
                }
                else EditorGUILayout.LabelField(pageLabel, EditorStyles.wordWrappedLabel);
                if (!previousBlocked)
                    foreach (string blocker in page.blockers) EditorGUILayout.LabelField(blocker, EditorStyles.wordWrappedMiniLabel);
                previousBlocked = !page.after;
            }
        }
    }
}
