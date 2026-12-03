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
            var selection = new HashSet<string>(selectedIds ?? Array.Empty<string>(), StringComparer.Ordinal);
            CaseNode[] nodes = document.nodes.Where(node => node != null && selection.Contains(node.id)).ToArray();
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
                if (!Enum.IsDefined(typeof(CaseNodeKind), node.kind) || !Finite(node.x) || !Finite(node.y))
                    throw new CommandException("복사된 노드의 종류 또는 위치가 유효하지 않습니다.");
                if (fragment.caseVersion == 1 && node.kind >= CaseNodeKind.MailChoice)
                    throw new CommandException("메일 선택지와 대화는 새 케이스 형식이 필요합니다.");
                Normalize(node);
            }
            var nodes = fragment.nodes.ToDictionary(node => node.id, StringComparer.Ordinal);
            var links = new HashSet<(string, string)>();
            foreach (CaseLink link in fragment.links)
                if (link?.from == null || link.to == null || !nodes.TryGetValue(link.from, out CaseNode from) ||
                    !nodes.TryGetValue(link.to, out CaseNode to) || !CodeCaseCompiler.CanConnect(from, to) || !links.Add((link.from, link.to)))
                    throw new CommandException("복사된 그래프에 유효하지 않거나 중복된 연결이 있습니다.");
            foreach (var incoming in fragment.links.GroupBy(link => link.to))
            {
                CaseNode target = nodes[incoming.Key];
                if ((target.kind == CaseNodeKind.MailChoice || target.kind == CaseNodeKind.Conversation ||
                    target.kind == CaseNodeKind.Dialogue) && incoming.Count() > 1 ||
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
            return fragment;
        }

        public static CaseGraphPaste PreparePaste(CodeCaseDocument destination, string json, float x, float y,
            IEnumerable<string> sharedObjectIds = null)
        {
            CaseGraphClipboardData fragment = Read(json);
            if (fragment.caseVersion != destination.version)
                throw new CommandException("다른 버전의 케이스 그래프입니다. 케이스 파일 형식을 먼저 일치시켜 주세요.");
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
            var existingCommands = new Dictionary<(string, string, string), CaseNode>();
            bool hasMailGraph = entry != null || fragment.nodes.Any(node => node.kind == CaseNodeKind.Mail);
            if (hasMailGraph)
                foreach (CaseNode node in destination.nodes.Where(node => BoundCommand(node)))
                    existingCommands.TryAdd(CommandIdentity(node, destination.UsesActionFlow), node);

            // The root and a fully bound command are unique in a case. They can
            // serve as anchors for a pasted branch, but are never overwritten.
            var anchors = new Dictionary<string, CaseNode>(StringComparer.Ordinal);
            var signatures = new HashSet<(string, string, string)>();
            foreach (CaseNode node in fragment.nodes)
            {
                if (node.kind == CaseNodeKind.Mail && entry != null) anchors.Add(node.id, entry);
                if (!hasMailGraph || !BoundCommand(node)) continue;
                var key = CommandIdentity(node, destination.UsesActionFlow, ObjectId);
                if (!signatures.Add(key)) throw new CommandException("복사된 그래프에 같은 자료 조합의 명령이 중복되어 있습니다.");
                if (existingCommands.TryGetValue(key, out CaseNode existing)) anchors.Add(node.id, existing);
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

            var signalMap = new Dictionary<string, string>(StringComparer.Ordinal);
            bool includesRoot = fragment.nodes.Any(node => node.kind == CaseNodeKind.Mail);
            foreach (CaseNode node in fragment.nodes)
            {
                if (node.kind == CaseNodeKind.Response)
                    signalMap[CodeCaseCompiler.ReportFlag(fragment.sourceCaseId, node.id)] = CodeCaseCompiler.ReportFlag(destination.id, nodeMap[node.id]);
                if (node.kind == CaseNodeKind.Dialogue)
                    signalMap["case." + fragment.sourceCaseId + ".dialogue." + node.id] = "case." + destination.id + ".dialogue." + nodeMap[node.id];
            }
            var visitor = new CaseGraphReferences(ObjectId, key => Remap(textMap, key), true,
                signal => Remap(signalMap, signal), check =>
                {
                    if (check.subject != CodeCaseCompiler.MailId(fragment.sourceCaseId)) return;
                    if (check.kind == CaseCheckKind.MailChoice && nodeMap.TryGetValue(check.field ?? "", out string mappedChoice))
                    {
                        check.subject = CodeCaseCompiler.MailId(destination.id);
                        check.field = mappedChoice;
                    }
                    else if (check.kind == CaseCheckKind.MailRead && includesRoot)
                        check.subject = CodeCaseCompiler.MailId(destination.id);
                });
            foreach (CaseNode node in newNodes) { visitor.Visit(node); node.id = nodeMap[node.id]; }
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

            Place(newNodes, destination.nodes, x, y);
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

        private static void Place(CaseNode[] nodes, IEnumerable<CaseNode> existing, float x, float y)
        {
            if (nodes.Length == 0) return;
            float minX = nodes.Min(node => node.x), minY = nodes.Min(node => node.y);
            foreach (CaseNode node in nodes) { node.x = node.x - minX + x; node.y = node.y - minY + y; }
            // Shift the whole fragment, not individual nodes, if it would cover
            // existing cards. Relative layout and all authored card sizes survive.
            CaseNode[] occupied = existing.Where(node => node != null && Finite(node.x) && Finite(node.y)).ToArray();
            while (true)
            {
                float offset = 0;
                foreach (CaseNode pasted in nodes)
                {
                    var size = CodeCaseGraphLayout.Size(pasted);
                    foreach (CaseNode other in occupied)
                    {
                        var box = CodeCaseGraphLayout.Size(other);
                        if (pasted.x < other.x + box.Width + 12 && pasted.x + size.Width + 12 > other.x &&
                            pasted.y < other.y + box.Height + 14 && pasted.y + size.Height + 14 > other.y)
                            offset = Math.Max(offset, other.y + box.Height + 24 - pasted.y);
                    }
                }
                if (offset <= 0) break;
                foreach (CaseNode node in nodes)
                {
                    float next = node.y + offset;
                    if (!Finite(next) || next <= node.y) throw new CommandException("붙여넣을 그래프의 위치 범위가 너무 큽니다.");
                    node.y = next;
                }
            }
            if (nodes.Any(node => !Finite(node.x) || !Finite(node.y)))
                throw new CommandException("붙여넣을 그래프의 위치 범위가 너무 큽니다.");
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
            if (node.kind == CaseNodeKind.Command && (node.command.names.Any(name => name == null) ||
                node.command.parameters.Any(parameter => parameter == null)) ||
                node.kind == CaseNodeKind.Response && (node.response.reports.Any(report => report?.value == null) ||
                node.response.writes.Any(field => field?.Value == null) || node.response.memberChanges.Any(change => change == null)) ||
                node.kind == CaseNodeKind.Condition && !Enum.IsDefined(typeof(CaseCheckKind), node.condition.kind))
                throw new CommandException("복사된 노드의 세부 데이터가 유효하지 않습니다.");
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
