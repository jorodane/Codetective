using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    /// <summary>One conversation block on the case graph, with a nested graph of
    /// stable dialogue steps. The same step and routing model plays story and tutorial calls.</summary>
    public static class CodeCaseConversationGraph
    {
        public static bool HasStep(CaseNode node) => node?.dialogueStep != null && !string.IsNullOrEmpty(node.dialogueStep.id);
        public static TerminalConversationStep Step(CaseNode node) => HasStep(node) ? node.dialogueStep :
            new TerminalConversationStep { id = node.id, lines = new[] { node.dialogue ?? new TerminalDialogueLine() } };
        public static TerminalDialogueLine PrimaryLine(CaseNode node) => HasStep(node) ?
            node.dialogueStep.lines?.FirstOrDefault() : node?.dialogue;
        public static TerminalDialogueLine EditPrimaryLine(CaseNode node)
        {
            if (!HasStep(node)) return node.dialogue ??= new TerminalDialogueLine();
            if ((node.dialogueStep.lines?.Length ?? 0) == 0)
                node.dialogueStep.lines = new[] { new TerminalDialogueLine() };
            return node.dialogueStep.lines[0] ??= new TerminalDialogueLine();
        }

        public static CaseConversationSettings Settings(CaseNode node) => node.conversationSettings?.version > 0 ?
            node.conversationSettings : new CaseConversationSettings();

        public static IEnumerable<CaseLink> Links(CodeCaseDocument document)
        {
            foreach (CaseLink link in document.links) yield return link;
            foreach (CaseNode node in document.nodes.Where(node => node?.kind == CaseNodeKind.Dialogue))
                foreach (TerminalAnswer answer in Step(node).answers ?? Array.Empty<TerminalAnswer>())
                    if (answer != null && !answer.endConversation && !string.IsNullOrEmpty(answer.nextStepId))
                        yield return new CaseLink { from = node.id, to = answer.nextStepId, answerKey = answer.key };
        }

        public static Dictionary<string, string> Owners(CodeCaseDocument document)
        {
            var nodes = new Dictionary<string, CaseNode>(StringComparer.Ordinal);
            foreach (CaseNode node in document.nodes.Where(node => !string.IsNullOrEmpty(node?.id))) nodes.TryAdd(node.id, node);
            var owners = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (CaseNode step in nodes.Values.Where(node => node.kind == CaseNodeKind.Dialogue))
                if (!string.IsNullOrEmpty(step.conversationId) && nodes.TryGetValue(step.conversationId, out CaseNode root) && root.kind == CaseNodeKind.Conversation)
                    owners[step.id] = root.id;
            var outgoing = Links(document).Where(link => link?.from != null && link.to != null &&
                nodes.TryGetValue(link.to, out CaseNode target) && target.kind == CaseNodeKind.Dialogue)
                .ToLookup(link => link.from, link => link.to, StringComparer.Ordinal);
            // Infer ownership for older files and for orphan steps newly connected to a block.
            foreach (CaseNode start in nodes.Values.Where(node => node.kind == CaseNodeKind.Conversation))
            {
                var pending = new Stack<string>();
                pending.Push(start.id);
                foreach (var item in owners.Where(pair => pair.Value == start.id).ToArray()) pending.Push(item.Key);
                var visited = new HashSet<string>(StringComparer.Ordinal);
                while (pending.Count > 0)
                {
                    string id = pending.Pop();
                    if (!visited.Add(id)) continue;
                    foreach (string child in outgoing[id])
                    {
                        if (owners.TryGetValue(child, out string owner) && owner != start.id) continue;
                        owners[child] = start.id;
                        pending.Push(child);
                    }
                }
            }
            return owners;
        }

        public static string OwnerId(CodeCaseDocument document, CaseNode node) =>
            node?.kind == CaseNodeKind.Conversation ? node.id : node != null && Owners(document).TryGetValue(node.id, out string owner) ? owner : "";

        public static bool Upgrade(CodeCaseDocument document)
        {
            bool changed = false;
            var owners = Owners(document);
            foreach (CaseNode node in document.nodes.Where(node => node != null))
            {
                if (node.kind == CaseNodeKind.Conversation && (node.conversationSettings?.version ?? 0) == 0)
                { node.conversationSettings = new CaseConversationSettings(); changed = true; }
                if (node.kind != CaseNodeKind.Dialogue) continue;
                if (!HasStep(node)) { node.dialogueStep = Step(node); changed = true; }
                if (owners.TryGetValue(node.id, out string owner) && node.conversationId != owner)
                { node.conversationId = owner; changed = true; }
            }
            return changed;
        }

        public static CaseNode[] Members(CodeCaseDocument document, string rootId)
        {
            var owners = Owners(document);
            return document.nodes.Where(node => node?.kind == CaseNodeKind.Dialogue &&
                owners.TryGetValue(node.id, out string owner) && owner == rootId).ToArray();
        }

        public static IEnumerable<string> ExpandSelection(CodeCaseDocument document, IEnumerable<string> selected)
        {
            var ids = new HashSet<string>(selected ?? Array.Empty<string>(), StringComparer.Ordinal);
            foreach (var pair in Owners(document))
                if (ids.Contains(pair.Value)) ids.Add(pair.Key);
            return ids;
        }

        public static TerminalConversationDefinition BuildDefinition(CodeCaseDocument document, CaseNode root, TerminalConversationDefinition basis = null)
        {
            if (root?.kind != CaseNodeKind.Conversation) throw new CommandException("대화 블럭을 선택하세요.");
            CaseNode[] members = Members(document, root.id);
            var memberIds = new HashSet<string>(members.Select(node => node.id), StringComparer.Ordinal);
            var ownerMap = Owners(document);
            var byId = document.nodes.Where(node => node != null).ToDictionary(node => node.id, StringComparer.Ordinal);
            string Next(string source)
            {
                string[] targets = document.links.Where(link => link?.from == source && byId.TryGetValue(link.to ?? "", out CaseNode target) &&
                    target.kind == CaseNodeKind.Dialogue).Select(link => link.to).ToArray();
                if (targets.Length > 1) throw new CommandException("대화의 기본 다음 단계는 하나만 지정하세요.");
                if (targets.Length == 1 && !memberIds.Contains(targets[0])) throw new CommandException("다른 대화 블럭의 단계에는 연결할 수 없습니다.");
                return targets.FirstOrDefault() ?? "";
            }
            string entry = Next(root.id);
            if (string.IsNullOrEmpty(entry)) throw new CommandException("대화 블럭의 첫 단계를 연결하세요.");
            foreach (CaseLink link in Links(document).Where(link => link != null && memberIds.Contains(link.to)))
                if (link.from != root.id && (!ownerMap.TryGetValue(link.from, out string owner) || owner != root.id))
                    throw new CommandException("다른 대화 블럭에서 이 단계로 연결할 수 없습니다.");

            var definition = basis?.Copy() ?? new TerminalConversationDefinition { id = root.id, speaker = root.DisplayName, connectionMode = TerminalConnectionMode.Outgoing };
            Settings(root).Apply(definition);
            definition.contactId = root.contactId;
            if (basis != null) { definition.speaker = root.title; definition.speakerKey = root.titleKey; }
            definition.entryStepId = entry;
            definition.steps = members.Select(node =>
            {
                TerminalConversationStep step = Step(node).Copy();
                step.id = node.id;
                step.nextStepId = Next(node.id);
                step.endConversation = false; // An unconnected default port ends this explicit flow.
                if (step.answers.Any(answer => !string.IsNullOrEmpty(answer.nextStepId) && !memberIds.Contains(answer.nextStepId)))
                    throw new CommandException("답변의 다음 단계가 같은 대화 블럭에 없습니다.");
                return step;
            }).ToArray();
            definition.Validate();
            return definition;
        }

        public static CodeCaseDocument CreateDraft(TerminalConversationDefinition definition, string title)
        {
            // Project a standalone conversation (including the onboarding asset)
            // into the same nested case graph editor without introducing a fake mail.
            TerminalConversationDefinition source = definition.Copy();
            var document = new CodeCaseDocument { id = "conversationDraft", title = title, graphLayoutVersion = CodeCaseGraphLayout.CurrentVersion };
            var ids = new HashSet<string>(source.steps.Select(step => step.id), StringComparer.Ordinal);
            string rootId = "conversation";
            while (ids.Contains(rootId)) rootId += "_";
            var root = new CaseNode { id = rootId, title = string.IsNullOrEmpty(source.speaker) ? title : source.speaker, titleKey = source.speakerKey,
                kind = CaseNodeKind.Conversation, contactId = source.contactId,
                conversationSettings = CaseConversationSettings.From(source) };
            document.nodes.Add(root);
            for (int i = 0; i < source.steps.Length; i++)
            {
                TerminalConversationStep step = source.steps[i];
                document.nodes.Add(new CaseNode { id = step.id, title = step.id, kind = CaseNodeKind.Dialogue,
                    conversationId = rootId, dialogueStep = step.Copy(), x = 380f + i * 410f, y = 0 });
                TerminalConversationStep next = source.NextStep(step);
                if (next != null) document.links.Add(new CaseLink { from = step.id, to = next.id });
            }
            if (source.EntryStep != null) document.links.Add(new CaseLink { from = rootId, to = source.EntryStep.id });
            return document;
        }
    }
}
