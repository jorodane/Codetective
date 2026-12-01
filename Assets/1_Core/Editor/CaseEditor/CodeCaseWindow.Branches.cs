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
        private const int BranchPageSize = 10;
        private int branchPage;

        private static bool CanOutputInformation(CaseNode node) => node.kind == CaseNodeKind.Mail || node.kind == CaseNodeKind.Response;
        private static bool CanGrantAt(CaseNode node) => node.kind != CaseNodeKind.Command && node.kind != CaseNodeKind.Outcome;

        private void DrawEntryMail(SerializedProperty field, CaseNode node)
        {
            SerializedProperty mail = field.FindPropertyRelative("mail");
            Property(mail, "day", "수신일");
            Property(mail, "sender", "보낸 사람");
            Property(mail, "subject", "제목");
            EditorGUILayout.LabelField("본문");
            SerializedProperty body = mail.FindPropertyRelative("body");
            body.stringValue = EditorGUILayout.TextArea(body.stringValue, GUILayout.MinHeight(85));
            DrawInformationButton(node);
        }

        private void DrawInformationButton(CaseNode node)
        {
            if (!GUILayout.Button("획득 자료 연결")) return;
            var menu = new GenericMenu();
            AddInformationMenuItems(menu, node);
            menu.ShowAsContext();
        }

        private void AddInformationMenuItems(GenericMenu menu, CaseNode source)
        {
            Datum[] available = BranchPlan.Objects.ToArray();
            if (available.Length == 0)
            {
                menu.AddDisabledItem(new GUIContent("획득 자료 연결/자료 탭에서 먼저 자료를 추가하세요"));
                return;
            }
            foreach (Datum item in available)
            {
                string schema = BranchPlan.Schema(item.id)?.NameFor(CommandLocale.Korean) ?? item.schemaId;
                string label = "획득 자료 연결/" + MenuText(schema) + "/" + MenuText(item.label) + " (" + item.id + ")";
                CaseNode existing = InformationNode(item.id);
                bool connected = existing != null && document.links.Any(link => link?.from == source.id && link.to == existing.id);
                if (connected) menu.AddDisabledItem(new GUIContent(label + " ✓"));
                else menu.AddItem(new GUIContent(label), false, () => LinkInformation(source, item));
            }
        }

        private static string MenuText(string label) => label.Replace('/', '／');

        private CaseNode InformationNode(string id) =>
            document.nodes.FirstOrDefault(node => node?.kind == CaseNodeKind.Information && node.informationId == id);

        private void LinkInformation(CaseNode source, Datum item)
        {
            CaseNode info = InformationNode(item.id);
            Change("Link case discovery", () =>
            {
                if (info == null)
                {
                    Vector2 at = FreePosition(NextColumn(source));
                    info = new CaseNode { id = NewId("info"), kind = CaseNodeKind.Information, title = item.label,
                        informationId = item.id, x = at.x, y = at.y };
                    document.nodes.Add(info);
                }
                document.links.Add(new CaseLink { from = source.id, to = info.id });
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
            var choices = BranchPlan.KnownAt(source).SelectMany(item => CodeCaseBranchPlan.Templates(BranchPlan.Schema(item.id))
                .Select(template => (item, template)))
                .Where(choice => !document.nodes.Any(node => node?.kind == CaseNodeKind.Command &&
                    node.command.targetId == choice.item.id && node.command.templateKey == choice.template.Key)).ToArray();
            if (choices.Length == 0)
            {
                menu.AddDisabledItem(new GUIContent("권한 해금/이 지점에서 해금할 수 있는 행동이 없습니다"));
                return;
            }
            foreach (var choice in choices)
            {
                string label = "권한 해금/" + MenuText(choice.item.label) + " (" + choice.item.id + ")/" +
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

        private string CallCaption(CaseNode grant, string[] arguments)
        {
            string name = BranchPlan.Template(grant)?.NameFor(CommandLocale.Korean) ?? grant.command.code;
            return BranchPlan.Label(grant.command.targetId) + "." + name + "(" +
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
                foreach (string id in arguments.Distinct(StringComparer.Ordinal))
                    if (InformationNode(id) is CaseNode info)
                        document.links.Add(new CaseLink { from = info.id, to = node.id });
            });
            SelectNode(node);
        }

        private string[][] CandidatePage(CaseNode grant, int page, int limit)
        {
            if (previewGraph != null && !previewGraph.Conditions(grant).Matches(preview)) return Array.Empty<string[]>();
            return BranchPlan.Candidates(grant, preview).Skip(page * limit).Take(limit + 1).ToArray();
        }

        private void DrawGeneratedCalls(CaseNode grant)
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("이 권한으로 열리는 명령", EditorStyles.boldLabel);
            foreach (CaseNode response in BranchPlan.Responses(grant))
                if (GUILayout.Button(CallCaption(grant, response.response.argumentIds), EditorStyles.miniButton)) SelectNode(response);
            string[][] page = CandidatePage(grant, branchPage, BranchPageSize);
            if (page.Length == 0 && !BranchPlan.Responses(grant).Any())
                EditorGUILayout.LabelField("조건이 충족되고 자료형이 맞는 인자를 얻으면 명령 후보가 표시됩니다.", EditorStyles.wordWrappedLabel);
            foreach (string[] arguments in page.Take(BranchPageSize))
                if (GUILayout.Button("+  " + CallCaption(grant, arguments))) CreateCall(grant, arguments, NextColumn(grant));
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
            foreach (CaseNode grant in document.nodes.Where(node => node?.kind == CaseNodeKind.Command))
            {
                Vector2 at = NextColumn(grant);
                int limit = selectedNode == grant.id ? 4 : 2;
                foreach (string[] arguments in CandidatePage(grant, 0, limit).Take(limit))
                {
                    at = FreePosition(at);
                    Rect rect = new Rect(pan + at * zoom, NodeSize * zoom);
                    while (suggestions.Any(suggestion => suggestion.rect.Overlaps(rect)))
                    {
                        at.y += NodeSize.y + 24;
                        at = FreePosition(at);
                        rect.position = pan + at * zoom;
                    }
                    if (graph.Overlaps(rect)) suggestions.Add((grant, arguments, rect));
                    at.y += NodeSize.y + 24;
                }
            }
        }

        private void DrawSuggestion(CaseNode grant, string[] arguments, Rect rect)
        {
            bool hovered = rect.Contains(Event.current.mousePosition);
            EditorGUI.DrawRect(rect, hovered ? new Color(0.20f, 0.27f, 0.33f) : new Color(0.13f, 0.18f, 0.22f));
            DrawBorder(rect, hovered ? Tint(CaseNodeKind.Response) : new Color(0.32f, 0.45f, 0.57f));
            GUI.Label(new Rect(rect.x + 13 * zoom, rect.y + 9 * zoom, rect.width - 26 * zoom, 25 * zoom),
                CallCaption(grant, arguments), nodeHeading);
            GUI.Label(new Rect(rect.x + 13 * zoom, rect.y + 37 * zoom, rect.width - 26 * zoom, 21 * zoom),
                "+  실행 내용 작성", nodeSubtitle);
        }
    }
}
