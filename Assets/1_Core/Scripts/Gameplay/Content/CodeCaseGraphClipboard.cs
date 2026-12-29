using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;
using UnityEngine;

namespace Codetective.Gameplay
{
    [Serializable]
    public sealed class CaseGraphClipboardData
    {
        public string format = CodeCaseGraphClipboard.Format;
        public int version = CodeCaseGraphClipboard.CurrentVersion;
        public int caseVersion = CodeCaseDocument.CurrentVersion;
        public string sourceCaseId = "";
        public CaseNode[] nodes = Array.Empty<CaseNode>();
        public CaseLink[] links = Array.Empty<CaseLink>();
        public CaseObject[] objects = Array.Empty<CaseObject>();
        public TextTranslation[] translations = Array.Empty<TextTranslation>();
        public string[] externalObjectIds = Array.Empty<string>();
    }

    /// <summary>A prepared, non-destructive paste. Nothing changes in the authoring
    /// document until the editor applies the complete plan as one undo operation.</summary>
    public sealed class CaseGraphPaste
    {
        private readonly CodeCaseDocument destination;
        private bool applied;
        public CaseNode[] Nodes { get; }
        public CaseLink[] Links { get; }
        public CaseObject[] Objects { get; }
        public TextTranslation[] Translations { get; }
        public bool ReusedEntryMail { get; }
        public int ReusedCommands { get; }
        public int SkippedPrerequisiteLinks { get; }
        public string[] MissingObjectIds { get; }

        internal CaseGraphPaste(CodeCaseDocument destination, CaseNode[] nodes, CaseLink[] links, CaseObject[] objects, TextTranslation[] translations,
            bool reusedEntryMail, int reusedCommands, int skippedPrerequisiteLinks, string[] missingObjectIds)
        {
            this.destination = destination;
            Nodes = nodes; Links = links; Objects = objects; Translations = translations;
            ReusedEntryMail = reusedEntryMail; ReusedCommands = reusedCommands;
            SkippedPrerequisiteLinks = skippedPrerequisiteLinks; MissingObjectIds = missingObjectIds;
        }

        public void Apply(CodeCaseDocument document)
        {
            if (applied || !ReferenceEquals(document, destination))
                throw new CommandException("이 붙여넣기 작업은 이미 사용했거나 다른 케이스에서 준비했습니다.");
            applied = true;
            document.objects.AddRange(Objects);
            document.translations = (document.translations ?? Array.Empty<TextTranslation>()).Concat(Translations).ToArray();
            document.nodes.AddRange(Nodes);
            document.links.AddRange(Links);
            CodeCaseReportGraph.NormalizeOrder(document);
        }
    }

    /// <summary>Text clipboard format for graph fragments, independent of an open
    /// editor instance or Unity object instance IDs. Case-level settings are not copied.</summary>
    public static class CodeCaseGraphClipboard
    {
        public const string Format = "codetective.case-graph";
        public const int CurrentVersion = 1;

        public static string Copy(CodeCaseDocument document, IEnumerable<string> selectedIds)
        {
            var selection = new HashSet<string>(CodeCaseConversationGraph.ExpandSelection(document, selectedIds), StringComparer.Ordinal);
            var owners = CodeCaseConversationGraph.Owners(document);
            CaseNode[] nodes = document.nodes.Where(node => node != null && selection.Contains(node.id)).Select(node =>
            {
                if (!CodeCaseConversationGraph.CanBeMember(node.kind)) return node;
                CaseNode copy = JsonUtility.FromJson<CaseNode>(JsonUtility.ToJson(node));
                copy.conversationId = owners.TryGetValue(node.id, out string owner) && selection.Contains(owner) ? owner : "";
                if (!selection.Contains(copy.parentExitFrom ?? "")) copy.parentExitFrom = "";
                if (copy.kind == CaseNodeKind.Dialogue && CodeCaseConversationGraph.HasStep(copy))
                {
                    copy.dialogueStep.nextStepId = "";
                    foreach (TerminalAnswer answer in copy.dialogueStep.answers ?? Array.Empty<TerminalAnswer>())
                        if (!string.IsNullOrEmpty(answer.nextStepId) && !selection.Contains(answer.nextStepId))
                        { answer.nextStepId = ""; answer.endConversation = true; }
                }
                return copy;
            }).ToArray();
            if (nodes.Length == 0) throw new CommandException("복사할 그래프 노드를 선택하세요.");
            var ids = new HashSet<string>(nodes.Select(node => node.id), StringComparer.Ordinal);
            var dependencies = new CaseGraphDependencies(nodes, document.objects, document.translations ?? Array.Empty<TextTranslation>());
            CaseObject[] objects = document.objects.Where(item => item != null && dependencies.Ids.Contains(item.id)).ToArray();
            var fragment = new CaseGraphClipboardData
            {
                caseVersion = document.version, sourceCaseId = document.id,
                nodes = nodes, links = document.links.Where(link => link != null && ids.Contains(link.from) && ids.Contains(link.to)).ToArray(),
                objects = objects,
                translations = (document.translations ?? Array.Empty<TextTranslation>()).Where(row => row != null && dependencies.Keys.Contains(row.key)).ToArray(),
                externalObjectIds = dependencies.Ids.Except(objects.Select(item => item.id), StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray()
            };
            return JsonUtility.ToJson(fragment, true);
        }

        public static bool IsGraphText(string value) => !string.IsNullOrWhiteSpace(value) &&
            value.TrimStart().StartsWith("{", StringComparison.Ordinal) &&
            value.IndexOf("\"" + Format + "\"", StringComparison.Ordinal) >= 0;

        public static CaseGraphClipboardData Read(string value)
        {
            if (!IsGraphText(value)) throw new CommandException("클립보드에 케이스 그래프 JSON이 없습니다.");
            var fragment = new CaseGraphClipboardData { format = "", version = 0, caseVersion = 0 };
            try { JsonUtility.FromJsonOverwrite(value, fragment); }
            catch (Exception error) { throw new CommandException("그래프 JSON을 읽을 수 없습니다. " + error.Message); }
            if (fragment.format != Format || fragment.version != CurrentVersion || !CodeCaseDocument.SupportsVersion(fragment.caseVersion))
                throw new CommandException("지원하지 않는 케이스 그래프 클립보드 형식입니다.");
            fragment.nodes ??= Array.Empty<CaseNode>();
            fragment.links ??= Array.Empty<CaseLink>();
            fragment.objects ??= Array.Empty<CaseObject>();
            fragment.translations ??= Array.Empty<TextTranslation>();
            if (fragment.nodes.Length == 0) throw new CommandException("복사된 그래프에 노드가 없습니다.");
            RequireUnique(fragment.nodes.Select(node => node?.id), "노드");
            RequireUnique(fragment.objects.Select(item => item?.id), "자료");
            if (fragment.nodes.Count(node => node.kind == CaseNodeKind.Mail) > 1)
                throw new CommandException("시작 메일은 하나만 둘 수 있습니다.");
            foreach (CaseNode node in fragment.nodes)
            {
                if (!Enum.IsDefined(typeof(CaseNodeKind), node.kind) || !CodeCaseGraphLayout.ValidPosition(node))
                    throw new CommandException("복사된 노드의 종류 또는 위치가 유효하지 않습니다.");
                if (fragment.caseVersion == 1 && node.kind >= CaseNodeKind.MailChoice)
                    throw new CommandException("메일 선택지와 대화는 새 케이스 형식이 필요합니다.");
                Normalize(node);
            }
            RequireUnique(fragment.nodes.Where(node => node.kind == CaseNodeKind.Report).Select(node => node.reportPage?.id), "답안 페이지");
            var nodes = fragment.nodes.ToDictionary(node => node.id, StringComparer.Ordinal);
            var links = new HashSet<(string, string)>();
            foreach (CaseLink link in fragment.links)
                if (link?.from == null || link.to == null || !nodes.TryGetValue(link.from, out CaseNode from) ||
                    !nodes.TryGetValue(link.to, out CaseNode to) || !CodeCaseCompiler.CanConnect(from, to) || !links.Add((link.from, link.to)))
                    throw new CommandException("복사된 그래프에 유효하지 않거나 중복된 연결이 있습니다.");
            foreach (var incoming in fragment.links.GroupBy(link => link.to))
            {
                CaseNode target = nodes[incoming.Key];
                if ((target.kind == CaseNodeKind.MailChoice || target.kind == CaseNodeKind.Conversation) && incoming.Count() > 1 ||
                    target.kind == CaseNodeKind.Response && incoming.Count(link => nodes[link.from].kind == CaseNodeKind.Command) > 1)
                    throw new CommandException("복사된 그래프에 여러 개의 연결을 받을 수 없는 노드가 있습니다.");
            }
            foreach (var outgoing in fragment.links.GroupBy(link => link.from))
            {
                CaseNode producer = nodes[outgoing.Key];
                if (producer.kind == CaseNodeKind.MailChoice && outgoing.Count(link => nodes[link.to].kind == CaseNodeKind.Conversation) > 1 ||
                    (producer.kind == CaseNodeKind.Conversation || producer.kind == CaseNodeKind.Dialogue) &&
                    outgoing.Count(link => nodes[link.to].kind == CaseNodeKind.Dialogue) > 1)
                    throw new CommandException("복사된 대화의 다음 진행 노드가 중복되어 있습니다.");
            }
            foreach (CaseObject item in fragment.objects)
            {
                if (string.IsNullOrWhiteSpace(item.schema)) throw new CommandException("복사된 자료의 자료형이 비어 있습니다.");
                item.fields ??= Array.Empty<CaseField>();
                item.names ??= Array.Empty<LocalizedCommandName>();
                if (item.names.Any(name => name == null) || item.fields.Any(field => field == null || string.IsNullOrEmpty(field.code) || field.value == null))
                    throw new CommandException("복사된 자료의 속성이 유효하지 않습니다.");
            }
            var locales = new HashSet<(string, string)>();
            foreach (TextTranslation row in fragment.translations)
                if (row == null || string.IsNullOrWhiteSpace(row.key) || row.text == null || !locales.Add(TranslationIdentity(row)))
                    throw new CommandException("복사된 번역 문구의 키 또는 언어가 유효하지 않습니다.");
            // Older clipboard JSON can contain investigation branches without
            // their owner IDs. Recover membership only from the copied graph,
            // never from node IDs in the original document.
            var owners = CodeCaseConversationGraph.Owners(new CodeCaseDocument
            {
                nodes = fragment.nodes.ToList(), links = fragment.links.ToList()
            });
            foreach (CaseNode node in fragment.nodes)
                node.conversationId = owners.TryGetValue(node.id, out string owner) ? owner : "";
            return fragment;
        }

        public static CaseGraphPaste PreparePaste(CodeCaseDocument destination, string json, float x, float y,
            IEnumerable<string> sharedObjectIds = null, string conversationOwnerId = null)
        {
            CaseGraphClipboardData fragment = Read(json);
            if (fragment.caseVersion != destination.version)
                throw new CommandException("다른 버전의 케이스 그래프입니다. 케이스 파일 형식을 먼저 일치시켜 주세요.");
            if (!string.IsNullOrEmpty(conversationOwnerId) && (!destination.nodes.Any(node => node?.kind == CaseNodeKind.Conversation && node.id == conversationOwnerId) ||
                fragment.nodes.Any(node => !CodeCaseConversationGraph.CanBeMember(node.kind))))
                throw new CommandException("메일과 대화 블럭 자체는 상위 그래프에 붙여넣으세요.");
            if (!Finite(x) || !Finite(y)) throw new CommandException("붙여넣을 그래프 위치가 유효하지 않습니다.");

            bool sameCase = !string.IsNullOrEmpty(fragment.sourceCaseId) && fragment.sourceCaseId == destination.id;
            var localIds = new HashSet<string>(destination.objects.Where(item => item != null).Select(item => item.id), StringComparer.Ordinal);
            var available = new HashSet<string>(localIds, StringComparer.Ordinal);
            available.UnionWith(sharedObjectIds ?? Array.Empty<string>());
            var reservedObjects = new HashSet<string>(available, StringComparer.Ordinal);
            var objectMap = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!sameCase) reservedObjects.UnionWith(fragment.objects.Select(item => item.id));
            foreach (CaseObject item in fragment.objects)
                objectMap.Add(item.id, sameCase && (localIds.Contains(item.id) || reservedObjects.Add(item.id)) ? item.id :
                    FreshId("data", reservedObjects));
            string ObjectId(string id) => Remap(objectMap, id);

            CaseNode entry = destination.EntryMail;
            var destinationOwners = CodeCaseConversationGraph.Owners(destination);
            var existingCommands = new Dictionary<(string, string, string), CaseNode>();
            bool hasMailGraph = entry != null || fragment.nodes.Any(node => node.kind == CaseNodeKind.Mail);
            if (hasMailGraph)
                foreach (CaseNode node in destination.nodes.Where(node => BoundCommand(node)))
                    foreach (var direction in node.CommandDirections())
                        existingCommands.TryAdd(CommandIdentity(direction, destination.UsesActionFlow), node);

            // The root and a fully bound command are unique in a case. They can
            // serve as anchors for a pasted branch, but are never overwritten.
            var anchors = new Dictionary<string, CaseNode>(StringComparer.Ordinal);
            var signatures = new HashSet<(string, string, string)>();
            foreach (CaseNode node in fragment.nodes)
            {
                if (node.kind == CaseNodeKind.Mail && entry != null) anchors.Add(node.id, entry);
                if (!hasMailGraph || !BoundCommand(node)) continue;
                var key = CommandIdentity(node, destination.UsesActionFlow, ObjectId);
                foreach (var direction in node.CommandDirections())
                {
                    var identity = CommandIdentity(direction, destination.UsesActionFlow, ObjectId);
                    if (!signatures.Add(identity)) throw new CommandException("복사된 그래프에 같은 자료 조합의 명령이 중복되어 있습니다.");
                    if (existingCommands.TryGetValue(identity, out var previous) &&
                        (previous.command.unordered != node.command.unordered || CommandIdentity(previous, destination.UsesActionFlow) != key))
                        throw new CommandException("입력 순서나 방향이 다른 대조 명령이 이미 있습니다. 기존 명령에서 응답을 추가하세요.");
                }
                if (existingCommands.TryGetValue(key, out CaseNode existing))
                {
                    string existingOwner = destinationOwners.TryGetValue(existing.id, out string owner) ? owner : "";
                    // A copied block gets a new ID. Reusing a command from a
                    // different scope would leave its responses wired outside
                    // the pasted block and silently change the branch's meaning.
                    if (!string.IsNullOrEmpty(node.conversationId) || existingOwner != (conversationOwnerId ?? ""))
                        throw new CommandException("같은 명령이 다른 그래프에 있습니다. 기존 명령 노드에서 응답을 추가하세요. " + node.DisplayName);
                    anchors.Add(node.id, existing);
                }
            }

            CaseNode[] newNodes = fragment.nodes.Where(node => !anchors.ContainsKey(node.id)).ToArray();
            var nodeIds = new HashSet<string>(destination.nodes.Where(node => node != null).Select(node => node.id), StringComparer.Ordinal);
            nodeIds.UnionWith(fragment.nodes.Select(node => node.id));
            var nodeMap = fragment.nodes.ToDictionary(node => node.id,
                node => anchors.TryGetValue(node.id, out CaseNode anchor) ? anchor.id : FreshId("node", nodeIds), StringComparer.Ordinal);
            bool reusedEntry = anchors.Values.Any(node => node.kind == CaseNodeKind.Mail);
            int reusedCommands = anchors.Values.Count(node => node.kind == CaseNodeKind.Command);

            // Import only dependencies used by the newly pasted nodes. Same-case
            // references retain their current objects rather than restoring old field values.
            CaseObject[] importable = fragment.objects.Where(item => !localIds.Contains(ObjectId(item.id))).ToArray();
            var currentTranslations = destination.translations ?? Array.Empty<TextTranslation>();
            var existingLocales = new HashSet<(string, string)>(currentTranslations.Where(row => row != null &&
                !string.IsNullOrWhiteSpace(row.key) && !string.IsNullOrWhiteSpace(row.language)).Select(row =>
                (row.key, row.language.Trim().Replace('_', '-').ToLowerInvariant())));
            TextTranslation[] importableText = fragment.translations.Where(row => !sameCase || !existingLocales.Contains(TranslationIdentity(row))).ToArray();
            var dependencies = new CaseGraphDependencies(newNodes, importable, importableText);
            CaseObject[] newObjects = importable.Where(item => dependencies.Ids.Contains(item.id)).ToArray();
            TextTranslation[] newText = importableText.Where(row => dependencies.Keys.Contains(row.key)).ToArray();
            var textMap = new Dictionary<string, string>(StringComparer.Ordinal);
            var reservedKeys = new HashSet<string>(currentTranslations.Where(row => row != null).Select(row => row.key), StringComparer.Ordinal);
            foreach (string key in newText.Select(row => row.key).Distinct(StringComparer.Ordinal))
                textMap[key] = sameCase ? key : FreshKey("case." + destination.id + ".copy." + key, reservedKeys);

            CaseNode[] reportCopies = newNodes.Where(node => node.kind == CaseNodeKind.Report).OrderBy(node => node.reportOrder).ToArray();
            if (reportCopies.Length > 0 && destination.report?.Enabled == true)
                throw new CommandException("기존 보고서 페이지를 답안 노드로 변환한 뒤 붙여넣으세요.");
            CaseNode[] existingReports = CodeCaseReportGraph.OrderedNodes(destination);
            CaseReportPage[] allPages = existingReports.Concat(reportCopies).Select(node => node.reportPage).Where(page => page != null).ToArray();
            var reservedPages = new HashSet<string>(allPages.Select(page => page.id), StringComparer.Ordinal);
            var reservedQuestions = new HashSet<string>(allPages.SelectMany(page => page.questions ?? Array.Empty<CaseReportQuestion>()).Where(q => q != null).Select(q => q.id), StringComparer.Ordinal);
            var reservedSlots = new HashSet<string>(allPages.SelectMany(page => page.questions ?? Array.Empty<CaseReportQuestion>())
                .Where(q => q != null).SelectMany(q => q.slots ?? Array.Empty<CaseReportSlot>()).Where(slot => slot != null).Select(slot => slot.id), StringComparer.Ordinal);
            var reportPageMap = reportCopies.ToDictionary(node => node.reportPage.id, node => FreshId("page", reservedPages), StringComparer.Ordinal);
            int nextOrder = existingReports.Select(node => node.reportOrder).DefaultIfEmpty(0).Max();
            foreach (CaseNode report in reportCopies)
            {
                report.reportOrder = ++nextOrder;
                report.reportPage.id = reportPageMap[report.reportPage.id];
                foreach (CaseReportQuestion question in report.reportPage.questions)
                {
                    question.id = FreshId("question", reservedQuestions);
                    foreach (CaseReportSlot slot in question.slots) slot.id = FreshId("slot", reservedSlots);
                }
                // These fields are derived from the pasted graph's wires.
                report.reportPage.start = new StoryCondition();
                report.reportPage.discoveries = Array.Empty<string>();
                report.reportPage.reports = Array.Empty<ObservationDefinition>();
            }

            var signalMap = new Dictionary<string, string>(StringComparer.Ordinal);
            bool includesRoot = fragment.nodes.Any(node => node.kind == CaseNodeKind.Mail);
            foreach (CaseNode node in fragment.nodes)
            {
                if (node.kind == CaseNodeKind.Response)
                    signalMap[CodeCaseCompiler.ReportFlag(fragment.sourceCaseId, node.id)] = CodeCaseCompiler.ReportFlag(destination.id, nodeMap[node.id]);
                if (node.kind == CaseNodeKind.Conversation)
                {
                    signalMap[CodeCaseCompiler.ConversationCompletedFlag(fragment.sourceCaseId, node.id)] = CodeCaseCompiler.ConversationCompletedFlag(destination.id, nodeMap[node.id]);
                    signalMap[CodeCaseCompiler.ConversationCancelledFlag(fragment.sourceCaseId, node.id)] = CodeCaseCompiler.ConversationCancelledFlag(destination.id, nodeMap[node.id]);
                }
                if (node.kind == CaseNodeKind.Dialogue)
                    signalMap["case." + fragment.sourceCaseId + ".dialogue." + node.id] = "case." + destination.id + ".dialogue." + nodeMap[node.id];
            }
            var visitor = new CaseGraphReferences(ObjectId, key => Remap(textMap, key), true,
                signal => Remap(signalMap, signal), check =>
                {
                    if (check.kind == CaseCheckKind.ReportPageSubmitted && check.subject == fragment.sourceCaseId &&
                        reportPageMap.TryGetValue(check.field ?? "", out string mappedPage))
                    {
                        check.subject = destination.id; check.field = mappedPage; return;
                    }
                    if (check.subject != CodeCaseCompiler.MailId(fragment.sourceCaseId)) return;
                    if (check.kind == CaseCheckKind.MailChoice && nodeMap.TryGetValue(check.field ?? "", out string mappedChoice))
                    {
                        check.subject = CodeCaseCompiler.MailId(destination.id);
                        check.field = mappedChoice;
                    }
                    else if (check.kind == CaseCheckKind.MailRead && includesRoot)
                        check.subject = CodeCaseCompiler.MailId(destination.id);
                });
            foreach (CaseNode node in newNodes)
            {
                visitor.Visit(node);
                if (CodeCaseConversationGraph.CanBeMember(node.kind))
                    CodeCaseConversationGraph.SetScope(node,
                        !string.IsNullOrEmpty(node.conversationId) && nodeMap.TryGetValue(node.conversationId, out string owner) ?
                            owner : conversationOwnerId ?? "");
                node.parentExitFrom = CodeCaseConversationGraph.ExplicitParent(node) && !string.IsNullOrEmpty(node.parentExitFrom) &&
                    nodeMap.TryGetValue(node.parentExitFrom, out string exitRoot) ? exitRoot : "";
                if (node.kind == CaseNodeKind.Dialogue)
                {
                    if (!CodeCaseConversationGraph.HasStep(node)) node.dialogueStep = CodeCaseConversationGraph.Step(node);
                    TerminalConversationStep step = node.dialogueStep;
                    step.id = nodeMap[node.id];
                    step.previousIds = Array.Empty<string>();
                    step.nextStepId = "";
                    foreach (TerminalAnswer answer in step.answers)
                        if (!string.IsNullOrEmpty(answer.nextStepId))
                        {
                            if (nodeMap.TryGetValue(answer.nextStepId, out string next)) answer.nextStepId = next;
                            else { answer.nextStepId = ""; answer.endConversation = true; }
                        }
                }
                node.id = nodeMap[node.id];
            }
            foreach (CaseObject item in newObjects) { visitor.Visit(item); item.id = ObjectId(item.id); }
            foreach (TextTranslation row in newText) visitor.Visit(row);

            var newLinks = new List<CaseLink>();
            var usedLinks = new HashSet<(string, string)>(destination.links.Where(link => link != null).Select(link => (link.from, link.to)));
            int skippedPrerequisites = 0;
            foreach (CaseLink link in fragment.links)
            {
                // Adding a new AND prerequisite to an existing command would
                // change its unlock rules. Keep those existing inputs untouched.
                if (anchors.TryGetValue(link.to, out CaseNode anchor) && anchor.kind == CaseNodeKind.Command)
                { skippedPrerequisites++; continue; }
                var edge = (nodeMap[link.from], nodeMap[link.to]);
                if (edge.Item1 != edge.Item2 && usedLinks.Add(edge))
                    newLinks.Add(new CaseLink { from = edge.Item1, to = edge.Item2 });
            }

            CaseNode[] visible = string.IsNullOrEmpty(conversationOwnerId) ?
                newNodes.Where(node => string.IsNullOrEmpty(node.conversationId)).ToArray() : newNodes;
            IEnumerable<CaseNode> occupied = string.IsNullOrEmpty(conversationOwnerId) ?
                destination.nodes.Where(node => node != null && !destinationOwners.ContainsKey(node.id)) :
                destination.nodes.Where(node => node != null && (node.id == conversationOwnerId ||
                    destinationOwners.TryGetValue(node.id, out string owner) && owner == conversationOwnerId));
            CodeCaseGraphLayout.PlaceGroup(newNodes, visible, occupied, x, y, conversationOwnerId ?? "");
            available.UnionWith(newObjects.Select(item => item.id));
            string[] missing = dependencies.Ids.Select(ObjectId).Where(id => !available.Contains(id))
                .Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            return new CaseGraphPaste(destination, newNodes, newLinks.ToArray(), newObjects, newText, reusedEntry, reusedCommands, skippedPrerequisites, missing);
        }

        private static bool BoundCommand(CaseNode node) => node?.kind == CaseNodeKind.Command &&
            !string.IsNullOrEmpty(node.command?.targetId) && !string.IsNullOrEmpty(node.command.templateKey);

        private static (string, string, string) CommandIdentity(CaseNode node, bool actionFlow, Func<string, string> map = null)
        {
            string Id(string id) => map == null ? id : map(id);
            return (Id(node.command.targetId), node.command.templateKey,
                actionFlow ? string.Join("\n", (node.command.argumentIds ?? Array.Empty<string>()).Select(Id)) : "");
        }

        private static void RequireUnique(IEnumerable<string> ids, string kind)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in ids)
                if (!CommandParser.IsIdentifier(id) || !seen.Add(id))
                    throw new CommandException("복사된 " + kind + " ID가 비어 있거나 중복되어 있습니다.");
        }

        private static string FreshId(string prefix, HashSet<string> reserved)
        {
            string id;
            do { id = prefix + "_" + Guid.NewGuid().ToString("N"); } while (!reserved.Add(id));
            return id;
        }

        private static string FreshKey(string proposed, HashSet<string> reserved)
        {
            string key = proposed;
            for (int suffix = 2; !reserved.Add(key); suffix++) key = proposed + "." + suffix;
            return key;
        }

        private static string Remap(Dictionary<string, string> map, string id) =>
            id != null && map.TryGetValue(id, out string mapped) ? mapped : id;

        private static (string, string) TranslationIdentity(TextTranslation row) => (row.key, ContentTextCatalog.Locale(row.language));

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static void Normalize(CaseNode node)
        {
            node.title ??= ""; node.titleKey ??= "";
            node.informationId ??= ""; node.informationFields ??= Array.Empty<string>(); node.contactId ??= "";
            node.mail ??= new CaseMail(); node.mail.body ??= ""; node.mail.sender ??= ""; node.mail.subject ??= "";
            node.dialogue ??= new TerminalDialogueLine(); node.dialogue.text ??= ""; node.dialogue.speaker ??= "";
            node.conversationId ??= "";
            node.parentExitFrom ??= "";
            node.consultationLine ??= new ConsultationLine();
            node.consultationLine.responses ??= Array.Empty<string>();
            if (node.conversationSettings?.version != 1) node.conversationSettings = new CaseConversationSettings();
            if (CodeCaseConversationGraph.HasStep(node))
            {
                TerminalConversationStep step = node.dialogueStep;
                step.lines ??= Array.Empty<TerminalDialogueLine>(); step.answers ??= Array.Empty<TerminalAnswer>();
                step.goal ??= new TerminalCommandGoal(); step.discoveries ??= Array.Empty<string>();
                step.reports ??= Array.Empty<ObservationDefinition>(); step.onComplete ??= new StoryEffects();
                if (step.lines.Any(line => line == null) || step.answers.Any(answer => answer == null) ||
                    step.reports.Any(report => report?.value == null))
                    throw new CommandException("복사된 대화 단계가 유효하지 않습니다.");
                NormalizeEffects(step.onComplete);
                foreach (TerminalAnswer answer in step.answers)
                {
                    answer.reply ??= Array.Empty<TerminalDialogueLine>();
                    answer.effects ??= new StoryEffects();
                    if (answer.reply.Any(line => line == null)) throw new CommandException("복사된 답변 대사가 유효하지 않습니다.");
                    NormalizeEffects(answer.effects);
                }
            }
            if (node.consultationNode && node.kind == CaseNodeKind.Dialogue &&
                (!CodeCaseConversationGraph.HasStep(node) || node.dialogueStep.lines.Length != 1 ||
                    node.dialogueStep.answers.Length != node.consultationLine.ResponseCount))
                throw new CommandException("복사된 상담 대사와 응답 분기가 유효하지 않습니다.");
            node.command ??= new CaseCommand(); node.command.targetId ??= ""; node.command.code ??= ""; node.command.templateKey ??= "";
            node.command.argumentIds ??= Array.Empty<string>(); node.command.names ??= Array.Empty<LocalizedCommandName>();
            node.command.parameters ??= Array.Empty<OperationInput>();
            node.response ??= new CaseResponse(); node.response.result ??= Datum.Empty;
            node.response.argumentIds ??= Array.Empty<string>(); node.response.discoveries ??= Array.Empty<string>();
            node.response.reports ??= Array.Empty<ObservationDefinition>(); node.response.writes ??= Array.Empty<OperationFieldWrite>();
            node.response.memberChanges ??= Array.Empty<MemberToggle>();
            node.response.onExecute ??= new StoryEffects(); node.response.onReport ??= new StoryEffects();
            node.condition ??= new CaseCheck(); node.condition.expected ??= Datum.Empty; node.condition.inputs ??= Array.Empty<int>();
            node.outcome ??= new StoryEffects();
            if (node.kind == CaseNodeKind.Report)
            {
                if (node.reportPage == null || !CommandParser.IsIdentifier(node.reportPage.id))
                    throw new CommandException("복사된 답안 페이지가 유효하지 않습니다.");
                node.reportPage.questions ??= Array.Empty<CaseReportQuestion>();
                foreach (CaseReportQuestion question in node.reportPage.questions)
                {
                    if (question == null) throw new CommandException("복사된 답안 질문이 비어 있습니다.");
                    question.slots ??= Array.Empty<CaseReportSlot>();
                    foreach (CaseReportSlot slot in question.slots)
                    {
                        if (slot == null) throw new CommandException("복사된 답안 제출칸이 비어 있습니다.");
                        slot.alternatives ??= Array.Empty<CaseReportAnswer>();
                        foreach (CaseReportAnswer answer in slot.alternatives)
                        {
                            if (answer == null) throw new CommandException("복사된 인정 자료가 비어 있습니다.");
                            answer.fields ??= Array.Empty<CaseReportField>();
                            if (answer.fields.Any(field => field == null)) throw new CommandException("복사된 답안 속성이 비어 있습니다.");
                        }
                    }
                }
            }
            if (node.kind == CaseNodeKind.Command && (node.command.names.Any(name => name == null) ||
                node.command.parameters.Any(parameter => parameter == null)) ||
                node.kind == CaseNodeKind.Response && (node.response.reports.Any(report => report?.value == null) ||
                node.response.writes.Any(field => field?.Value == null) || node.response.memberChanges.Any(change => change == null)) ||
                node.kind == CaseNodeKind.Condition && !Enum.IsDefined(typeof(CaseCheckKind), node.condition.kind))
                throw new CommandException("복사된 노드의 세부 데이터가 유효하지 않습니다.");
            node.conversationSettings.onComplete ??= new StoryEffects();
            node.conversationSettings.onCancel ??= new StoryEffects();
            NormalizeEffects(node.conversationSettings.onComplete); NormalizeEffects(node.conversationSettings.onCancel);
            NormalizeEffects(node.outcome);
            NormalizeEffects(node.response.onExecute);
            NormalizeEffects(node.response.onReport);
        }

        private static void NormalizeEffects(StoryEffects effects)
        {
            effects.triggers ??= Array.Empty<TriggerValue>(); effects.quests ??= Array.Empty<QuestProgress>();
            effects.withdrawEvidence ??= Array.Empty<string>(); effects.releaseReferences ??= Array.Empty<string>();
            if (effects.triggers.Any(trigger => trigger == null) || effects.quests.Any(quest => quest == null))
                throw new CommandException("복사된 노드의 상태 변경 값이 유효하지 않습니다.");
        }
    }
}
