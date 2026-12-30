using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    public sealed class CasePartAction
    {
        public CaseCommand command;
        public CaseNode[] sources;
        public CaseNode grant, response, state;
        public string partId;
    }

    public sealed partial class CodeCaseBranchPlan
    {
        // Prefer the information card over the event that feeds it. Separate
        // discoveries of the same item are alternative origins, never an implicit AND.
        private IEnumerable<CaseNode> AcquisitionSources(string id)
        {
            if (initial.Contains(id))
            {
                if (document.EntryMail != null) yield return document.EntryMail;
                yield break;
            }
            foreach (var node in nodes.Values.Where(IsReachable))
            {
                if (node.kind == CaseNodeKind.Information)
                {
                    if (InformationObjects(node).Contains(id)) yield return node;
                }
                else if (DiscoveriesFrom(node).Contains(id) &&
                    !outputs[node.id].Any(n => n.kind == CaseNodeKind.Information && InformationObjects(n).Contains(id)))
                    yield return node;
            }
        }

        public IEnumerable<CasePartAction> PartActions(CaseObject item, InspectionPart part)
        {
            if (!document.UsesActionFlow || item == null || string.IsNullOrEmpty(part?.id)) yield break;
            var face = item.inspection?.faces?.FirstOrDefault(f => f?.parts?.Contains(part) == true);
            if (face == null) yield break;
            CaseNode state = string.IsNullOrEmpty(face.after) ? null : nodes.Values.FirstOrDefault(n =>
                n.kind == CaseNodeKind.Response && CodeCaseCompiler.ReportFlag(document.id, n.id) == face.after);
            var sources = AcquisitionSources(item.id).ToArray();
            var grants = nodes.Values.Where(n => n.kind == CaseNodeKind.Command && n.command?.targetId == item.id).ToArray();
            var tools = objects.Values.Where(o => o.kind == DataKind.Item && o.id != item.id && known.Contains(o.id)).ToArray();
            var providers = new Dictionary<string, CaseNode[]>(StringComparer.Ordinal);
            foreach (var operation in Templates(Schema(item.id)).Where(op => op.Code == "examine" || CanTargetPart(op)))
            {
                bool examine = operation.Code == "examine";
                string[] arguments = examine ? new string[] { null } : ArgumentChoices(operation, tools, item.id)[0];
                foreach (string tool in arguments)
                {
                    string[] ids = examine ? Array.Empty<string>() : new[] { tool };
                    var grant = grants.FirstOrDefault(n => n.command.templateKey == operation.Key &&
                        (n.command.argumentIds ?? Array.Empty<string>()).SequenceEqual(ids));
                    if (grant != null)
                    {
                        // One examination command can have a different response for each part.
                        // A tool command has one fixed part, so never retarget it implicitly.
                        if (!examine && !string.IsNullOrEmpty(grant.command.toolPartId) && grant.command.toolPartId != part.id) continue;
                        var existing = Responses(grant).Where(r => !examine || r.response?.partId == part.id).ToArray();
                        foreach (var response in existing.DefaultIfEmpty())
                            yield return new CasePartAction { grant = grant, command = grant.command, response = response,
                                sources = Array.Empty<CaseNode>(), state = state, partId = part.id };
                        continue;
                    }
                    if (!examine && !providers.ContainsKey(tool)) providers[tool] = AcquisitionSources(tool).ToArray();
                    foreach (var source in sources)
                        foreach (var requirement in examine ? new[] { source } : providers[tool])
                        {
                            var parents = new[] { source, requirement }.Distinct().ToArray();
                            if (parents.Length > 1) parents = parents.Where(n => n != document.EntryMail).ToArray();
                            yield return new CasePartAction
                            {
                                sources = parents, state = state, partId = part.id,
                                command = new CaseCommand { code = operation.Code, templateKey = operation.Key, targetId = item.id,
                                    argumentIds = ids, toolPartId = examine ? "" : part.id,
                                    dispatchToThread = operation.DispatchToThread, minutes = (float)operation.Minutes }
                            };
                        }
                }
            }
        }

        // The editor calls this inside a single undo group, including both cards and all wires.
        public CaseNode AddCommandBranch(CaseCommand command, IReadOnlyList<CaseNode> sources,
            string scope, float x, float y, IEnumerable<CaseNode> occupied, CasePartAction part = null, string parentExit = "", CaseNode existingGrant = null)
        {
            bool examine = part != null && Template(command)?.Code == "examine";
            if (part?.response != null) return part.response;
            CaseNode grant = part?.grant ?? existingGrant;
            bool createGrant = grant == null;
            if (createGrant)
            {
                if (sources.Count == 0) throw new CommandException("명령에 필요한 자료 연결을 확인하세요.");
                if (document.nodes.Where(n => n.kind == CaseNodeKind.Command).SelectMany(n => n.CommandDirections())
                    .Any(n => n.command?.targetId == command.targetId && n.command.templateKey == command.templateKey &&
                        (n.command.argumentIds ?? Array.Empty<string>()).SequenceEqual(command.argumentIds)))
                    throw new CommandException("같은 자료 조합에는 명령 노드 하나를 두고 응답을 추가하세요.");
                grant = new CaseNode
                {
                    id = "command_" + Guid.NewGuid().ToString("N"), kind = CaseNodeKind.Command,
                    title = CommandCaption(command, command.argumentIds), command = command, phase = sources[0].phase
                };
                CodeCaseConversationGraph.SetScope(grant, scope);
                grant.parentExitFrom = parentExit;
            }
            var response = new CaseNode
            {
                id = "response_" + Guid.NewGuid().ToString("N"), kind = CaseNodeKind.Response,
                title = "명령 응답", phase = part?.state?.phase ?? grant.phase,
                x = createGrant ? CodeCaseGraphLayout.Size(grant).Width + 76 : 0
            };
            if (examine) response.response.partId = part.partId;
            CodeCaseConversationGraph.SetScope(response, scope);
            var cards = createGrant ? new[] { grant, response } : new[] { response };
            CodeCaseGraphLayout.PlaceGroup(cards, cards, occupied, x, y, scope);
            document.nodes.AddRange(cards);
            if (createGrant)
                foreach (var source in sources)
                    document.links.Add(new CaseLink { from = source.id, to = grant.id });
            document.links.Add(new CaseLink { from = grant.id, to = response.id });
            // The state gates this part only. Other faces share the same examination command.
            if (part?.state != null && !sources.Contains(part.state))
                document.links.Add(new CaseLink { from = part.state.id, to = response.id });
            return response;
        }

        public CaseNode SoundCondition(FieldSoundCue cue) => string.IsNullOrEmpty(cue?.pinTrigger) ? null :
            document.nodes.FirstOrDefault(n => n.kind == CaseNodeKind.Condition && n.condition?.kind == CaseCheckKind.Flag &&
                !n.condition.negate && n.condition.subject == cue.pinTrigger);

        public CaseNode AddSoundCondition(CaseObject room, FieldSoundCue cue, string nodeId, float x, float y)
        {
            if (cue?.segment == null || cue.segment.kind == RecordingPart.Silence || room?.map?.sounds?.Contains(cue) != true)
                throw new CommandException("채록할 수 있는 현장음 구간을 선택하세요.");
            var existing = SoundCondition(cue);
            if (existing != null) return existing;
            if (!CommandParser.IsIdentifier(nodeId) || document.nodes.Any(n => n.id == nodeId))
                throw new CommandException("채록 조건 노드 ID가 유효하지 않습니다.");
            int index = Array.IndexOf(room.map.sounds, cue);
            string signal = string.IsNullOrWhiteSpace(cue.pinTrigger) ? document.id + "." + nodeId : cue.pinTrigger;
            var node = new CaseNode
            {
                kind = CaseNodeKind.Condition, id = nodeId, x = x, y = y,
                title = Label(room.id) + " · 현장음 " + (index + 1) + " 채록",
                phase = AcquisitionSources(room.id).FirstOrDefault()?.phase ?? "",
                condition = new CaseCheck { kind = CaseCheckKind.Flag, subject = signal }
            };
            CodeCaseConversationGraph.SetScope(node, "");
            cue.pinTrigger = signal;
            document.nodes.Add(node);
            return node;
        }
    }
}
