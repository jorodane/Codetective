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
        private static readonly Color CanvasColor = new Color(0.105f, 0.14f, 0.17f);
        private static readonly Color NodeColor = new Color(0.17f, 0.21f, 0.25f);
        private const float MinimumZoom = 0.10f;
        [SerializeField] private Vector2 pan = new Vector2(36, 36);
        [SerializeField] private float zoom = 1;
        private Vector2 canvasSize;
        private string connecting = "", dragging = "";
        private bool panning, frameGraph, focusEntry, selecting, extendSelection, moved, collapseOnClick, draggedWire;
        private CaseLink pressedWire;
        private bool rightPanArmed, rightPanMoved, ignoreRightContext;
        private Vector2 rightPanStart;
        private Vector2 selectionStart;
        private Rect selectionBox;
        private GUIStyle nodeHeading, nodeSubtitle, nodeBranchCount;

        private void DrawCanvas(Rect area)
        {
            canvasSize = area.size;
            parentExits = ExitsInScope(InsideConversation ? openConversationId : "");
            if (frameGraph) FrameGraph();
            if (focusEntry && document.EntryMail is CaseNode mail)
            {
                focusEntry = false;
                zoom = 0.82f;
                pan = new Vector2(30, Mathf.Max(18, (canvasSize.y - GraphNodeSize(mail).y * zoom) * 0.5f)) - new Vector2(mail.x, mail.y) * zoom;
            }
            GUI.BeginGroup(area);
            Rect local = new Rect(Vector2.zero, area.size);
            EditorGUI.DrawRect(local, CanvasColor);
            Event input = Event.current;
            int control = GUIUtility.GetControlID(FocusType.Passive);
            if (input.type == EventType.DragUpdated || input.type == EventType.DragPerform || input.type == EventType.DragExited)
                cardDropNodeId = "";
            PrepareNodeStyles();
            PrepareCardStyles();
            bool cardInput = HandleRightPan(input, local, control) || HandlePhaseInput(input, local) || HandleParentExitInput(input, local) || HandleCardInput(input, local, control);
            if (!cardInput && (input.type == EventType.DragUpdated || input.type == EventType.DragPerform))
                cardInput = HandleCardDrop(input, local, control) || HandleGraphReferenceDrop(input, local, control);
            if (input.type == EventType.Repaint)
            {
                DrawGrid(local);
                DrawWires(input.mousePosition);
                foreach (CaseNode node in GraphNodes().Where(node => local.Overlaps(NodeRect(node)))) DrawNode(node);
                DrawPhaseCards(local);
                DrawParentExits(local);
                if (string.IsNullOrEmpty(cardDropNodeId) && DragAndDrop.activeControlID == control && local.Contains(input.mousePosition) &&
                    Hit(input.mousePosition, rect => rect, CanOutputInformation) is CaseNode producer)
                    DrawBorder(NodeRect(producer), new Color(0.58f, 0.84f, 0.65f));
                if (selecting)
                {
                    EditorGUI.DrawRect(selectionBox, new Color(0.29f, 0.63f, 0.79f, 0.16f));
                    DrawBorder(selectionBox, new Color(0.43f, 0.72f, 0.85f));
                }
                if (!GraphNodes().Any() && !(PhaseView?.cards.Count > 0))
                    GUI.Label(new Rect(24, 25, local.width - 48, 24), "우클릭으로 시작 노드를 추가하세요.", EditorStyles.label);
            }
            DrawInlineEditor();
            if (input.type == EventType.Repaint) DrawCardDropBorder(control);
            if (cardInput)
            {
                if (input.type == EventType.MouseDown || input.type == EventType.ContextClick) input.Use();
            }
            else HandleCanvas(input, local, control);
            GUI.EndGroup();
        }

        private bool HandleGraphReferenceDrop(Event input, Rect bounds, int control)
        {
            if (!bounds.Contains(input.mousePosition) || input.type != EventType.DragUpdated && input.type != EventType.DragPerform) return false;
            Datum item = DraggedReference();
            if (item == null) return false;
            CaseNode hit = Hit(input.mousePosition, rect => rect, _ => true);
            bool existing = hit?.kind == CaseNodeKind.Information && hit.informationId == item.id;
            bool accepted = !IsStandaloneGraph && (hit == null || existing || CanOutputInformation(hit));
            bool perform = input.type == EventType.DragPerform;
            DragAndDrop.visualMode = accepted ? DragAndDropVisualMode.Link : DragAndDropVisualMode.Rejected;
            DragAndDrop.activeControlID = accepted && !perform ? control : 0;
            Vector2 at = GraphPoint(input.mousePosition);
            if (accepted && perform)
            {
                DragAndDrop.AcceptDrag();
                AssignReference(value =>
                {
                    connecting = "";
                    if (existing) SelectNode(hit);
                    else LinkInformation(hit, value, hit == null ? at : NextColumn(hit));
                }, item);
            }
            input.Use();
            Repaint();
            return true;
        }

        private void PrepareNodeStyles()
        {
            if (nodeHeading == null || nodeSubtitle == null || nodeBranchCount == null)
            {
                nodeHeading = new GUIStyle(EditorStyles.boldLabel) { clipping = TextClipping.Clip };
                nodeSubtitle = new GUIStyle(EditorStyles.miniLabel) { clipping = TextClipping.Clip };
                nodeBranchCount = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip };
                nodeHeading.normal.textColor = new Color(0.88f, 0.93f, 0.94f);
                nodeSubtitle.normal.textColor = new Color(0.67f, 0.75f, 0.78f);
            }
            nodeHeading.fontSize = Mathf.Max(8, Mathf.RoundToInt(15 * zoom));
            nodeSubtitle.fontSize = Mathf.Max(7, Mathf.RoundToInt(11 * zoom));
            nodeBranchCount.fontSize = Mathf.Max(8, Mathf.RoundToInt(11 * zoom));
        }

        private void DrawGrid(Rect area)
        {
            const float spacing = 32;
            Color grid = new Color(0.26f, 0.34f, 0.40f, 0.28f);
            float step = spacing * zoom;
            for (float x = Mathf.Repeat(pan.x, step); x < area.width; x += step)
                EditorGUI.DrawRect(new Rect(x, 0, 1, area.height), grid);
            for (float y = Mathf.Repeat(pan.y, step); y < area.height; y += step)
                EditorGUI.DrawRect(new Rect(0, y, area.width, 1), grid);
        }

        private void DrawWires(Vector2 pointer)
        {
            Handles.BeginGUI();
            DrawPhaseWires();
            foreach (var (wire, source, target, bend) in VisibleWires())
            {
                Color color = string.IsNullOrEmpty(wire.answerKey) ? Tint(source.kind) : new Color(0.86f, 0.66f, 0.34f);
                if (!selectedNodes.Contains(source.id) && !selectedNodes.Contains(target.id)) color.a = 0.62f;
                if (wire == pressedWire) color = new Color(0.98f, 0.48f, 0.40f);
                Vector2 start = Output(WireNodeRect(source)).center, end = Input(WireNodeRect(target)).center;
                Wire(start, end, color, bend);
                string label = !string.IsNullOrEmpty(wire.answerKey) ? "[" +
                    (IsConsultationAsset ? CodeCaseConsultationGraph.AnswerLabel(source, wire.answerKey) : wire.answerKey) + "]" : "";
                if (wire.from != source.id || wire.to != target.id)
                    label = (wire.from != source.id ? (CodeCaseConversationGraph.ExplicitParent(Node(wire.to)) ? "↗ " : "내부: ") + Node(wire.from)?.DisplayName : "") +
                        (wire.from != source.id && wire.to != target.id ? " → " : "") +
                        (wire.to != target.id ? "내부: " + Node(wire.to)?.DisplayName : "");
                if (!string.IsNullOrEmpty(label) && zoom >= 0.50f)
                    GUI.Label(new Rect((start.x + end.x) * 0.5f - 40, (start.y + end.y) * 0.5f + bend * 0.75f - 19, 200, 18),
                        new GUIContent(label, label), nodeSubtitle);
            }
            CaseNode pending = Node(connecting);
            if (pending != null && VisibleEndpoint(pending) == pending) Wire(Output(NodeRect(pending)).center, pointer, Tint(pending.kind));
            Handles.EndGUI();
        }

        private static Vector2 WireOffset(Vector2 start, Vector2 end) =>
            Vector2.right * Mathf.Max(48, Mathf.Abs(end.x - start.x) * 0.48f);

        private static void Wire(Vector2 start, Vector2 end, Color color, float bend = 0)
        {
            Vector2 offset = WireOffset(start, end);
            Vector2 curve = Vector2.up * bend;
            Handles.DrawBezier(start, end, start + offset + curve, end - offset + curve, color, null, 2.5f);
        }

        private CaseLink HitWire(Vector2 point)
        {
            if (Hit(point, rect => rect, _ => true) != null || parentExits.Any(exit => NodeRect(exit.Layout).Contains(point))) return null;
            CaseLink nearest = null;
            float distance = 7;
            foreach (var (link, source, target, bend) in VisibleWires())
            {
                Vector2 start = Output(WireNodeRect(source)).center;
                Vector2 end = Input(WireNodeRect(target)).center;
                Vector2 offset = WireOffset(start, end);
                Vector2 curve = Vector2.up * bend;
                Vector2 previous = start;
                const int steps = 32;
                for (int i = 1; i <= steps; i++)
                {
                    float t = (float)i / steps, u = 1 - t;
                    Vector2 next = start * (u * u * u) + (start + offset + curve) * (3 * u * u * t) +
                        (end - offset + curve) * (3 * u * t * t) + end * (t * t * t);
                    float segment = HandleUtility.DistancePointLine(point, previous, next);
                    if (segment < distance)
                    {
                        distance = segment;
                        nearest = link;
                    }
                    previous = next;
                }
            }
            return nearest;
        }

        private void DrawNode(CaseNode node)
        {
            Rect rect = NodeRect(node);
            Color accent = Tint(node.kind);
            bool selected = selectedNodes.Contains(node.id) || selecting && selectionBox.Overlaps(rect);
            if (node.kind == CaseNodeKind.Information)
            {
                Handles.BeginGUI();
                Color previous = Handles.color;
                float border = selected ? 2 : 1;
                DrawInformationShape(rect, accent);
                DrawInformationShape(new Rect(rect.x + border, rect.y + border, rect.width - 2 * border, rect.height - 2 * border), NodeColor);
                Handles.color = previous;
                Handles.EndGUI();
            }
            else
            {
                if (selected) EditorGUI.DrawRect(new Rect(rect.x - 2, rect.y - 2, rect.width + 4, rect.height + 4), accent);
                EditorGUI.DrawRect(rect, NodeColor);
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 3), accent);
            }
            if (CodeCaseGraphLayout.HasCard(node.kind) && zoom >= CardDetailZoom)
            {
                DrawContentCard(node, rect, accent);
                if (HasInput(node)) EditorGUI.DrawRect(Input(rect), accent);
                if (HasOutput(node)) EditorGUI.DrawRect(Output(rect), connecting == node.id ? Color.white : accent);
                return;
            }
            Rect heading = new Rect(rect.x + 13 * zoom, rect.y + 9 * zoom, rect.width - 26 * zoom, 25 * zoom);
            var remaining = BranchPlan.UncreatedBranchCount(node);
            if (remaining.HasValue)
            {
                bool hasBranches = !remaining.Value.IsZero;
                string count = remaining.Value.ToString();
                var badgeContent = new GUIContent(hasBranches ? "+" + count : count, "미생성 경로 " + count + "개");
                float badgeWidth = Mathf.Min(heading.width * 0.5f, Mathf.Max(25 * zoom, nodeBranchCount.CalcSize(badgeContent).x + 10 * zoom));
                Rect badge = new Rect(heading.xMax - badgeWidth, heading.y, badgeWidth, 22 * zoom);
                EditorGUI.DrawRect(badge, hasBranches ? new Color(0.24f, 0.32f, 0.29f) : new Color(0.14f, 0.17f, 0.19f));
                nodeBranchCount.normal.textColor = hasBranches ? accent : new Color(0.57f, 0.63f, 0.65f);
                GUI.Label(badge, badgeContent, nodeBranchCount);
                heading.width = Mathf.Max(0, heading.width - badgeWidth - 6 * zoom);
            }
            GUI.Label(heading, NodeCaption(node), nodeHeading);
            GUI.Label(new Rect(rect.x + 13 * zoom, rect.y + 37 * zoom, rect.width - 26 * zoom, 21 * zoom), NodeSubtitle(node), nodeSubtitle);
            if (HasInput(node)) EditorGUI.DrawRect(Input(rect), accent);
            if (HasOutput(node)) EditorGUI.DrawRect(Output(rect), connecting == node.id ? Color.white : accent);
        }

        private static void DrawInformationShape(Rect rect, Color color)
        {
            float bevel = rect.height * 0.18f;
            Handles.color = color;
            Handles.DrawAAConvexPolygon(new Vector3(rect.x + bevel, rect.y), new Vector3(rect.xMax - bevel, rect.y),
                new Vector3(rect.xMax, rect.center.y), new Vector3(rect.xMax - bevel, rect.yMax),
                new Vector3(rect.x + bevel, rect.yMax), new Vector3(rect.x, rect.center.y));
        }

        private string NodeCaption(CaseNode node)
        {
            if (IsConsultationAsset && node.kind == CaseNodeKind.Conversation && IsConsultationPool) return node.consultationKey;
            switch (node.kind)
            {
                case CaseNodeKind.Command when UsesActionFlow: return (node.command.unordered ? "↔ " : "") + CallCaption(node, node.command.argumentIds);
                case CaseNodeKind.Information: return BranchPlan.Label(node.informationId);
                case CaseNodeKind.MailChoice: return BranchPlan.Text(node.titleKey, node.DisplayName);
                case CaseNodeKind.Report: return node.reportOrder + " · " + BranchPlan.Text(node.reportPage?.titleKey, node.DisplayName);
                default: return node.DisplayName;
            }
        }

        private string NodeSubtitle(CaseNode node)
        {
            if (node.kind == CaseNodeKind.Command && node.command != null)
            {
                if (UsesActionFlow) return "명령 실행";
                if (UsesMailGraph)
                    return "권한 해금 · " + GrantCaption(node);
                string signature = node.command.targetId + "." + node.command.code + "()";
                return string.IsNullOrEmpty(node.command.targetId) ? "명령 · 대상 선택" : signature;
            }
            if (node.kind == CaseNodeKind.Mail) return "시작 · " + node.mail.subject;
            if (node.kind == CaseNodeKind.MailChoice) return "메일 버튼";
            if (node.kind == CaseNodeKind.Report)
            {
                CaseReportQuestion[] questions = node.reportPage?.questions ?? Array.Empty<CaseReportQuestion>();
                return "답안 제출 · 질문 " + questions.Length + " · 제출칸 " + questions.Sum(question => question?.slots?.Length ?? 0);
            }
            if (node.kind == CaseNodeKind.Conversation && IsConsultationAsset)
                return string.IsNullOrEmpty(node.consultationPoolId) ? "상담 시작" : "무작위 상담 · " + node.consultationPoolId;
            if (node.kind == CaseNodeKind.Conversation) return "대화 시작 · " +
                (string.IsNullOrEmpty(node.contactId) ? "인물 선택" : BranchPlan.Label(node.contactId));
            if (node.kind == CaseNodeKind.Dialogue) return ObjectReferenceText.PlainText(CodeCaseConversationGraph.PrimaryLine(node)?.text).Split('\n')[0];
            if (node.kind == CaseNodeKind.Information)
            {
                var known = new HashSet<string>(BranchPlan.RevealedBefore(node, node.informationId), StringComparer.Ordinal);
                int count = BranchPlan.SelectedInformationFields(node).Count(field => !known.Contains(field.Code)) + (known.Contains("name") ? 0 : 1);
                return (BranchPlan.Schema(node.informationId)?.NameFor(CommandLocale.Korean) ?? node.informationId) +
                    " · 공개 " + count + " · 기확인 " + BranchPlan.InformationFields(node.informationId).Count(field => known.Contains(field.Code));
            }
            if (node.kind == CaseNodeKind.Response && UsesMailGraph && BranchPlan.Grant(node) is CaseNode grant)
                return CallCaption(grant, UsesActionFlow ? grant.command.argumentIds : node.response.argumentIds);
            return node.kind == CaseNodeKind.Response ? "실행안 · 우선순위 " + node.priority : KindName(node.kind);
        }

        private bool HandleRightPan(Event input, Rect bounds, int control)
        {
            if (input.type == EventType.MouseDown && input.button == 1)
            {
                ignoreRightContext = false;
                if (!bounds.Contains(input.mousePosition)) return false;
                rightPanArmed = true; rightPanMoved = false; ignoreRightContext = false;
                rightPanStart = input.mousePosition;
                GUIUtility.hotControl = control;
                input.Use();
                return true;
            }
            if (input.type == EventType.ContextClick)
            {
                if (rightPanArmed || ignoreRightContext)
                {
                    ignoreRightContext = false;
                    input.Use(); return true;
                }
                return false;
            }
            if (!rightPanArmed) return false;
            if (GUIUtility.hotControl != control)
            {
                rightPanArmed = false;
                return false;
            }
            if (input.type == EventType.MouseDrag && input.button == 1)
            {
                Vector2 distance = input.mousePosition - rightPanStart;
                if (rightPanMoved) pan += input.delta;
                else if (distance.sqrMagnitude >= 16f)
                {
                    rightPanMoved = true;
                    pan += distance;
                }
                input.Use(); Repaint(); return true;
            }
            if (input.type == EventType.MouseUp && input.button == 1)
            {
                rightPanArmed = false; GUIUtility.hotControl = 0;
                ignoreRightContext = true;
                if (rightPanMoved || !bounds.Contains(input.mousePosition))
                {
                    input.Use(); Repaint(); return true;
                }
                // Route a short click through the same context event used by
                // object chips and node menus. A drag never opens a menu.
                input.type = EventType.ContextClick;
                return false;
            }
            if (input.type == EventType.KeyDown && input.keyCode == KeyCode.Escape)
            {
                rightPanArmed = false; GUIUtility.hotControl = 0;
                input.Use(); return true;
            }
            return false;
        }

        private void DisconnectWire(CaseLink wire)
        {
            if (string.IsNullOrEmpty(wire.answerKey)) document.links.Remove(wire);
            else if (Node(wire.from) is CaseNode source)
            {
                TerminalAnswer answer = CodeCaseConversationGraph.Step(source).answers.FirstOrDefault(item =>
                    item.key == wire.answerKey && item.nextStepId == wire.to);
                if (answer != null) { answer.nextStepId = ""; answer.endConversation = false; }
            }
        }

        private void HandleCanvas(Event input, Rect bounds, int control)
        {
            if (input.type == EventType.KeyDown && input.keyCode == KeyCode.Escape && !string.IsNullOrEmpty(connecting) &&
                !EditorGUIUtility.editingTextField)
            {
                connecting = "";
                draggedWire = false;
                if (GUIUtility.hotControl == control) GUIUtility.hotControl = 0;
                input.Use();
                Repaint();
                return;
            }
            if (input.type == EventType.MouseUp)
            {
                if (input.button == 0 && selecting)
                {
                    if (!extendSelection) ClearSelection();
                    if (moved)
                        foreach (CaseNode node in GraphNodes().Where(node => selectionBox.Overlaps(NodeRect(node))))
                            if (!selectedNodes.Contains(node.id)) selectedNodes.Add(node.id);
                    selectedNode = selectedNodes.LastOrDefault() ?? "";
                    if (selectedNodes.Count > 0)
                    {
                        selectedObject = "";
                        inspectorScroll = Vector2.zero;
                        branchPage = 0;
                    }
                    selecting = false;
                    input.Use();
                    Repaint();
                }
                if (input.button == 0 && collapseOnClick && !moved && Node(dragging) is CaseNode clicked) SelectNode(clicked);
                dragging = "";
                collapseOnClick = false;
                panning = false;
                if (GUIUtility.hotControl == control) GUIUtility.hotControl = 0;
                CaseLink wire = pressedWire;
                pressedWire = null;
                if (input.button != 0) return;
                if (wire != null)
                {
                    if (!moved && bounds.Contains(input.mousePosition))
                        Change("Disconnect case nodes", () => DisconnectWire(wire));
                    input.Use();
                    Repaint();
                }
                else FinishConnection(input, bounds);
                return;
            }
            if (input.type == EventType.MouseDrag && (panning || selecting || !string.IsNullOrEmpty(dragging)))
            {
                if (panning) pan += input.delta;
                else if (selecting)
                {
                    Vector2 point = input.mousePosition;
                    selectionBox = Rect.MinMaxRect(Mathf.Min(selectionStart.x, point.x), Mathf.Min(selectionStart.y, point.y),
                        Mathf.Max(selectionStart.x, point.x), Mathf.Max(selectionStart.y, point.y));
                }
                else
                {
                    var moving = new HashSet<string>(selectedNodes, StringComparer.Ordinal);
                    if (!InsideConversation)
                        foreach (var member in GraphOwners)
                            if (moving.Contains(member.Value)) moving.Add(member.Key);
                    if (moving.Count > 0)
                    {
                        if (!moved) Undo.RegisterCompleteObjectUndo(this, "Move case nodes");
                        foreach (CaseNode node in document.nodes.Where(node => node != null && moving.Contains(node.id)))
                            CodeCaseGraphLayout.Move(node, input.delta.x / zoom, input.delta.y / zoom, GraphScope(null));
                        Edited(false);
                    }
                }
                moved = true;
                input.Use();
                Repaint();
                return;
            }
            if (input.type == EventType.MouseDrag && GUIUtility.hotControl == control && !string.IsNullOrEmpty(connecting))
            {
                draggedWire = true;
                input.Use();
                Repaint();
                return;
            }
            if (!bounds.Contains(input.mousePosition)) return;

            if (input.type == EventType.MouseMove && !string.IsNullOrEmpty(connecting)) Repaint();
            else if (input.type == EventType.ScrollWheel)
            {
                Vector2 target = GraphPoint(input.mousePosition);
                zoom = Mathf.Clamp(zoom * Mathf.Pow(1.10f, -input.delta.y), MinimumZoom, 1.65f);
                pan = input.mousePosition - target * zoom;
                input.Use();
                Repaint();
            }
            else if (input.type == EventType.ContextClick)
            {
                Vector2 at = GraphPoint(input.mousePosition);
                CaseNode clicked = Hit(input.mousePosition, rect => rect, node => true);
                if (clicked != null && !selectedNodes.Contains(clicked.id)) SelectNode(clicked);
                ShowNodeMenu(at, clicked);
                input.Use();
            }
            else if (input.type == EventType.MouseDown)
            {
                if (input.button == 2 || (input.button == 0 && input.alt))
                {
                    pressedWire = input.button == 0 ? HitWire(input.mousePosition) : null;
                    moved = false;
                    panning = true;
                    GUIUtility.hotControl = control;
                    input.Use();
                    Repaint();
                    return;
                }
                if (input.button != 0) return;

                moved = false;
                collapseOnClick = false;
                GUI.FocusControl(null);
                GUIUtility.keyboardControl = 0;
                EditorGUIUtility.editingTextField = false;
                CaseNode destination = Hit(input.mousePosition, Input, HasInput);
                if (destination != null && !string.IsNullOrEmpty(connecting)) Connect(destination);
                else if (Hit(input.mousePosition, Output, HasOutput) is CaseNode source)
                {
                    connecting = source.id;
                    draggedWire = false;
                    if (!selectedNodes.Contains(source.id)) SelectNode(source);
                    GUIUtility.hotControl = control;
                }
                else if (Hit(input.mousePosition, rect => rect, node => true) is CaseNode node)
                {
                    connecting = "";
                    if (input.shift && selectedNodes.Remove(node.id))
                        selectedNode = selectedNodes.LastOrDefault() ?? "";
                    else
                    {
                        collapseOnClick = !input.shift && selectedNodes.Count > 1 && selectedNodes.Contains(node.id);
                        if (!selectedNodes.Contains(node.id) && !input.shift) ClearSelection();
                        FocusNode(node);
                        dragging = node.id;
                        GUIUtility.hotControl = control;
                    }
                }
                else
                {
                    if (input.clickCount >= 2 && HasGraphParent && !input.shift && !input.control && !input.command &&
                        destination == null && string.IsNullOrEmpty(connecting) && HitWire(input.mousePosition) == null &&
                        !parentExits.Any(exit => NodeRect(exit.Layout).Contains(input.mousePosition)))
                    {
                        input.Use();
                        NavigateGraphParent();
                        return;
                    }
                    connecting = "";
                    selecting = true;
                    extendSelection = input.shift;
                    selectionStart = input.mousePosition;
                    selectionBox = new Rect(selectionStart, Vector2.zero);
                    GUIUtility.hotControl = control;
                }
                input.Use();
                Repaint();
            }
        }

        private void FinishConnection(Event input, Rect bounds)
        {
            if (string.IsNullOrEmpty(connecting)) return;
            bool inCanvas = bounds.Contains(input.mousePosition);
            if (inCanvas && Hit(input.mousePosition, Input, HasInput) is CaseNode destination)
            {
                Connect(destination);
                input.Use();
                Repaint();
            }
            else if (draggedWire)
            {
                CaseNode source = Node(connecting);
                connecting = "";
                if (source != null && inCanvas && Hit(input.mousePosition, rect => rect, _ => true) == null &&
                    Hit(input.mousePosition, Output, HasOutput) == null)
                    ShowNodeMenu(GraphPoint(input.mousePosition), source, fromPort: true);
                input.Use();
                Repaint();
            }
            draggedWire = false;
        }

        private CaseNode Hit(Vector2 point, Func<Rect, Rect> zone, Func<CaseNode, bool> eligible) =>
            GraphNodes().LastOrDefault(node => eligible(node) && zone(NodeRect(node)).Contains(point));
        private static Vector2 GraphNodeSize(CaseNode node)
        {
            var size = CodeCaseGraphLayout.Size(node);
            return new Vector2(size.Width, size.Height);
        }
        private Vector2 GraphNodePosition(CaseNode node, string ownerId = null)
        {
            var position = CodeCaseGraphLayout.Position(node, ownerId ?? GraphScope(null));
            return new Vector2(position.X, position.Y);
        }
        private Rect NodeRect(CaseNode node) => new Rect(pan + GraphNodePosition(node) * zoom, GraphNodeSize(node) * zoom);
        private Vector2 GraphPoint(Vector2 point) => (point - pan) / zoom;
        private static Rect Input(Rect rect) => new Rect(rect.x - 5, rect.center.y - 5, 10, 10);
        private static Rect Output(Rect rect) => new Rect(rect.xMax - 5, rect.center.y - 5, 10, 10);
        private bool HasInput(CaseNode node) => node.kind != CaseNodeKind.Condition && node.kind != CaseNodeKind.Mail &&
            (!InsideConversation || node.id != openConversationId);
        private static bool HasOutput(CaseNode node) => node.kind != CaseNodeKind.Outcome;

        private void Connect(CaseNode destination)
        {
            CaseNode source = Node(connecting);
            connecting = "";
            if (!CodeCaseCompiler.CanConnect(source, destination))
            {
                SetStatus("이 포트에는 연결할 수 없습니다.", MessageType.Warning);
                return;
            }
            if (document.links.Any(link => link != null && link.from == source.id && link.to == destination.id)) return;
            if (source.kind == CaseNodeKind.Command && document.links.Any(link => link != null && link.to == destination.id && Node(link.from)?.kind == CaseNodeKind.Command))
            {
                SetStatus("이 실행안에는 이미 명령이 연결되어 있습니다.", MessageType.Warning);
                return;
            }
            if (destination.kind == CaseNodeKind.Dialogue)
            {
                string owner = Owner(source), destinationOwner = Owner(destination);
                if (string.IsNullOrEmpty(owner) || !string.IsNullOrEmpty(destinationOwner) && destinationOwner != owner ||
                    DefaultDialogueChildren(source).Any())
                {
                    SetStatus("같은 대화 블럭에서 기본 다음 단계 하나를 연결하세요.", MessageType.Warning);
                    return;
                }
            }
            else if (GraphScope(source) != GraphScope(destination))
            {
                SetStatus("대화 블럭 내부의 노드는 같은 블럭 안에서 연결하세요.", MessageType.Warning);
                return;
            }
            else if ((destination.kind == CaseNodeKind.Conversation || destination.kind == CaseNodeKind.MailChoice) &&
                (document.links.Any(link => link?.to == destination.id) ||
                    document.links.Any(link => link?.from == source.id && Node(link.to)?.kind == destination.kind) && destination.kind != CaseNodeKind.MailChoice))
            {
                SetStatus("메일 선택지와 대화의 진행 순서를 확인하세요. 이미 연결된 선이 있습니다.", MessageType.Warning);
                return;
            }

            Change("Connect case nodes", () =>
            {
                document.links.Add(new CaseLink { from = source.id, to = destination.id });
                if (destination.kind == CaseNodeKind.Dialogue) CodeCaseConversationGraph.Upgrade(document);
            });
            SelectNode(destination);
        }

        private void FrameGraph()
        {
            frameGraph = false;
            var visible = GraphNodes().Concat(parentExits.Select(exit => exit.Layout));
            if (PhaseView != null) visible = visible.Concat(PhaseView.cards.Select(card => card.layout));
            FitNodes(visible.Where(CodeCaseGraphLayout.ValidPosition).ToArray());
        }

        private void FitNodes(CaseNode[] nodes)
        {
            if (nodes.Length == 0) { pan = new Vector2(36, 36); zoom = 1; return; }
            Vector2 minimum = new Vector2(nodes.Min(node => GraphNodePosition(node).x), nodes.Min(node => GraphNodePosition(node).y));
            Vector2 maximum = new Vector2(nodes.Max(node => GraphNodePosition(node).x + GraphNodeSize(node).x),
                nodes.Max(node => GraphNodePosition(node).y + GraphNodeSize(node).y));
            Vector2 extent = maximum - minimum;
            zoom = Mathf.Clamp(Mathf.Min((canvasSize.x - 65) / extent.x, (canvasSize.y - 65) / extent.y), MinimumZoom, 1.10f);
            pan = canvasSize * 0.5f - (minimum + extent * 0.5f) * zoom;
        }

        private void ShowNodeMenu(Vector2 at, CaseNode source, bool fromPort = false)
        {
            var menu = new GenericMenu();
            if (source != null)
            {
                Vector2 location = fromPort ? at : NextColumn(source);
                AddSuccessorItems(menu, source, location, fromPort);
                if (!fromPort && CanSendExistingCommand(source))
                    menu.AddItem(new GUIContent(source.kind == CaseNodeKind.Command ? "상위로 보내기" : "현재 명령 분기 상위로 보내기"),
                        false, () => SendCommandToParent(source));
            }
            else if (InsideConversation)
            {
                menu.AddItem(new GUIContent(IsConsultationAsset ? "상담 대사 추가" : "대화 단계 추가"), false, () => AddNode(CaseNodeKind.Dialogue, at));
                if (!IsStandaloneGraph) AddInformationMenuItems(menu, null, at);
            }
            else if (IsConsultationPool)
                menu.AddItem(new GUIContent("상담 에피소드 추가"), false, () => AddConsultationEpisode(at));
            else if (consultationAsset is ClinicDayPlanAsset)
                menu.AddItem(new GUIContent(IsWalkInPlan ? "조건부 방문 추가" : "상담 예약 추가"), false, () => Guard(() => AddAppointment(at)));
            else if (!UsesMailGraph && !IsStandaloneGraph)
            {
                CaseNodeKind kind = UsesActionFlow ? CaseNodeKind.Mail : CaseNodeKind.Command;
                menu.AddItem(new GUIContent(KindName(kind) + " 추가"), false, () => AddNode(kind, at));
            }
            if (source == null && !InsideConversation && !IsStandaloneGraph && UsesActionFlow)
            {
                menu.AddItem(new GUIContent("답안 제출 추가"), false, () => AddNode(CaseNodeKind.Report, at));
                menu.AddItem(new GUIContent("캠페인/조건 검사"), false, () => AddNode(CaseNodeKind.Condition, at));
            }
            if (!fromPort) AddGraphClipboardItems(menu, at);
            if (menu.GetItemCount() > 0) menu.ShowAsContext();
            else if (fromPort) SetStatus("이 포트에서 만들 수 있는 노드가 없습니다.");
        }

        private void AddSuccessorItems(GenericMenu menu, CaseNode source, Vector2 at, bool fromPort)
        {
            if (UsesActionFlow)
            {
                switch (source.kind)
                {
                    case CaseNodeKind.Mail: Add(CaseNodeKind.MailChoice); break;
                    case CaseNodeKind.MailChoice: Add(CaseNodeKind.Conversation, single: true); break;
                    case CaseNodeKind.Conversation:
                        if (!InsideConversation)
                            menu.AddItem(new GUIContent(IsConsultationAsset ? "상담 그래프 열기" : "대화 블럭 열기"), false, () => OpenConversation(source));
                        else Add(CaseNodeKind.Dialogue, single: true);
                        break;
                    case CaseNodeKind.Dialogue:
                        Add(CaseNodeKind.Dialogue, single: true);
                        if (IsConsultationAsset)
                            for (int i = 0; i < CodeCaseConversationGraph.Step(source).answers.Length; i++)
                            {
                                int answer = i;
                                string label = CodeCaseConsultationGraph.AnswerLabel(source, CodeCaseConversationGraph.Step(source).answers[i].key);
                                menu.AddItem(new GUIContent("응답 분기/" + (i + 1) + " · " + MenuText(label ?? "") + "/다음 대사 추가"),
                                    false, () => CreateAnswerStep(source, answer, at));
                            }
                        break;
                }
                if (!IsStandaloneGraph && BranchPlan.CanOfferCommands(source))
                {
                    CaseNode[] selection = selectedNodes.Select(Node).ToArray();
                    CaseNode[] prerequisites = fromPort && selection.Contains(source) &&
                        selection.All(node => node?.kind == CaseNodeKind.Information) ? selection : new[] { source };
                    foreach (CaseCommand command in BranchPlan.UnlockedCommands(prerequisites))
                    {
                        string caption = MenuText(CallCaption(command, command.argumentIds));
                        menu.AddItem(new GUIContent("명령/" + caption), false, () => CreateCommandBranch(prerequisites, command, at));
                        if (prerequisites.All(CanSendNewCommandToParent))
                            menu.AddItem(new GUIContent("상위로 보내기/" + caption),
                                false, () => CreateCommandBranch(prerequisites, command, at, toParent: true));
                    }
                }
            }
            else if (UsesMailGraph && CanGrantAt(source)) AddGrantMenuItems(menu, source, at);
            else if (UsesMailGraph && source.kind == CaseNodeKind.Command)
            {
                foreach (string[] arguments in BranchPlan.Candidates(source))
                {
                    string label = "실행안/" + MenuText(CallCaption(source, arguments));
                    menu.AddItem(new GUIContent(label), false, () => CreateCall(source, arguments, at));
                }
            }
            if (!IsStandaloneGraph && UsesActionFlow && !InsideConversation &&
                source.kind != CaseNodeKind.Command && source.kind != CaseNodeKind.Outcome)
                Add(CaseNodeKind.Report);
            if (source.kind == CaseNodeKind.Command && (!UsesMailGraph || UsesActionFlow)) Add(CaseNodeKind.Response);
            if (!IsStandaloneGraph && UsesActionFlow && !InsideConversation && source.kind == CaseNodeKind.Report)
                menu.AddItem(new GUIContent("캠페인/종결 시 결과"), false, () => AddNode(CaseNodeKind.Outcome, at, source));
            if (!UsesMailGraph && source.kind == CaseNodeKind.Response) Add(CaseNodeKind.Command);
            if (!IsStandaloneGraph && UsesMailGraph && CanOutputInformation(source)) AddInformationMenuItems(menu, source, at);

            void Add(CaseNodeKind kind, bool single = false)
            {
                if (single && (kind == CaseNodeKind.Dialogue ? DefaultDialogueChildren(source).Any() :
                    BranchPlan.Children(source).Any(child => child.kind == kind))) return;
                menu.AddItem(new GUIContent(KindName(kind) + " 추가"), false, () => AddNode(kind, at, source));
            }
        }

        private void AddNode(CaseNodeKind kind, Vector2 at, CaseNode unlockFrom = null)
        {
            string owner = kind == CaseNodeKind.Dialogue && unlockFrom?.kind == CaseNodeKind.Conversation ?
                unlockFrom.id : GraphScope(unlockFrom);
            if (IsStandaloneGraph && kind != CaseNodeKind.Dialogue ||
                !string.IsNullOrEmpty(owner) && !CodeCaseConversationGraph.CanBeMember(kind))
            { SetStatus("이 종류의 노드는 현재 그래프에 추가할 수 없습니다.", MessageType.Warning); return; }
            if (kind == CaseNodeKind.Dialogue && string.IsNullOrEmpty(owner))
            { SetStatus("대화 블럭 안에서 단계를 추가하세요.", MessageType.Warning); return; }
            at = FreePosition(at, kind, owner);
            var node = new CaseNode { id = NewId("node"), title = KindName(kind), x = at.x, y = at.y, kind = kind, conversationId = owner };
            node.phase = unlockFrom?.phase ?? "";
            node.consultationNode = IsConsultationAsset;
            if (node.consultationNode) node.title = "상담 대사";
            CodeCaseConversationGraph.SetScope(node, owner);
            if (kind == CaseNodeKind.Dialogue) node.dialogueStep = CodeCaseConversationGraph.Step(node);
            if (kind == CaseNodeKind.Report)
            {
                node.reportOrder = CodeCaseReportGraph.OrderedNodes(document).Length + 1;
                node.reportPage = NewReportPage();
            }
            if (kind == CaseNodeKind.Mail) node.mail.subject = document.title;
            if (kind == CaseNodeKind.Command)
            {
                node.command.targetId = selectedObject;
                node.command.code = "investigate";
            }
            Change("Add case node", () =>
            {
                document.nodes.Add(node);
                if (CodeCaseCompiler.CanConnect(unlockFrom, node))
                    document.links.Add(new CaseLink { from = unlockFrom.id, to = node.id });
                if (kind == CaseNodeKind.Conversation)
                {
                    Vector2 location = NextColumn(node);
                    var first = new CaseNode { id = NewId("step"), kind = CaseNodeKind.Dialogue, title = "대사",
                        conversationId = node.id, phase = node.phase, x = location.x, y = location.y };
                    first.dialogueStep = CodeCaseConversationGraph.Step(first);
                    document.nodes.Add(first);
                    document.links.Add(new CaseLink { from = node.id, to = first.id });
                }
                if (kind == CaseNodeKind.Command)
                {
                    var response = new CaseNode { id = NewId("node"), kind = CaseNodeKind.Response,
                        title = "기본 실행안", phase = node.phase, conversationId = owner };
                    CodeCaseConversationGraph.SetScope(response, owner);
                    Vector2 location = FreePosition(NextColumn(node, owner), CaseNodeKind.Response, owner);
                    response.x = location.x; response.y = location.y;
                    document.nodes.Add(response);
                    document.links.Add(new CaseLink { from = node.id, to = response.id });
                }
            });
            SelectNode(node);
        }

        private void SelectNode(CaseNode node)
        {
            NavigateToNode(node);
            ClearSelection();
            FocusNode(node);
            if (canvasSize.x <= 0 || canvasSize.y <= 0) return;
            Rect rect = NodeRect(node);
            if (!new Rect(Vector2.zero, canvasSize).Overlaps(rect))
                pan += canvasSize * 0.5f - rect.center;
        }

        private void FocusNode(CaseNode node)
        {
            RevealPhase(node);
            if (inlineNodeId != node.id) EndInlineEdit();
            editingReport = false;
            if (!selectedNodes.Contains(node.id)) selectedNodes.Add(node.id);
            selectedNode = node.id;
            selectedObject = "";
            branchPage = 0;
            inspectorScroll = Vector2.zero;
        }

        private void ClearSelection(bool keepMap = false)
        {
            if (!keepMap || materialView != MaterialView.Map) CloseMaterial();
            EndInlineEdit();
            editingReport = false;
            selectedNode = "";
            selectedObject = "";
            selectedNodes.Clear();
        }

        private void DeleteSelection()
        {
            IEnumerable<string> eligible = selectedNodes.Where(id => Node(id) is CaseNode node && node.kind != CaseNodeKind.Mail &&
                !(node.kind == CaseNodeKind.Conversation && (InsideConversation || IsConversationAsset ||
                    consultationAsset is StoryMailAsset)));
            var deleting = new HashSet<string>(CodeCaseConversationGraph.ExpandSelection(document, eligible), StringComparer.Ordinal);
            if (deleting.Count == 0) return;
            Change("Delete case nodes", () =>
            {
                document.nodes.RemoveAll(node => node != null && deleting.Contains(node.id));
                CodeCaseReportGraph.NormalizeOrder(document);
                document.links.RemoveAll(link => link != null && (deleting.Contains(link.from) || deleting.Contains(link.to)));
                foreach (CaseNode node in document.nodes.Where(node => node != null && deleting.Contains(node.parentExitFrom)))
                    node.parentExitFrom = "";
                foreach (CaseNode step in document.nodes.Where(node => node?.kind == CaseNodeKind.Dialogue && CodeCaseConversationGraph.HasStep(node)))
                    foreach (TerminalAnswer answer in step.dialogueStep.answers)
                        if (deleting.Contains(answer.nextStepId)) { answer.nextStepId = ""; answer.endConversation = true; }
                selectedNodes.RemoveAll(deleting.Contains);
                selectedNode = selectedNodes.LastOrDefault() ?? "";
                connecting = "";
            });
        }

        private static void DrawBorder(Rect rect, Color color)
        {
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 1), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 1, rect.width, 1), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, 1, rect.height), color);
            EditorGUI.DrawRect(new Rect(rect.xMax - 1, rect.y, 1, rect.height), color);
        }

        private static string KindName(CaseNodeKind kind)
        {
            switch (kind)
            {
                case CaseNodeKind.Command: return "명령";
                case CaseNodeKind.Response: return "실행안";
                case CaseNodeKind.Condition: return "조건";
                case CaseNodeKind.All: return "모두 충족 (AND)";
                case CaseNodeKind.Any: return "하나 이상 충족 (OR)";
                case CaseNodeKind.Outcome: return "케이스 결과";
                case CaseNodeKind.Mail: return "메일 수신";
                case CaseNodeKind.Information: return "자료 획득";
                case CaseNodeKind.MailChoice: return "메일 선택지";
                case CaseNodeKind.Conversation: return "대화 블럭";
                case CaseNodeKind.Dialogue: return "대사";
                case CaseNodeKind.Report: return "답안 제출";
                default: return kind.ToString();
            }
        }

        private static Color Tint(CaseNodeKind kind)
        {
            switch (kind)
            {
                case CaseNodeKind.Command: return new Color(0.33f, 0.72f, 0.69f);
                case CaseNodeKind.Response: return new Color(0.49f, 0.64f, 0.92f);
                case CaseNodeKind.All:
                case CaseNodeKind.Any: return new Color(0.69f, 0.58f, 0.84f);
                case CaseNodeKind.Outcome: return new Color(0.82f, 0.66f, 0.38f);
                case CaseNodeKind.Mail: return new Color(0.84f, 0.68f, 0.42f);
                case CaseNodeKind.MailChoice: return new Color(0.91f, 0.55f, 0.31f);
                case CaseNodeKind.Conversation:
                case CaseNodeKind.Dialogue: return new Color(0.49f, 0.70f, 0.93f);
                case CaseNodeKind.Information: return new Color(0.56f, 0.74f, 0.47f);
                case CaseNodeKind.Report: return new Color(0.88f, 0.71f, 0.48f);
                default: return new Color(0.56f, 0.66f, 0.71f);
            }
        }
    }
}
