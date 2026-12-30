using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    /// <summary>
    /// Visits the typed references in an authored graph. It never replaces a
    /// coincidentally equal word in prose, a schema/field name or a player alias.
    /// The same visitor collects the dependencies for copy and remaps them for paste.
    /// </summary>
    internal sealed class CaseGraphReferences
    {
        private readonly Func<string, string> objectId, textKey, signal;
        private readonly Action<CaseCheck> remapCheck;
        private readonly bool write;

        public CaseGraphReferences(Func<string, string> objectId, Func<string, string> textKey,
            bool write = false, Func<string, string> signal = null, Action<CaseCheck> remapCheck = null)
        {
            this.objectId = objectId; this.textKey = textKey; this.write = write;
            this.signal = signal; this.remapCheck = remapCheck;
        }

        private static string Map(string value, Func<string, string> map) =>
            string.IsNullOrEmpty(value) || map == null ? value : map(value);

        private void Reference(ref string value, Func<string, string> map)
        {
            string mapped = Map(value, map);
            if (write) value = mapped;
        }

        private void Ids(string[] ids)
        {
            if (ids == null) return;
            for (int i = 0; i < ids.Length; i++) Reference(ref ids[i], objectId);
        }

        private void Markup(ref string value)
        {
            ObjectReferenceText text = ObjectReferenceText.Parse(value);
            if (text.Spans.Count == 0) return;
            var spans = text.Spans.Select(span => new ObjectReferenceSpan(span.Start, span.Length, Map(span.Id, objectId))).ToArray();
            if (write) value = new ObjectReferenceText(text.Text, spans).ToSource();
        }

        private void Names(LocalizedCommandName[] names)
        {
            foreach (LocalizedCommandName name in names ?? Array.Empty<LocalizedCommandName>())
                if (name != null) Markup(ref name.description);
        }

        public void Visit(CaseNode node)
        {
            Markup(ref node.title);
            Reference(ref node.titleKey, textKey);
            switch (node.kind)
            {
                case CaseNodeKind.Mail:
                    if (node.mail != null)
                    {
                        Markup(ref node.mail.sender); Markup(ref node.mail.subject); Markup(ref node.mail.body);
                        if (node.mail.condition != null)
                        {
                            foreach (var check in node.mail.condition.checks ?? Array.Empty<CaseCheck>()) Visit(check);
                            foreach (var flags in new[] { node.mail.condition.triggersOn, node.mail.condition.triggersOff })
                                if (flags != null) for (int i = 0; i < flags.Length; i++) Reference(ref flags[i], signal);
                        }
                    }
                    break;
                case CaseNodeKind.Conversation:
                    Reference(ref node.contactId, objectId);
                    Visit(node.conversationSettings?.onComplete); Visit(node.conversationSettings?.onCancel);
                    break;
                case CaseNodeKind.Dialogue:
                    TerminalConversationStep step = CodeCaseConversationGraph.Step(node);
                    foreach (TerminalDialogueLine line in step.lines ?? Array.Empty<TerminalDialogueLine>()) Visit(line);
                    foreach (TerminalAnswer answer in step.answers ?? Array.Empty<TerminalAnswer>())
                        if (answer != null)
                        {
                            foreach (TerminalDialogueLine line in answer.reply ?? Array.Empty<TerminalDialogueLine>()) Visit(line);
                            Visit(answer.effects);
                        }
                    if (step.goal != null)
                    {
                        Reference(ref step.goal.targetId, objectId);
                        if (step.goal.condition != null)
                        {
                            foreach (CaseCheck condition in step.goal.condition.checks ?? Array.Empty<CaseCheck>()) Visit(condition);
                            foreach (string[] flags in new[] { step.goal.condition.triggersOn, step.goal.condition.triggersOff })
                                if (flags != null) for (int i = 0; i < flags.Length; i++) Reference(ref flags[i], signal);
                        }
                    }
                    Ids(step.discoveries);
                    foreach (ObservationDefinition report in step.reports ?? Array.Empty<ObservationDefinition>()) Visit(report);
                    Visit(step.onComplete);
                    break;
                case CaseNodeKind.Information:
                    Reference(ref node.informationId, objectId);
                    break;
                case CaseNodeKind.Report:
                    if (node.reportPage != null)
                    {
                        CaseReportPage page = node.reportPage;
                        Markup(ref page.title); Reference(ref page.titleKey, textKey);
                        Markup(ref page.lead); Reference(ref page.leadKey, textKey);
                        foreach (CaseReportQuestion question in page.questions ?? Array.Empty<CaseReportQuestion>())
                        {
                            if (question == null) continue;
                            Markup(ref question.prompt); Reference(ref question.promptKey, textKey);
                            foreach (CaseReportSlot slot in question.slots ?? Array.Empty<CaseReportSlot>())
                            {
                                if (slot == null) continue;
                                Markup(ref slot.label); Reference(ref slot.labelKey, textKey);
                                foreach (CaseReportCorrection correction in slot.corrections ?? Array.Empty<CaseReportCorrection>())
                                    if (correction != null) Reference(ref correction.entityId, objectId);
                                foreach (CaseReportAnswer answer in slot.alternatives ?? Array.Empty<CaseReportAnswer>())
                                {
                                    if (answer == null) continue;
                                    Reference(ref answer.entityId, objectId);
                                    Reference(ref answer.acceptedTrigger, signal);
                                    foreach (CaseReportField field in answer.fields ?? Array.Empty<CaseReportField>())
                                        if (field != null) Visit(field.expected);
                                }
                            }
                        }
                    }
                    break;
                case CaseNodeKind.Command:
                    if (node.command != null)
                    {
                        Reference(ref node.command.targetId, objectId);
                        Ids(node.command.argumentIds); Names(node.command.names);
                    }
                    break;
                case CaseNodeKind.Response:
                    if (node.response != null)
                    {
                        CaseResponse response = node.response;
                        Reference(ref response.productId, objectId);
                        Visit(response.result); Ids(response.argumentIds); Ids(response.discoveries);
                        foreach (ObservationDefinition report in response.reports ?? Array.Empty<ObservationDefinition>()) Visit(report);
                        foreach (OperationFieldWrite field in response.writes ?? Array.Empty<OperationFieldWrite>())
                            if (field != null)
                            {
                                Reference(ref field.TargetEntityId, objectId);
                                Visit(field.Value);
                            }
                        Visit(response.onExecute); Visit(response.onReport);
                    }
                    break;
                case CaseNodeKind.Condition:
                    Visit(node.condition);
                    break;
                case CaseNodeKind.Outcome:
                    Visit(node.outcome);
                    break;
            }
        }

        private void Visit(TerminalDialogueLine line)
        {
            if (line == null) return;
            Markup(ref line.speaker); Markup(ref line.text);
            Reference(ref line.speakerKey, textKey); Reference(ref line.textKey, textKey);
        }

        private void Visit(ObservationDefinition report)
        {
            if (report == null) return;
            Reference(ref report.subjectId, objectId); Reference(ref report.keywordId, objectId);
            Reference(ref report.sourceId, objectId); Markup(ref report.source); Markup(ref report.statement);
            Reference(ref report.sourceKey, textKey); Reference(ref report.statementKey, textKey); Visit(report.value);
        }

        private void Visit(CaseCheck check)
        {
            if (check == null) return;
            if (check.kind == CaseCheckKind.Discovered || check.kind == CaseCheckKind.Evidence ||
                check.kind == CaseCheckKind.AtHeadquarters || check.kind == CaseCheckKind.CarriedByThread ||
                check.kind == CaseCheckKind.Observation || check.kind == CaseCheckKind.WorldField)
                Reference(ref check.subject, objectId);
            else if (check.kind == CaseCheckKind.ProgramRunning)
            {
                Reference(ref check.subject, objectId);
                Reference(ref check.field, objectId);
            }
            else if (check.kind == CaseCheckKind.Flag) Reference(ref check.subject, signal);
            if (write) remapCheck?.Invoke(check);
            Markup(ref check.label); Visit(check.expected);
        }

        public void Visit(CaseObject item)
        {
            Markup(ref item.label); Reference(ref item.labelKey, textKey); Names(item.names);
            foreach (var face in item.inspection?.faces ?? Array.Empty<InspectionFace>())
            {
                if (face == null) continue;
                Reference(ref face.after, signal);
                foreach (var mark in face.marks ?? Array.Empty<FrameMark>())
                    if (mark != null) Reference(ref mark.textKey, textKey);
                foreach (var part in face.parts ?? Array.Empty<InspectionPart>())
                {
                    if (part == null) continue;
                    Reference(ref part.referenceId, objectId);
                    Reference(ref part.labelKey, textKey);
                    Reference(ref part.noteKey, textKey);
                }
            }
            if (item.map?.enabled == true)
            {
                foreach (var exit in item.map.passages ?? Array.Empty<FieldPassage>())
                    if (exit != null) Reference(ref exit.otherId, objectId);
                foreach (var cue in item.map.sounds ?? Array.Empty<FieldSoundCue>())
                {
                    if (cue == null) continue;
                    Reference(ref cue.sourceId, objectId);
                    Reference(ref cue.startTrigger, signal);
                    Reference(ref cue.stopTrigger, signal);
                    Reference(ref cue.pinTrigger, signal);
                    if (cue.segment == null) continue;
                    Reference(ref cue.segment.speakerId, objectId);
                    Reference(ref cue.segment.textKey, textKey);
                }
            }
            if (item.placement != null)
            {
                Reference(ref item.placement.placeId, objectId);
                Reference(ref item.placement.changeTrigger, signal);
                Reference(ref item.placement.appearTrigger, signal);
            }
            foreach (RecordingSegment segment in item.recording ?? Array.Empty<RecordingSegment>())
                if (segment != null)
                {
                    Reference(ref segment.speakerId, objectId);
                    Reference(ref segment.textKey, textKey);
                }
            foreach (CaseField field in item.fields ?? Array.Empty<CaseField>())
                if (field != null) Visit(field.value);
        }

        public void Visit(TextTranslation row)
        {
            Reference(ref row.key, textKey);
            Markup(ref row.text);
        }

        private void Visit(StoryEffects effects)
        {
            if (effects == null) return;
            Ids(effects.withdrawEvidence);
            foreach (TriggerValue trigger in effects.triggers ?? Array.Empty<TriggerValue>())
                if (trigger != null) Reference(ref trigger.id, signal);
        }

        private void Visit(Datum value)
        {
            if (value == null) return;
            if (!Enum.IsDefined(typeof(DataKind), value.kind)) throw new CommandException("클립보드의 자료형이 유효하지 않습니다.");
            if (value.CanReferenceEntity) Reference(ref value.id, objectId);
            Markup(ref value.label); Markup(ref value.text);
            Reference(ref value.labelKey, textKey); Reference(ref value.textKey, textKey);
            if (value.kind != DataKind.Array && value.kind != DataKind.Dictionary) return;
            if (value.collection?.nodes == null || value.collection.nodes.Length == 0 ||
                value.collection.nodes[0]?.kind != value.kind)
                throw new CommandException("클립보드의 자료 모음이 유효하지 않습니다.");
            // The collection stores nested dictionaries/arrays as flat value nodes.
            // Iterate this representation directly without losing type or structure.
            value.collection.Validate();
            foreach (ValueNode node in value.collection.nodes)
            {
                if (node == null) throw new CommandException("클립보드의 자료 모음이 유효하지 않습니다.");
                if (new Datum { kind = node.kind }.CanReferenceEntity) Reference(ref node.id, objectId);
                Markup(ref node.label); Markup(ref node.text);
                Reference(ref node.labelKey, textKey); Reference(ref node.textKey, textKey);
            }
        }
    }

    internal sealed class CaseGraphDependencies
    {
        public readonly HashSet<string> Ids = new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> Keys = new HashSet<string>(StringComparer.Ordinal);

        public CaseGraphDependencies(IEnumerable<CaseNode> nodes, IEnumerable<CaseObject> objects, IEnumerable<TextTranslation> translations)
        {
            var byId = objects.Where(item => !string.IsNullOrEmpty(item?.id)).ToDictionary(item => item.id, StringComparer.Ordinal);
            var byKey = translations.Where(row => !string.IsNullOrEmpty(row?.key)).ToLookup(row => row.key, StringComparer.Ordinal);
            var pendingIds = new Queue<string>();
            var pendingKeys = new Queue<string>();
            var visitor = new CaseGraphReferences(id =>
            {
                if (Ids.Add(id)) pendingIds.Enqueue(id);
                return id;
            }, key =>
            {
                if (Keys.Add(key)) pendingKeys.Enqueue(key);
                return key;
            });
            foreach (CaseNode node in nodes) visitor.Visit(node);
            // Translations can themselves contain object blocks, and object
            // fields can refer to other objects or translation keys, even cyclically.
            while (pendingIds.Count > 0 || pendingKeys.Count > 0)
            {
                while (pendingIds.Count > 0)
                    if (byId.TryGetValue(pendingIds.Dequeue(), out CaseObject item)) visitor.Visit(item);
                while (pendingKeys.Count > 0)
                    foreach (TextTranslation row in byKey[pendingKeys.Dequeue()]) visitor.Visit(row);
            }
        }
    }
}
