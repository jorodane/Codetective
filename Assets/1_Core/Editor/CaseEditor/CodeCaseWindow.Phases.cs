using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Gameplay;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    public sealed partial class CodeCaseWindow
    {
        private readonly HashSet<string> foldedPhases = new HashSet<string>(StringComparer.Ordinal);
        private CodeCasePhaseView phaseView;
        private CodeCasePhaseView PhaseView => InsideConversation || IsStandaloneGraph || foldedPhases.Count == 0 ? null :
            phaseView ??= new CodeCasePhaseView(document, foldedPhases, GraphOwners);
        private bool IsFolded(CaseNode node) => !IsStandaloneGraph && !InsideConversation &&
            !string.IsNullOrEmpty(node?.phase) && foldedPhases.Contains(node.phase);

        private void RevealPhase(CaseNode node)
        {
            if (IsFolded(node)) { foldedPhases.Remove(node.phase); phaseView = null; }
        }

        private void SetFoldedPhases(IEnumerable<string> names)
        {
            string[] next = names.ToArray();
            ClearSelection();
            connecting = dragging = "";
            pressedWire = null;
            selecting = draggedWire = false;
            foldedPhases.Clear();
            foldedPhases.UnionWith(next);
            phaseView = null;
            focusEntry = false;
            frameGraph = true;
            Repaint();
        }

        private void FocusPhase(CaseNode[] members)
        {
            if (members.Length == 0) return;
            ClearSelection();
            FocusNode(members.OrderBy(n => n.x).ThenBy(n => n.y).First());
            focusEntry = frameGraph = false;
            FitNodes(members);
            Repaint();
        }

        private void DrawPhaseToggle(Rect button)
        {
            if (!GUI.Button(button, new GUIContent("국면 접기", "체크된 국면은 요약 카드로 표시합니다."), EditorStyles.toolbarDropDown)) return;
            var menu = new GenericMenu();
            var groups = OuterNodes().Where(n => !string.IsNullOrEmpty(n.phase))
                .GroupBy(n => n.phase).OrderBy(g => g.Key, StringComparer.Ordinal).ToArray();
            menu.AddItem(new GUIContent("모두 펼치기"), false, () => SetFoldedPhases(Array.Empty<string>()));
            if (groups.Length == 0) menu.AddDisabledItem(new GUIContent("노드를 선택하고 국면을 지정하세요."));
            else
            {
                menu.AddItem(new GUIContent("모두 접기"), false, () => SetFoldedPhases(groups.Select(g => g.Key)));
                string phase = Node(selectedNode)?.phase;
                if (!string.IsNullOrEmpty(phase))
                    menu.AddItem(new GUIContent("선택 국면만 펼치기"), false, () =>
                        SetFoldedPhases(groups.Where(g => g.Key != phase).Select(g => g.Key)));
                menu.AddSeparator("");
                foreach (var group in groups)
                {
                    string name = group.Key;
                    bool folded = foldedPhases.Contains(name);
                    menu.AddItem(new GUIContent(MenuText(name) + "  (" + group.Count() + ")"), folded, () =>
                        SetFoldedPhases(folded ? foldedPhases.Where(p => p != name) : foldedPhases.Append(name)));
                }
            }
            menu.DropDown(button);
        }

        private bool HandlePhaseInput(Event input, Rect bounds)
        {
            if (PhaseView == null || !bounds.Contains(input.mousePosition) ||
                input.type != EventType.MouseDown && input.type != EventType.ContextClick) return false;
            var card = PhaseView.cards.FirstOrDefault(c => NodeRect(c.layout).Contains(input.mousePosition));
            if (card == null) return false;
            if (input.button == 0 && !input.alt && string.IsNullOrEmpty(connecting)) FocusPhase(card.members);
            return true;
        }

        private void DrawPhaseWires()
        {
            if (PhaseView == null) return;
            foreach (var group in PhaseView.wires)
            {
                var start = Output(NodeRect(group.Key.From)).center;
                var end = Input(NodeRect(group.Key.To)).center;
                float bend = end.x <= start.x ? -95 * zoom : 0;
                Wire(start, end, new Color(0.52f, 0.77f, 0.89f, 0.68f), bend);
                if (group.Value > 1 && zoom > 0.35f)
                    GUI.Label(new Rect((start.x + end.x) / 2 - 14, (start.y + end.y) / 2 + bend * 0.75f - 19, 56, 18),
                        "×" + group.Value, nodeSubtitle);
            }
        }

        private void DrawPhaseCards(Rect bounds)
        {
            if (PhaseView == null) return;
            foreach (var card in PhaseView.cards)
            {
                Rect rect = NodeRect(card.layout);
                if (!bounds.Overlaps(rect)) continue;
                EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
                bool hover = rect.Contains(Event.current.mousePosition);
                EditorGUI.DrawRect(rect, hover ? new Color(0.21f, 0.34f, 0.41f) : new Color(0.15f, 0.25f, 0.31f));
                DrawBorder(rect, new Color(0.49f, 0.77f, 0.88f));
                Rect Row(int y) => new Rect(rect.x + 12 * zoom, rect.y + y * zoom, rect.width - 24 * zoom, 23 * zoom);
                GUI.Label(Row(10), new GUIContent("▶  " + card.layout.phase, "클릭해서 국면 펼치기"), nodeHeading);
                GUI.Label(Row(39), $"노드 {card.members.Length}개    답안 {card.reports}개", nodeSubtitle);
                GUI.Label(Row(65), $"들어오는 선 {card.incoming}    나가는 선 {card.outgoing}", nodeSubtitle);
            }
        }
    }
}
