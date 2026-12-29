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
        private void ShowPartMenu(CaseObject item, InspectionPart part)
        {
            var menu = new GenericMenu();
            menu.AddDisabledItem(new GUIContent(MenuText(BranchPlan.Text(part.labelKey, part.label))));
            var actions = BranchPlan.PartActions(item, part).ToArray();
            if (actions.Length == 0)
                menu.AddDisabledItem(new GUIContent("먼저 이 자료의 획득 경로를 연결하세요."));
            foreach (var group in actions.GroupBy(a => CallCaption(a.command, a.command.argumentIds)))
            {
                int number = 0;
                foreach (var action in group)
                {
                    bool attach = action.grant != null && BranchPlan.Template(action.command)?.Code != "examine" &&
                        string.IsNullOrEmpty(action.command.toolPartId);
                    string verb = attach ? "기존 명령에 부위 지정" : action.response != null ? "응답으로 이동" :
                        action.grant != null ? "부위 응답 추가" : "행동 생성";
                    string path = verb + "/" + MenuText(group.Key);
                    if (group.Count() > 1)
                    {
                        var sources = action.sources.Select(n => string.IsNullOrEmpty(n.phase) ? NodeCaption(n) : n.phase + " · " + NodeCaption(n));
                        path += "/" + (++number) + "  " + MenuText(action.response?.DisplayName ?? string.Join(" + ", sources));
                    }
                    menu.AddItem(new GUIContent(path), false, () => Guard(() => OpenPartAction(action, attach)));
                }
            }
            menu.ShowAsContext();
        }

        private void OpenPartAction(CasePartAction action, bool attach)
        {
            if (attach)
            {
                Change("Bind command to inspection part", () => action.command.toolPartId = action.partId);
                JumpToNode(action.grant);
                return;
            }
            if (action.response != null) { JumpToNode(action.response); return; }
            var origins = action.grant == null ? action.sources : new[] { action.grant };
            string[] scopes = origins.Select(GraphScope).Distinct().ToArray();
            string scope = scopes.Length == 1 ? scopes[0] : "";
            if (action.state != null && GraphScope(action.state) != scope && action.grant == null) scope = "";
            CaseNode anchor = origins.Select(n => scope.Length == 0 && GraphOwners.TryGetValue(n.id, out string id) ? Node(id) : n)
                .OrderByDescending(n => NextColumn(n, scope).x).First();
            var at = NextColumn(anchor, scope);
            CaseNode response = null;
            Change("Create inspection branch", () => response = BranchPlan.AddCommandBranch(action.command, action.sources, scope,
                at.x, at.y, NodesInScope(scope).Concat(ExitsInScope(scope).Select(exit => exit.Layout)), action));
            JumpToNode(response);
        }

        private void OpenSoundCondition(CaseObject room, FieldSoundCue cue)
        {
            CaseNode node = BranchPlan.SoundCondition(cue);
            if (node == null)
            {
                if (InsideConversation) LeaveConversation(false);
                var at = FreePosition(GraphPoint(canvasSize * 0.45f), CaseNodeKind.Condition, "");
                Change("Create field sound condition", () =>
                    node = BranchPlan.AddSoundCondition(room, cue, NewId("sound"), at.x, at.y));
            }
            JumpToNode(node);
        }

        private string SoundActionLabel(FieldSoundCue cue) =>
            BranchPlan.SoundCondition(cue) == null ? "채록 조건 노드 생성" : "채록 조건 노드로 이동";

        private void ShowSoundMenu(CaseObject item, FieldSoundCue cue)
        {
            var menu = new GenericMenu();
            if (cue.segment.kind == RecordingPart.Silence) menu.AddDisabledItem(new GUIContent("무음은 채록할 수 없습니다."));
            else menu.AddItem(new GUIContent(SoundActionLabel(cue)), false, () => Guard(() => OpenSoundCondition(item, cue)));
            menu.ShowAsContext();
        }
    }
}
