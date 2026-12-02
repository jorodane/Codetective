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
        private const int BranchPageSize = 10;
        private int branchPage;

        private static bool CanOutputInformation(CaseNode node) => node.kind == CaseNodeKind.Mail || node.kind == CaseNodeKind.Response ||
            node.kind == CaseNodeKind.MailChoice || node.kind == CaseNodeKind.Dialogue;
        private static bool CanGrantAt(CaseNode node) => node.kind != CaseNodeKind.Command && node.kind != CaseNodeKind.Outcome;

        private void DrawEntryMail(SerializedProperty field, CaseNode node)
        {
            SerializedProperty mail = field.FindPropertyRelative("mail");
            Property(mail, "day", "수신일");
            Property(mail, "sender", "보낸 사람");
            Property(mail, "subject", "제목");
            EditorGUILayout.LabelField("본문");
            DrawLinkedText(mail.FindPropertyRelative("body"), 85);
            if (UsesActionFlow) DrawFlowChildren(node, CaseNodeKind.MailChoice, "메일 버튼 추가");
            DrawInformationButton(node);
        }

        private void DrawFlowChildren(CaseNode parent, CaseNodeKind kind, string addLabel, bool multiple = true)
        {
            CaseNode[] children = BranchPlan.Children(parent).Where(node => node.kind == kind).ToArray();
            EditorGUILayout.Space(8);
            foreach (CaseNode child in children)
                if (GUILayout.Button("→ " + NodeCaption(child), WrappedButton)) SelectNode(child);
            if ((multiple || children.Length == 0) && GUILayout.Button(addLabel))
                AddNode(kind, FreePosition(NextColumn(parent)), parent);
        }

        private void DrawConversation(CaseNode node)
        {
            DrawObjectPicker(node.contactId, "인물 선택", new Parameter("", DataKind.Person),
                contact => Change("Set case contact", () => node.contactId = contact?.id ?? ""), fieldLabel: "연결할 인물");
            DrawFlowChildren(node, CaseNodeKind.Dialogue, "첫 대사 추가", false);
        }

        private void DrawDialogue(SerializedProperty field, CaseNode node)
        {
            SerializedProperty line = field.FindPropertyRelative("dialogue");
            Property(line, "speaker", "별도 화자 표시");
            EditorGUILayout.LabelField("대사");
            DrawLinkedText(line.FindPropertyRelative("text"), 64);
            Property(line, "textKey", "번역 키");
            DrawInformationButton(node);
            DrawFlowChildren(node, CaseNodeKind.Dialogue, "다음 대사 추가", false);
        }

        private void DrawInformationButton(CaseNode node)
        {
            if (!GUILayout.Button("획득 자료 연결")) return;
            var menu = new GenericMenu();
            AddInformationMenuItems(menu, node);
            menu.ShowAsContext();
        }

        private void AddInformationMenuItems(GenericMenu menu, CaseNode source, Vector2? at = null)
        {
            const string prefix = "자료 획득/";
            foreach (var (item, name) in NamedObjects(BranchPlan.Objects))
            {
                string label = prefix + name;
                CaseNode existing = UsesActionFlow ? BranchPlan.Children(source).FirstOrDefault(child => child.kind == CaseNodeKind.Information &&
                    child.informationId == item.id) : InformationNode(item.id);
                bool connected = existing != null && document.links.Any(link => link?.from == source.id && link.to == existing.id);
                if (connected) menu.AddDisabledItem(new GUIContent(label + " ✓"));
                else menu.AddItem(new GUIContent(label), false, () => LinkInformation(source, item, at));
            }
            AddCreateObjectItems(menu, prefix + "새 자료 만들기/", new Parameter("", DataKind.Any), item => LinkInformation(source, item, at));
        }

        private static string MenuText(string label) => label.Replace('/', '／');

        private CaseNode InformationNode(string id) =>
            document.nodes.FirstOrDefault(node => node?.kind == CaseNodeKind.Information && node.informationId == id);

        private void LinkInformation(CaseNode source, Datum item, Vector2? location)
        {
            CaseNode info = UsesActionFlow ? null : InformationNode(item.id);
            if (UsesActionFlow && source != null)
                info = BranchPlan.Children(source).FirstOrDefault(child => child.kind == CaseNodeKind.Information && child.informationId == item.id);
            if (info != null && (source == null || document.links.Any(link => link?.from == source.id && link.to == info.id)))
            {
                SelectNode(info);
                return;
            }
            Change("Link case discovery", () =>
            {
                if (info == null)
                {
                    Vector2 at = FreePosition(location ?? (source == null ? GraphPoint(canvasSize * 0.5f) : NextColumn(source)));
                    info = new CaseNode { id = NewId("info"), kind = CaseNodeKind.Information, title = item.label,
                        informationId = item.id, x = at.x, y = at.y };
                    document.nodes.Add(info);
                }
                if (source != null) document.links.Add(new CaseLink { from = source.id, to = info.id });
            });
            SelectNode(info);
        }

        private void DrawGrantButton(CaseNode source)
        {
            if (!GUILayout.Button("권한 해금")) return;
            var menu = new GenericMenu();
            AddGrantMenuItems(menu, source, NextColumn(source));
            menu.ShowAsContext();
        }

        private void AddGrantMenuItems(GenericMenu menu, CaseNode source, Vector2 at)
        {
            var choices = NamedObjects(BranchPlan.KnownAt(source)).SelectMany(named => CodeCaseBranchPlan.Templates(BranchPlan.Schema(named.item.id))
                .Select(template => (named.item, named.label, template)))
                .Where(choice => !document.nodes.Any(node => node?.kind == CaseNodeKind.Command &&
                    node.command.targetId == choice.item.id && node.command.templateKey == choice.template.Key)).ToArray();
            if (choices.Length == 0)
            {
                menu.AddDisabledItem(new GUIContent("권한 해금/이 지점에서 해금할 수 있는 행동이 없습니다"));
                return;
            }
            foreach (var choice in choices)
            {
                string label = "권한 해금/" + choice.label + "/" +
                    MenuText(choice.template.SignatureFor(CommandLocale.Korean));
                menu.AddItem(new GUIContent(label), false, () => CreateGrant(source, choice.item, choice.template, at));
            }
        }

        private void CreateGrant(CaseNode source, Datum target, Operation template, Vector2 at)
        {
            at = FreePosition(at);
            var grant = new CaseNode
            {
                id = NewId("grant"), kind = CaseNodeKind.Command,
                title = target.label + " · " + template.NameFor(CommandLocale.Korean), x = at.x, y = at.y,
                command = new CaseCommand { targetId = target.id, templateKey = template.Key, code = template.Code,
                    dispatchToThread = template.DispatchToThread, minutes = (float)template.Minutes }
            };
            Change("Grant case operation", () =>
            {
                document.nodes.Add(grant);
                document.links.Add(new CaseLink { from = source.id, to = grant.id });
            });
            SelectNode(grant);
        }

        private string GrantCaption(CaseNode grant) => BranchPlan.Label(grant.command.targetId) + "." +
            (BranchPlan.Template(grant)?.SignatureFor(CommandLocale.Korean) ?? "행동을 찾을 수 없음");

        private string CallCaption(CaseNode grant, string[] arguments) => CallCaption(grant.command, arguments);

        private string CallCaption(CaseCommand command, string[] arguments)
        {
            string name = BranchPlan.Template(command)?.NameFor(CommandLocale.Korean) ?? command.code;
            return BranchPlan.Label(command.targetId) + "." + name + "(" +
                string.Join(", ", (arguments ?? Array.Empty<string>()).Select(BranchPlan.Label)) + ")";
        }

        private Vector2 NextColumn(CaseNode source) => new Vector2(source.x + NodeSize.x + 76, source.y);

        private Vector2 FreePosition(Vector2 at)
        {
            while (document.nodes.Any(node => node != null && new Rect(new Vector2(node.x, node.y), NodeSize + new Vector2(12, 14))
                .Overlaps(new Rect(at, NodeSize))))
                at.y += NodeSize.y + 24;
            return at;
        }

        private void CreateCall(CaseNode grant, string[] arguments, Vector2 at, int priority = 0)
        {
            at = FreePosition(at);
            var node = new CaseNode
            {
                id = NewId("response"), kind = CaseNodeKind.Response, x = at.x, y = at.y, priority = priority,
                title = priority == 0 ? "실행 내용" : "조건부 실행 내용",
                response = new CaseResponse { argumentIds = arguments.ToArray() }
            };
            Change("Add case call", () =>
            {
                document.nodes.Add(node);
                document.links.Add(new CaseLink { from = grant.id, to = node.id });
                if (!UsesActionFlow)
                    foreach (string id in arguments.Distinct(StringComparer.Ordinal))
                        if (InformationNode(id) is CaseNode info)
                            document.links.Add(new CaseLink { from = info.id, to = node.id });
            });
            SelectNode(node);
        }

        private void CreateCommandBranch(CaseNode source, CaseCommand command, Vector2 at) =>
            CreateCommandBranch(new[] { source }, command, at);

        private void CreateCommandBranch(IReadOnlyList<CaseNode> sources, CaseCommand command, Vector2 at)
        {
            at = FreePosition(at);
            var trigger = new CaseNode { id = NewId("command"), kind = CaseNodeKind.Command, command = command,
                title = CallCaption(command, command.argumentIds), x = at.x, y = at.y };
            Vector2 next = FreePosition(NextColumn(trigger));
            var response = new CaseNode { id = NewId("response"), kind = CaseNodeKind.Response, title = "명령 응답", x = next.x, y = next.y };
            Change("Connect command response", () =>
            {
                document.nodes.Add(trigger);
                document.nodes.Add(response);
                foreach (CaseNode source in sources)
                    document.links.Add(new CaseLink { from = source.id, to = trigger.id });
                document.links.Add(new CaseLink { from = trigger.id, to = response.id });
            });
            SelectNode(response);
        }

        private IEnumerable<CaseCommand> CommandsFrom(CaseNode source) => BranchPlan.UnlockedCommands(source);

        private void DrawUnlockedCommands(CaseNode source)
        {
            var commands = CommandsFrom(source).Skip(branchPage * BranchPageSize).Take(BranchPageSize + 1).ToArray();
            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("자료로 열리는 명령", EditorStyles.boldLabel);
            foreach (CaseNode trigger in BranchPlan.Children(source).Where(child => child.kind == CaseNodeKind.Command))
                if (GUILayout.Button("→ " + trigger.DisplayName, WrappedButton)) SelectNode(trigger);
            foreach (CaseCommand command in commands.Take(BranchPageSize))
                if (GUILayout.Button("+ " + CallCaption(command, command.argumentIds), WrappedButton))
                    CreateCommandBranch(source, command, NextColumn(source));
            if (commands.Length == 0 && branchPage == 0 && !BranchPlan.Children(source).Any(child => child.kind == CaseNodeKind.Command))
                EditorGUILayout.LabelField("이 자료로 실행할 수 있는 명령 조합이 아직 없습니다.", EditorStyles.wordWrappedLabel);
            if (branchPage > 0 || commands.Length > BranchPageSize)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(branchPage == 0))
                        if (GUILayout.Button("이전 명령")) branchPage--;
                    using (new EditorGUI.DisabledScope(commands.Length <= BranchPageSize))
                        if (GUILayout.Button("다음 명령")) branchPage++;
                }
            }
        }

        private string[][] CandidatePage(CaseNode grant, int page, int limit)
        {
            return BranchPlan.Candidates(grant).Skip(page * limit).Take(limit + 1).ToArray();
        }

        private void DrawGeneratedCalls(CaseNode grant)
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("이 권한으로 열리는 명령", EditorStyles.boldLabel);
            foreach (CaseNode response in BranchPlan.Responses(grant))
                if (GUILayout.Button(CallCaption(grant, response.response.argumentIds), WrappedButton)) SelectNode(response);
            string[][] page = CandidatePage(grant, branchPage, BranchPageSize);
            if (page.Length == 0 && !BranchPlan.Responses(grant).Any())
                EditorGUILayout.LabelField("조건이 충족되고 자료형이 맞는 인자를 얻으면 명령 후보가 표시됩니다.", EditorStyles.wordWrappedLabel);
            foreach (string[] arguments in page.Take(BranchPageSize))
                if (GUILayout.Button("+  " + CallCaption(grant, arguments), WrappedButton)) CreateCall(grant, arguments, NextColumn(grant));
            if (branchPage > 0 || page.Length > BranchPageSize)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(branchPage == 0))
                        if (GUILayout.Button("이전 후보")) branchPage--;
                    using (new EditorGUI.DisabledScope(page.Length <= BranchPageSize))
                        if (GUILayout.Button("다음 후보")) branchPage++;
                }
            }
        }

        private void CollectSuggestions(Rect graph)
        {
            suggestions.Clear();
            if (!UsesMailGraph) return;
            foreach (CaseNode source in document.nodes.Where(node => node != null &&
                (UsesActionFlow ? node.kind == CaseNodeKind.Information || node.kind == CaseNodeKind.All : node.kind == CaseNodeKind.Command)))
            {
                Vector2 at = NextColumn(source);
                int limit = selectedNode == source.id ? 4 : 2;
                var candidates = UsesActionFlow ? CommandsFrom(source).Select(command => (command, arguments: command.argumentIds)) :
                    CandidatePage(source, 0, limit).Select(arguments => (command: (CaseCommand)null, arguments));
                foreach (var (command, arguments) in candidates.Take(limit))
                {
                    at = FreePosition(at);
                    Rect rect = new Rect(pan + at * zoom, NodeSize * zoom);
                    while (suggestions.Any(suggestion => suggestion.rect.Overlaps(rect)))
                    {
                        at.y += NodeSize.y + 24;
                        at = FreePosition(at);
                        rect.position = pan + at * zoom;
                    }
                    if (graph.Overlaps(rect)) suggestions.Add((source, command, arguments, rect));
                    at.y += NodeSize.y + 24;
                }
            }
        }

        private void DrawSuggestion(CaseNode source, CaseCommand command, string[] arguments, Rect rect)
        {
            bool hovered = rect.Contains(Event.current.mousePosition);
            EditorGUI.DrawRect(rect, hovered ? new Color(0.20f, 0.27f, 0.33f) : new Color(0.13f, 0.18f, 0.22f));
            DrawBorder(rect, hovered ? Tint(CaseNodeKind.Response) : new Color(0.32f, 0.45f, 0.57f));
            GUI.Label(new Rect(rect.x + 13 * zoom, rect.y + 9 * zoom, rect.width - 26 * zoom, 25 * zoom),
                CallCaption(command ?? source.command, arguments), nodeHeading);
            GUI.Label(new Rect(rect.x + 13 * zoom, rect.y + 37 * zoom, rect.width - 26 * zoom, 21 * zoom),
                UsesActionFlow ? "+  명령 응답 연결" : "+  실행 내용 작성", nodeSubtitle);
        }
    }
}
