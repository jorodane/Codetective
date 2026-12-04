using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    /// <summary>A visual-only portal to an already authored parent node. It is
    /// derived from real dependency wires, never installed as another action.</summary>
    public sealed class CaseParentExit
    {
        public CaseNode Target { get; }
        public CaseNode Layout { get; }
        public CaseLink[] Inputs { get; }
        internal CaseParentExit(CaseNode target, CaseNode layout, CaseLink[] inputs)
        { Target = target; Layout = layout; Inputs = inputs; }
    }

    /// <summary>One conversation block on the case graph, with a nested graph of
    /// dialogue steps and the investigation branches they create. Only dialogue
    /// steps participate in the call's sequential/answer routing.</summary>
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

        public static bool CanBeMember(CaseNodeKind kind) =>
            kind == CaseNodeKind.Dialogue || kind == CaseNodeKind.Information || kind == CaseNodeKind.Command ||
            kind == CaseNodeKind.Response || kind == CaseNodeKind.Condition || kind == CaseNodeKind.All ||
            kind == CaseNodeKind.Any || kind == CaseNodeKind.Outcome;

        public static bool ExplicitParent(CaseNode node) => node != null && node.keepInParentGraph &&
            node.kind != CaseNodeKind.Dialogue && CanBeMember(node.kind);

        public static void SetScope(CaseNode node, string ownerId)
        {
            node.conversationId = CanBeMember(node.kind) ? ownerId ?? "" : "";
            node.keepInParentGraph = node.kind != CaseNodeKind.Dialogue && CanBeMember(node.kind) &&
                string.IsNullOrEmpty(node.conversationId);
            if (!node.keepInParentGraph) node.parentExitFrom = "";
        }

        public static Dictionary<string, string> Owners(CodeCaseDocument document)
        {
            var nodes = new Dictionary<string, CaseNode>(StringComparer.Ordinal);
            foreach (CaseNode node in document.nodes.Where(node => !string.IsNullOrEmpty(node?.id))) nodes.TryAdd(node.id, node);
            var explicitOwners = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (CaseNode member in nodes.Values.Where(node => CanBeMember(node.kind) && !ExplicitParent(node)))
                if (!string.IsNullOrEmpty(member.conversationId) && nodes.TryGetValue(member.conversationId, out CaseNode root) && root.kind == CaseNodeKind.Conversation)
                    explicitOwners[member.id] = root.id;
            var owners = new Dictionary<string, string>(explicitOwners, StringComparer.Ordinal);
            var ambiguous = new HashSet<string>(StringComparer.Ordinal);
            var outgoing = Links(document).Where(link => link?.from != null && link.to != null &&
                nodes.TryGetValue(link.to, out CaseNode target) && CanBeMember(target.kind) && !ExplicitParent(target))
                .ToLookup(link => link.from, link => link.to, StringComparer.Ordinal);
            // Older case files put the branches produced by individual dialogue
            // steps on the outer graph. Move those branches into the same block,
            // without changing their wires or execution conditions. The root's
            // non-dialogue outputs are deliberately different: they describe
            // what becomes available *after the entire conversation*.
            // Explicit membership wins, including an intentional export to the
            // parent graph. A shared legacy branch is not arbitrarily assigned
            // to just one of several conversations.
            foreach (CaseNode start in nodes.Values.Where(node => node.kind == CaseNodeKind.Conversation))
            {
                var pending = new Stack<string>();
                pending.Push(start.id);
                foreach (var item in explicitOwners.Where(pair => pair.Value == start.id)) pending.Push(item.Key);
                var visited = new HashSet<string>(StringComparer.Ordinal);
                while (pending.Count > 0)
                {
                    string id = pending.Pop();
                    if (!visited.Add(id)) continue;
                    foreach (string child in outgoing[id])
                    {
                        if (id == start.id && nodes[child].kind != CaseNodeKind.Dialogue) continue;
                        if (explicitOwners.TryGetValue(child, out string explicitOwner) && explicitOwner != start.id) continue;
                        if (owners.TryGetValue(child, out string owner) && owner != start.id) ambiguous.Add(child);
                        else owners[child] = start.id;
                        pending.Push(child);
                    }
                }
            }
            foreach (string id in ambiguous) owners.Remove(id);
            return owners;
        }

        public static string OwnerId(CodeCaseDocument document, CaseNode node) =>
            node?.kind == CaseNodeKind.Conversation ? node.id : node != null && Owners(document).TryGetValue(node.id, out string owner) ? owner : "";

        public static bool Upgrade(CodeCaseDocument document)
        {
            bool changed = false;
            var owners = Owners(document);
            // These nodes were formerly laid out on a different canvas, so
            // they can occupy exactly the same coordinates as a dialogue card.
            // Keep the old branch layout, shifting it only if it would overlap
            // existing members of the conversation.
            foreach (var group in document.nodes.Where(node => node != null && node.kind != CaseNodeKind.Dialogue &&
                owners.TryGetValue(node.id, out string owner) && node.conversationId != owner).GroupBy(node => owners[node.id]))
            {
                CaseNode[] moving = group.ToArray();
                var occupied = document.nodes.Where(node => node != null && (node.id == group.Key ||
                    owners.TryGetValue(node.id, out string owner) && owner == group.Key) && !moving.Contains(node)).ToArray();
                while (true)
                {
                    float offset = 0;
                    foreach (CaseNode member in moving)
                    {
                        var size = CodeCaseGraphLayout.Size(member);
                        foreach (CaseNode other in occupied)
                        {
                            var position = CodeCaseGraphLayout.Position(other, group.Key);
                            var box = CodeCaseGraphLayout.Size(other);
                            if (member.x < position.X + box.Width + 12 && member.x + size.Width + 12 > position.X &&
                                member.y < position.Y + box.Height + 14 && member.y + size.Height + 14 > position.Y)
                                offset = Math.Max(offset, position.Y + box.Height + 24 - member.y);
                        }
                    }
                    if (offset <= 0 || moving.Any(node => float.IsInfinity(node.y + offset) || node.y + offset <= node.y)) break;
                    foreach (CaseNode member in moving) member.y += offset;
                }
            }
            foreach (CaseNode node in document.nodes.Where(node => node != null))
            {
                if (node.kind == CaseNodeKind.Conversation && (node.conversationSettings?.version ?? 0) == 0)
                { node.conversationSettings = new CaseConversationSettings(); changed = true; }
                if (!CanBeMember(node.kind)) continue;
                if (node.kind == CaseNodeKind.Dialogue && !HasStep(node)) { node.dialogueStep = Step(node); changed = true; }
                if (owners.TryGetValue(node.id, out string owner) && node.conversationId != owner)
                { SetScope(node, owner); changed = true; }
                else if (ExplicitParent(node) && !string.IsNullOrEmpty(node.conversationId))
                { SetScope(node, ""); changed = true; }
            }
            return changed;
        }

        public static CaseNode[] Members(CodeCaseDocument document, string rootId)
        {
            var owners = Owners(document);
            return document.nodes.Where(node => node != null &&
                owners.TryGetValue(node.id, out string owner) && owner == rootId).ToArray();
        }

        public static CaseParentExit[] ParentExits(CodeCaseDocument document, string rootId, Dictionary<string, string> owners = null)
        {
            if (string.IsNullOrEmpty(rootId)) return Array.Empty<CaseParentExit>();
            owners ??= Owners(document);
            var nodes = document.nodes.Where(node => node != null && !string.IsNullOrEmpty(node.id))
                .GroupBy(node => node.id, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            if (!nodes.TryGetValue(rootId, out CaseNode root) || root.kind != CaseNodeKind.Conversation)
                return Array.Empty<CaseParentExit>();
            var occupied = nodes.Values.Where(node => node.id == rootId ||
                owners.TryGetValue(node.id, out string owner) && owner == rootId).ToList();
            var exits = new List<CaseParentExit>();
            foreach (var group in document.links.Where(link => link != null && link.from != null && link.to != null &&
                nodes.TryGetValue(link.to, out CaseNode target) && ExplicitParent(target) &&
                (owners.TryGetValue(link.from, out string owner) && owner == rootId ||
                    link.from == rootId && target.parentExitFrom == rootId))
                .GroupBy(link => link.to, StringComparer.Ordinal))
            {
                CaseLink[] inputs = group.ToArray();
                CaseNode target = nodes[group.Key];
                CaseNode[] sources = inputs.Select(link => nodes[link.from]).Where(CodeCaseGraphLayout.ValidPosition).ToArray();
                if (sources.Length == 0) continue;
                // A portal stays next to its real prerequisites, regardless of
                // where the command is moved on the outer canvas.
                var layout = new CaseNode { id = target.id, kind = CaseNodeKind.Command };
                float x = sources.Max(source => CodeCaseGraphLayout.Position(source, rootId).X + CodeCaseGraphLayout.Size(source).Width) + 76;
                float y = sources.Min(source => CodeCaseGraphLayout.Position(source, rootId).Y);
                CodeCaseGraphLayout.PlaceGroup(new[] { layout }, new[] { layout }, occupied, x, y, rootId);
                occupied.Add(layout);
                exits.Add(new CaseParentExit(target, layout, inputs));
            }
            return exits.ToArray();
        }

        public static IEnumerable<string> ExpandSelection(CodeCaseDocument document, IEnumerable<string> selected)
        {
            var ids = new HashSet<string>(selected ?? Array.Empty<string>(), StringComparer.Ordinal);
            foreach (var pair in Owners(document))
                if (ids.Contains(pair.Value)) ids.Add(pair.Key);
            return ids;
        }

        /// <summary>Move a command's investigation branch to the parent graph.
        /// Its original information prerequisites, IDs and execution wires stay
        /// intact; this is an authoring scope change, not a call-completion gate.</summary>
        public static CaseNode[] SendToParent(CodeCaseDocument document, string rootId, IEnumerable<string> commandIds)
        {
            var owners = Owners(document);
            CaseNode root = document.nodes.FirstOrDefault(node => node != null && node.id == rootId && node.kind == CaseNodeKind.Conversation);
            var members = document.nodes.Where(node => node != null && owners.TryGetValue(node.id, out string owner) && owner == rootId)
                .ToDictionary(node => node.id, StringComparer.Ordinal);
            string[] commands = (commandIds ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToArray();
            if (root == null || commands.Length == 0 || commands.Any(id => id == null ||
                !members.TryGetValue(id, out CaseNode node) || node.kind != CaseNodeKind.Command))
                throw new CommandException("상위로 보낼 대화 내부 명령을 선택하세요.");

            var outgoing = document.links.Where(link => link?.from != null && link.to != null &&
                members.TryGetValue(link.to, out CaseNode target) && target.kind != CaseNodeKind.Dialogue)
                .ToLookup(link => link.from, link => link.to, StringComparer.Ordinal);
            var pending = new Stack<string>(commands);
            var moved = new HashSet<string>(StringComparer.Ordinal);
            while (pending.Count > 0)
            {
                string id = pending.Pop();
                if (!moved.Add(id)) continue;
                foreach (string child in outgoing[id]) pending.Push(child);
            }
            CaseNode[] branch = document.nodes.Where(node => node != null && moved.Contains(node.id)).ToArray();
            CodeCaseGraphLayout.PlaceGroup(branch, branch, document.nodes.Where(node => node != null && !owners.ContainsKey(node.id)),
                root.x + CodeCaseGraphLayout.Size(root).Width + 76, root.y);
            foreach (CaseNode node in branch)
            {
                SetScope(node, "");
                if (document.links.Any(link => link?.from == rootId && link.to == node.id)) node.parentExitFrom = rootId;
            }
            // Exporting one input of an old shared branch must not make that
            // previously outer branch suddenly belong to a different call.
            var after = Owners(document);
            foreach (CaseNode node in document.nodes.Where(node => node != null && node.kind != CaseNodeKind.Dialogue &&
                !owners.ContainsKey(node.id) && after.ContainsKey(node.id)))
                SetScope(node, "");
            return branch;
        }

        public static TerminalConversationDefinition BuildDefinition(CodeCaseDocument document, CaseNode root, TerminalConversationDefinition basis = null)
        {
            if (root?.kind != CaseNodeKind.Conversation) throw new CommandException("대화 블럭을 선택하세요.");
            CaseNode[] members = Members(document, root.id).Where(node => node.kind == CaseNodeKind.Dialogue).ToArray();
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

        public static CodeCaseDocument CreateDraft(TerminalConversationDefinition definition, string title, IEnumerable<CaseCardLayout> layout = null)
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
            CodeCaseGraphLayout.Restore(document, layout);
            return document;
        }
    }
}
