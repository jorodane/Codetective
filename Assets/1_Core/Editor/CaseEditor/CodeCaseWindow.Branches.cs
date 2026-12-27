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
            node.kind == CaseNodeKind.MailChoice || node.kind == CaseNodeKind.Dialogue || node.kind == CaseNodeKind.Conversation || node.kind == CaseNodeKind.Report;
        private static bool CanGrantAt(CaseNode node) => node.kind != CaseNodeKind.Command && node.kind != CaseNodeKind.Outcome;

        private void DrawEntryMail(SerializedProperty field, CaseNode node)
        {
            SerializedProperty mail = field.FindPropertyRelative("mail");
            Property(mail, "day", "수신일");
            Property(mail, "deliveryId", "기존 발송 설정 ID");
            Property(mail, "chapter", "수사기록 번호");
            bool isReturn = !string.IsNullOrEmpty(node.mail.returnedCaseId);
            if (!isReturn) Property(mail, "showInIndex", "수신 전 목록에 표시");
            Property(mail, "closeCommandsOnCompletion", "최종 승인 후 명령 종료");
            if (!isReturn) Property(mail, "profileId", "개인 기록 프로필 ID");
            if (isReturn || string.IsNullOrEmpty(node.mail.profileId)) DrawReturnedReport(node.mail);
            if (string.IsNullOrWhiteSpace(node.mail.deliveryId)) Property(mail, "condition", "발송 조건");
            Property(mail, "sender", "보낸 사람");
            Property(mail, "subject", "제목");
            EditorGUILayout.LabelField("본문");
            DrawLinkedText(mail.FindPropertyRelative("body"), 85);
            if (UsesActionFlow) DrawFlowChildren(node, CaseNodeKind.MailChoice, "메일 버튼 추가");
            DrawInformationButton(node);
        }

        private void DrawReturnedReport(CaseMail mail)
        {
            bool linked = !string.IsNullOrEmpty(mail.returnedCaseId);
            if (linked) EditorGUILayout.HelpBox("원본의 최종 제출과 발송 조건이 모두 충족되면 반려 통보를 보냅니다. 원본의 답안은 보존됩니다.", MessageType.Info);
            using var row = new EditorGUILayout.HorizontalScope();
            EditorGUILayout.PrefixLabel("반려할 최종 보고서");
            if (!GUILayout.Button(linked ? mail.returnedCaseId : "없음", EditorStyles.popup, GUILayout.MinWidth(0))) return;
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("없음"), !linked, () => Change("Clear returned report", () => mail.returnedCaseId = ""));
            foreach (CodeCaseDocument source in OtherCaseDocuments())
            {
                CaseMail entry = source.EntryMail?.mail;
                if (source.id == document.id || !source.HasReport || entry == null || entry.chapter <= 0 ||
                    !string.IsNullOrEmpty(entry.profileId) || !string.IsNullOrEmpty(entry.returnedCaseId)) continue;
                menu.AddItem(new GUIContent(MenuText(source.title) + "  (" + source.id + ")"), mail.returnedCaseId == source.id,
                    () => Change("Link returned final report", () =>
                    {
                        mail.returnedCaseId = source.id;
                        mail.chapter = entry.chapter;
                        mail.showInIndex = false;
                    }));
            }
            menu.ShowAsContext();
        }

        private void DrawFlowChildren(CaseNode parent, CaseNodeKind kind, string addLabel, bool multiple = true)
        {
            CaseNode[] children = (kind == CaseNodeKind.Dialogue ? DefaultDialogueChildren(parent) :
                BranchPlan.Children(parent).Where(node => node.kind == kind && GraphScope(node) == GraphScope(parent))).ToArray();
            EditorGUILayout.Space(8);
            foreach (CaseNode child in children)
                if (GUILayout.Button("→ " + NodeCaption(child), WrappedButton)) SelectNode(child);
            if ((multiple || children.Length == 0) && GUILayout.Button(addLabel))
                AddNode(kind, NextColumn(parent, kind == CaseNodeKind.Dialogue && parent.kind == CaseNodeKind.Conversation ? parent.id : null), parent);
        }

        private void DrawConversation(SerializedProperty field, CaseNode node)
        {
            if (IsConsultationAsset) { DrawConsultationRoot(field, node); return; }
            DrawObjectPicker(node.contactId, "인물 선택", new Parameter("", DataKind.Person),
                contact => Change("Set case contact", () => node.contactId = contact?.id ?? ""), fieldLabel: "연결할 인물");
            if (IsConversationAsset) Property(field, "titleKey", "화자 번역 키");
            DrawConversationSettings(field, node);
            DrawFlowChildren(node, CaseNodeKind.Dialogue, "첫 대사 추가", false);
            if (!IsConversationAsset)
            {
                EditorGUILayout.LabelField("대화 완료 시 전달", EditorStyles.boldLabel);
                DrawDeliveredInformation(node);
            }
        }

        private void DrawDialogue(SerializedProperty field, CaseNode node)
        {
            if (IsConsultationAsset) DrawConsultationLine(field, node);
            else DrawDialogueStep(field, node);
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
                CaseNode existing = InformationNode(source, item.id);
                bool connected = existing != null && source != null && document.links.Any(link => link?.from == source.id && link.to == existing.id);
                if (connected) menu.AddDisabledItem(new GUIContent(label + " ✓"));
                else menu.AddItem(new GUIContent(label), false, () => LinkInformation(source, item, at));
            }
            AddCreateObjectItems(menu, prefix + "새 자료 만들기/", new Parameter("", DataKind.Any), item => LinkInformation(source, item, at));
        }

        private static string MenuText(string label) => label.Replace('/', '／');

        private CaseNode InformationNode(CaseNode source, string id)
        {
            string scope = GraphScope(source);
            IEnumerable<CaseNode> candidates = UsesActionFlow ?
                source == null ? Enumerable.Empty<CaseNode>() : BranchPlan.Children(source) : document.nodes;
            return candidates.FirstOrDefault(node => node?.kind == CaseNodeKind.Information && node.informationId == id && GraphScope(node) == scope);
        }

        private void LinkInformation(CaseNode source, Datum item, Vector2? location)
        {
            if (IsStandaloneGraph) return;
            string scope = GraphScope(source);
            CaseNode info = InformationNode(source, item.id);
            if (info != null && (source == null || document.links.Any(link => link?.from == source.id && link.to == info.id)))
            {
                SelectNode(info);
                return;
            }
            Change("Link case discovery", () =>
            {
                if (info == null)
                {
                    Vector2 at = FreePosition(location ?? (source == null ? GraphPoint(canvasSize * 0.5f) : NextColumn(source)), CaseNodeKind.Information, scope);
                    info = new CaseNode { id = NewId("info"), kind = CaseNodeKind.Information, title = item.label, phase = source?.phase ?? "",
                        informationId = item.id, conversationId = scope, x = at.x, y = at.y };
                    CodeCaseConversationGraph.SetScope(info, scope);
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
            string scope = GraphScope(source);
            at = FreePosition(at, CaseNodeKind.Command, scope);
            var grant = new CaseNode
            {
                id = NewId("grant"), kind = CaseNodeKind.Command, conversationId = scope, phase = source.phase,
                title = target.label + " · " + template.NameFor(CommandLocale.Korean), x = at.x, y = at.y,
                command = new CaseCommand { targetId = target.id, templateKey = template.Key, code = template.Code,
                    dispatchToThread = template.DispatchToThread, minutes = (float)template.Minutes }
            };
            CodeCaseConversationGraph.SetScope(grant, scope);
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

        private Vector2 NextColumn(CaseNode source, string ownerId = null) =>
            GraphNodePosition(source, ownerId) + new Vector2(GraphNodeSize(source).x + 76, 0);

        private Vector2 FreePosition(Vector2 at, CaseNodeKind kind = CaseNodeKind.Command, string ownerId = null)
        {
            ownerId ??= GraphScope(null);
            CaseNode[] occupied = NodesInScope(ownerId).Concat(ExitsInScope(ownerId).Select(exit => exit.Layout)).ToArray();
            var dimensions = CodeCaseGraphLayout.DefaultSize(kind);
            Vector2 size = new Vector2(dimensions.Width, dimensions.Height);
            while (true)
            {
                Rect candidate = new Rect(at, size);
                CaseNode[] collisions = occupied.Where(node =>
                    new Rect(GraphNodePosition(node, ownerId), GraphNodeSize(node) + new Vector2(12, 14)).Overlaps(candidate)).ToArray();
                if (collisions.Length == 0) return at;
                at.y = Mathf.Max(at.y + 24f, collisions.Max(node => GraphNodePosition(node, ownerId).y + GraphNodeSize(node).y + 24f));
            }
        }

        private void CreateCall(CaseNode grant, string[] arguments, Vector2 at, int priority = 0)
        {
            string scope = GraphScope(grant);
            at = FreePosition(at, CaseNodeKind.Response, scope);
            var node = new CaseNode
            {
                id = NewId("response"), kind = CaseNodeKind.Response, conversationId = scope, x = at.x, y = at.y, priority = priority,
                title = priority == 0 ? "실행 내용" : "조건부 실행 내용", phase = grant.phase,
                response = new CaseResponse { argumentIds = arguments.ToArray() }
            };
            CodeCaseConversationGraph.SetScope(node, scope);
            Change("Add case call", () =>
            {
                document.nodes.Add(node);
                document.links.Add(new CaseLink { from = grant.id, to = node.id });
                if (!UsesActionFlow)
                    foreach (string id in arguments.Distinct(StringComparer.Ordinal))
                        if (InformationNode(grant, id) is CaseNode info)
                            document.links.Add(new CaseLink { from = info.id, to = node.id });
            });
            SelectNode(node);
        }

        private bool CanSendNewCommandToParent(CaseNode source) => !IsStandaloneGraph && InsideConversation &&
            source != null && GraphScope(source) == openConversationId;

        private void CreateCommandBranch(CaseNode source, CaseCommand command, Vector2 at, bool toParent = false) =>
            CreateCommandBranch(new[] { source }, command, at, toParent);

        private void CreateCommandBranch(IReadOnlyList<CaseNode> sources, CaseCommand command, Vector2 at, bool toParent = false)
        {
            if (sources.Count == 0) return;
            string scope = GraphScope(sources[0]);
            if (sources.Any(source => GraphScope(source) != scope))
            { SetStatus("같은 그래프 안의 자료를 연결하세요.", MessageType.Warning); return; }
            if (toParent)
            {
                if (!sources.All(CanSendNewCommandToParent)) return;
                at = NextColumn(Node(scope), "");
                scope = "";
            }
            at = FreePosition(at, CaseNodeKind.Command, scope);
            var trigger = new CaseNode { id = NewId("command"), kind = CaseNodeKind.Command, command = command, phase = sources[0].phase,
                conversationId = scope, title = CallCaption(command, command.argumentIds), x = at.x, y = at.y };
            Vector2 next = FreePosition(NextColumn(trigger, scope), CaseNodeKind.Response, scope);
            var response = new CaseNode { id = NewId("response"), kind = CaseNodeKind.Response, phase = trigger.phase,
                conversationId = scope, title = "명령 응답", x = next.x, y = next.y };
            CodeCaseConversationGraph.SetScope(trigger, scope);
            CodeCaseConversationGraph.SetScope(response, scope);
            if (toParent) trigger.parentExitFrom = openConversationId;
            Change("Connect command response", () =>
            {
                document.nodes.Add(trigger);
                document.nodes.Add(response);
                foreach (CaseNode source in sources)
                    document.links.Add(new CaseLink { from = source.id, to = trigger.id });
                document.links.Add(new CaseLink { from = trigger.id, to = response.id });
            });
            SelectNode(response);
            if (toParent) SetStatus("자료의 해금 조건을 유지하고 명령 응답을 상위 그래프에 연결했습니다.");
        }

        private CaseNode CommandForParentSend(CaseNode node)
        {
            if (!CanSendNewCommandToParent(node)) return null;
            CaseNode command = node.kind == CaseNodeKind.Command ? node :
                node.kind == CaseNodeKind.Response ? BranchPlan.Grant(node) : null;
            return CanSendNewCommandToParent(command) ? command : null;
        }

        private bool CanSendExistingCommand(CaseNode node) => CommandForParentSend(node) != null;

        private void SendCommandToParent(CaseNode source)
        {
            CaseNode command = CommandForParentSend(source);
            if (command == null) return;
            string owner = openConversationId;
            string[] commands = selectedNodes.Contains(source.id) ?
                selectedNodes.Select(Node).Select(CommandForParentSend).Where(node => node != null).Select(node => node.id).Distinct().ToArray() :
                new[] { command.id };
            Guard(() =>
            {
                CaseNode[] moved = null;
                Change("Send investigation branch to parent", () =>
                    moved = CodeCaseConversationGraph.SendToParent(document, owner, commands));
                SelectNode(source);
                SetStatus(moved.Length + "개 조사 노드를 상위 그래프로 보냈습니다. 기존 연결과 해금 조건을 유지합니다.");
            });
        }

        private IEnumerable<CaseCommand> CommandsFrom(CaseNode source) => BranchPlan.UnlockedCommands(source);

        private void DrawUnlockedCommands(CaseNode source)
        {
            var commands = CommandsFrom(source).Skip(branchPage * BranchPageSize).Take(BranchPageSize + 1).ToArray();
            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("자료로 열리는 명령", EditorStyles.boldLabel);
            bool canSend = CanSendNewCommandToParent(source);
            CaseNode[] triggers = BranchPlan.Children(source).Where(child => child.kind == CaseNodeKind.Command &&
                (GraphScope(child) == GraphScope(source) || canSend && CodeCaseConversationGraph.ExplicitParent(child))).ToArray();
            foreach (CaseNode trigger in triggers)
                if (GUILayout.Button((GraphScope(trigger) == GraphScope(source) ? "→ " : "↗ 상위 · ") + trigger.DisplayName, WrappedButton))
                    SelectNode(trigger);
            foreach (CaseCommand command in commands.Take(BranchPageSize))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("+ " + CallCaption(command, command.argumentIds), WrappedButton,
                        GUILayout.MinWidth(0), GUILayout.ExpandWidth(true)))
                        CreateCommandBranch(source, command, NextColumn(source));
                    if (canSend && GUILayout.Button(new GUIContent("↗ 상위", "이 명령과 응답을 상위 그래프로 보내기"), GUILayout.Width(58)))
                        CreateCommandBranch(source, command, NextColumn(source), toParent: true);
                }
            }
            if (commands.Length == 0 && branchPage == 0 && triggers.Length == 0)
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

    }
}
