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
        private bool graphClipboardFocus = true;

        private bool CanCopyGraph => document != null && selectedNodes.Any(id => Node(id) != null);

        private void CopySelectedGraph()
        {
            if (!CanCopyGraph) return;
            Guard(() =>
            {
                // Real system clipboard text, not a reference to a cached
                // Unity object. This also works between documents and sessions.
                GUIUtility.systemCopyBuffer = CodeCaseGraphClipboard.Copy(document, selectedNodes);
                SetStatus("노드 " + selectedNodes.Count + "개와 내부 연결을 JSON으로 복사했습니다.");
            });
        }

        private void PasteGraph(Vector2 at)
        {
            Guard(() =>
            {
                CaseGraphPaste paste = CodeCaseGraphClipboard.PreparePaste(document, GUIUtility.systemCopyBuffer, at.x, at.y,
                    BranchPlan.Objects.Select(item => item.id), InsideConversation ? openConversationId : null);
                if (IsStandaloneGraph && (!InsideConversation || paste.Objects.Length > 0 ||
                    paste.Nodes.Any(node => node.kind != CaseNodeKind.Dialogue || node.consultationNode != IsConsultationAsset)) ||
                    !IsStandaloneGraph && paste.Nodes.Any(node => node.consultationNode))
                {
                    SetStatus("현재 그래프와 같은 종류의 대사 노드를 붙여넣으세요.", MessageType.Warning);
                    return;
                }
                if (paste.Nodes.Length == 0)
                {
                    SetStatus("붙여넣을 새 노드가 없습니다. 시작 메일과 동일한 명령은 케이스에 하나만 둘 수 있습니다.", MessageType.Warning);
                    return;
                }
                Change("Paste case graph", () =>
                {
                    paste.Apply(document);
                    ClearSelection();
                    connecting = dragging = "";
                    selecting = collapseOnClick = draggedWire = false;
                    graphOwners = null;
                    CaseNode[] visible = paste.Nodes.Where(node => VisibleEndpoint(node) == node).ToArray();
                    foreach (CaseNode node in visible) RevealPhase(node);
                    selectedNodes.AddRange(visible.Select(node => node.id));
                    if (visible.Length > 0) FocusNode(visible.Last());
                });
                graphClipboardFocus = true;
                if (Event.current != null)
                {
                    GUI.FocusControl(null);
                    GUIUtility.keyboardControl = 0;
                    EditorGUIUtility.editingTextField = false;
                }

                var viewport = new Rect(Vector2.zero, canvasSize);
                CaseNode[] visiblePasted = paste.Nodes.Where(node => VisibleEndpoint(node) == node).ToArray();
                if (canvasSize.x > 0 && canvasSize.y > 0 && visiblePasted.Length > 0 && !visiblePasted.Any(node => viewport.Overlaps(NodeRect(node))))
                    pan += canvasSize * 0.5f - NodeRect(visiblePasted[0]).center;

                var details = new List<string>
                {
                    "노드 " + paste.Nodes.Length + "개 · 연결 " + paste.Links.Length + "개 붙여넣기"
                };
                if (paste.Objects.Length > 0) details.Add("자료 " + paste.Objects.Length + "개 복사");
                if (paste.ReusedEntryMail) details.Add("기존 시작 메일 유지");
                if (paste.ReusedCommands > 0) details.Add("기존 명령 " + paste.ReusedCommands + "개 재사용 (기존 해금 조건 유지)");
                if (paste.SkippedPrerequisiteLinks > 0) details.Add("명령으로 향하는 새 조건 연결 " + paste.SkippedPrerequisiteLinks + "개 제외");
                if (paste.MissingObjectIds.Length > 0)
                    details.Add("연결할 자료 " + paste.MissingObjectIds.Length + "개 없음: " +
                        string.Join(", ", paste.MissingObjectIds.Take(3)) + (paste.MissingObjectIds.Length > 3 ? " 외" : ""));
                SetStatus(string.Join(" · ", details), paste.MissingObjectIds.Length > 0 || paste.SkippedPrerequisiteLinks > 0
                    ? MessageType.Warning : MessageType.Info);
            });
        }

        private void HandleGraphClipboard(Event input, Rect canvas)
        {
            // Run after the graph card, inspector and browser text controls.
            // Copy/paste while typing continues to mean text (including blocks),
            // and never duplicates the selected graph node.
            if (!graphClipboardFocus || EditorGUIUtility.editingTextField || InlineFieldFocused ||
                GUIUtility.hotControl != 0 || !string.IsNullOrEmpty(resizeNodeId)) return;
            string command = null;
            if (input.type == EventType.ValidateCommand || input.type == EventType.ExecuteCommand)
                command = input.commandName;
            else if (input.type == EventType.KeyDown && (input.control || input.command) && !input.alt && !input.shift)
            {
                switch (input.keyCode)
                {
                    case KeyCode.C: command = "Copy"; break;
                    case KeyCode.V: command = "Paste"; break;
                    case KeyCode.A: command = "SelectAll"; break;
                }
            }
            if (command != "Copy" && command != "Paste" && command != "SelectAll") return;
            if (input.type == EventType.ValidateCommand)
            {
                if (command == "Copy" && !CanCopyGraph ||
                    command == "Paste" && !CodeCaseGraphClipboard.IsGraphText(GUIUtility.systemCopyBuffer) ||
                    command == "SelectAll" && document.nodes.Count == 0) return;
                input.Use();
                return;
            }
            if (command == "Copy") CopySelectedGraph();
            else if (command == "Paste")
                PasteGraph(GraphPoint(canvas.Contains(input.mousePosition) ? input.mousePosition - canvas.position : canvas.size * 0.5f));
            else
            {
                ClearSelection();
                selectedNodes.AddRange(GraphNodes().Where(node => !InsideConversation || node.id != openConversationId).Select(node => node.id));
                selectedNode = selectedNodes.LastOrDefault() ?? "";
                Repaint();
            }
            input.Use();
        }

        private void AddGraphClipboardItems(GenericMenu menu, Vector2 at)
        {
            if (menu.GetItemCount() > 0) menu.AddSeparator("");
            CodeCaseDocument target = document;
            if (CanCopyGraph)
                menu.AddItem(new GUIContent("복사 (JSON)"), false, () => { if (document == target) CopySelectedGraph(); });
            else menu.AddDisabledItem(new GUIContent("복사 (JSON)"));
            if (CodeCaseGraphClipboard.IsGraphText(GUIUtility.systemCopyBuffer))
                menu.AddItem(new GUIContent("붙여넣기"), false, () => { if (document == target) PasteGraph(at); });
            else menu.AddDisabledItem(new GUIContent("붙여넣기"));
        }
    }
}
