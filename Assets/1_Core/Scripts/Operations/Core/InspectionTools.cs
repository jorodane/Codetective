using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    // An inspection presents complete edits of the normal kernel command. The visible
    // caption includes the part, while the reference still identifies the original item.
    public sealed class InspectionToolPrompt
    {
        public ObjectReferenceText Draft { get; }
        public string Prefix { get; }
        public string PartId { get; }
        public string TargetId { get; }
        private readonly List<(string key, string argument, string name, string display, bool shadowed, Completion command)> options =
            new List<(string, string, string, string, bool, Completion)>();
        internal bool HasOptions => options.Count != 0;

        internal InspectionToolPrompt(EvidenceInspection view, string action)
        {
            PartId = view.Selected;
            TargetId = view.Id;
            string caption = view.Title + " · " + view.SelectionLabel;
            string suffix = "." + (action == null ? "" : action + "(");
            Prefix = CommandObjectReference.Write(view.Id) + suffix;
            Draft = new ObjectReferenceText(caption + suffix, new[] { new ObjectReferenceSpan(0, caption.Length, view.Id) });
        }

        internal void Add(string call, string id, string name, string display, bool shadowed, Completion completion)
        {
            string argument = completion.Replacement.Substring(Prefix.Length);
            if (options.Any(o => o.argument == argument)) return;
            var command = new Completion(call + "(" + name + ")" + (name == display ? "" : "  ·  " + display),
                completion.Replacement + ")") { ExecutionRecord = completion.ExecutionRecord };
            string start = Prefix.EndsWith(".", StringComparison.Ordinal) ? call + "(" : "";
            options.Add((call + ":" + id, argument, start + name, start + display, shadowed, command));
        }

        public IReadOnlyList<Completion> Complete(string source, bool composing = false)
        {
            if (source == null || !source.StartsWith(Prefix, StringComparison.Ordinal)) return Array.Empty<Completion>();
            string typed = source.Substring(Prefix.Length).TrimStart();
            return options.Where(o => KernelRuntime.Prefix(o.argument, typed, composing) ||
                KernelRuntime.Prefix(o.name, typed, composing) || KernelRuntime.Prefix(o.display, typed, composing))
                .OrderByDescending(o => o.argument == typed)
                .GroupBy(o => o.key).Select(group => group.First().command).ToArray();
        }

        public bool Accepts(string source) => Resolve(source) != null;

        internal string Resolve(string source)
        {
            if (source == null || !source.StartsWith(Prefix, StringComparison.Ordinal)) return null;
            string text = source.Substring(Prefix.Length).Trim().TrimEnd(';').TrimEnd();
            if (text.EndsWith(")", StringComparison.Ordinal)) text = text.Substring(0, text.Length - 1).Trim();
            // A typed player variable takes priority. An explicit choice uses the linked ID.
            if (text.Length == 0) return null;
            var exact = options.FirstOrDefault(o => o.argument == text);
            if (exact.command != null) return exact.command.Replacement;
            var names = options.Where(o => !o.shadowed && o.display == text).GroupBy(o => o.key)
                .Select(group => group.First()).Take(2).ToArray();
            return names.Length == 1 ? names[0].command.Replacement : null;
        }
    }

    public sealed partial class KernelRuntime
    {
        // Compile the same state selection as EvidenceLayout.Current into the command's
        // existing prerequisites. This also protects handwritten and dispatched commands.
        public void BindInspectionTool(string id, string partId, ActionResponseDefinition response)
        {
            if (!HasInspectionPart(id, partId))
                throw new CommandException("도구를 사용할 조사 부위를 확인하세요. " + id + " / " + partId);
            var faces = inspections[id].faces;
            var face = faces.Single(f => f.parts.Any(p => p.id == partId));
            bool initial = string.IsNullOrEmpty(face.after);
            if (!initial) response.condition.triggersOn = response.condition.triggersOn.Append(face.after).ToArray();
            var later = initial ? faces : faces.SkipWhile(f => f != face).Skip(1);
            response.condition.triggersOff = response.condition.triggersOff.Concat(later
                .Where(f => f.side == face.side && !string.IsNullOrEmpty(f.after)).Select(f => f.after)).Distinct().ToArray();
            response.toolPartId = partId;
        }

        // If two Threads start the same job, the second would be left waiting after
        // the first replaces its target. Check the existing dispatch frames, including restored ones.
        private bool HasPendingInspectionTool(string id, string code)
        {
            foreach (var thread in Threads)
            {
                if (thread.State != AgentState.Executing && thread.State != AgentState.Waiting) continue;
                if (thread.Frames.Count == 0 || thread.ProtocolName != "dispatched") continue;
                var frame = thread.Frames[0];
                if (frame.Locals.TryGetValue("target", out var target) && target.id == id &&
                    frame.Protocol.Body.FirstOrDefault()?.Value?.Path?.LastOrDefault() == code) return true;
            }
            return false;
        }

        public InspectionToolPrompt InspectionTools()
        {
            var view = ActiveInspection;
            if (view == null || string.IsNullOrEmpty(view.Selected) || !CanExamine(view.Id)) return null;
            var owner = Entity(view.Id);
            var actions = owner.EffectiveOperations.Where(op => op.CaseBindings != null &&
                ActiveCaseBindings(op).Any(b => b.toolPartId == view.Selected) &&
                OperationDenial(owner, op, null) == null && !HasPendingInspectionTool(owner.Id, op.Code)).ToArray();
            if (actions.Length == 0) return null;
            var prompt = new InspectionToolPrompt(view, actions.Length == 1 ? actions[0].NameFor(Language) : null);
            foreach (var action in actions)
            {
                string verb = action.NameFor(Language);
                string stem = CommandObjectReference.Write(owner.Id) + "." + verb + "(";
                var allowed = ActiveCaseBindings(action).Where(b => b.toolPartId == view.Selected && b.argumentIds.Length == 1)
                    .Select(b => b.argumentIds[0]).ToHashSet(StringComparer.Ordinal);
                foreach (var candidate in Complete(stem, linkObjects: true))
                {
                    if (!candidate.Replacement.StartsWith(stem, StringComparison.Ordinal)) continue;
                    string name = candidate.Replacement.Substring(stem.Length);
                    bool linked = CommandObjectReference.TryRead(name, out string id);
                    if (!linked && data.TryGetValue(name, out var slot)) id = slot.value.id;
                    if (id == null || !allowed.Contains(id) || IsIdentityOnly(id)) continue;
                    string label = KnownName(id, ObjectName(id));
                    prompt.Add(verb, id, linked ? label : name, label, data.ContainsKey(label), candidate);
                }
            }
            return prompt.HasOptions ? prompt : null;
        }

        public ExecutionResult UseInspectionTool(InspectionToolPrompt prompt, string source, string display)
        {
            var view = ActiveInspection;
            if (prompt == null || view == null || view.Id != prompt.TargetId || view.Selected != prompt.PartId)
                return ExecutionResult.Error("조사할 부위를 다시 선택하세요.");
            // Rebuild at Send. A report may have removed the screw or a tool in the meantime.
            string command = InspectionTools()?.Resolve(source);
            if (command == null)
            {
                view.Feedback = Language == CommandLocale.Korean ? "이 부위에 사용할 도구를 권한 목록에서 골라 주세요." :
                    "Choose a tool for this part from the command list.";
                return ExecutionResult.Error(view.Feedback);
            }
            var result = ExecuteLinkedInput(command, display);
            if (result.Success && result.Value.kind == DataKind.Task)
            {
                view.ReportingAgent = result.Value.id;
                view.Feedback = result.Value.id + (Language == CommandLocale.Korean ? " · 작업 보고 대기 중" : " · Awaiting field report");
            }
            else view.Feedback = result.Message;
            return result;
        }

        private void InspectionReport(ThreadAgent agent, string message)
        {
            if (ActiveInspection?.ReportingAgent != agent.Id) return;
            ActiveInspection.ReportingAgent = null;
            ActiveInspection.Feedback = message;
        }
    }
}
