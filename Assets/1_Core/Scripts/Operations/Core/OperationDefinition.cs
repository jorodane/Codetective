using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    [Serializable] public sealed class OperationInput
    {
        public string Name;
        public DataKind Kind = DataKind.Any;
        public string SchemaId = "";
        public OperationInput Copy() => (OperationInput)MemberwiseClone();
    }
    [Serializable] public sealed class OperationFieldWrite
    {
        public string Field;
        public int ArgumentIndex = -1;
        public int TargetArgumentIndex = -1;
        public string TargetEntityId = "";
        public Datum Value = Datum.Empty;
        public OperationFieldWrite Copy() => new OperationFieldWrite { Field = Field, ArgumentIndex = ArgumentIndex, TargetArgumentIndex = TargetArgumentIndex,
            TargetEntityId = TargetEntityId, Value = Value.Copy() };
    }
    [Serializable] public sealed class MemberToggle
    {
        public string Name;
        public bool Function = true;
        public bool Enabled = true;
        public MemberToggle Copy() => (MemberToggle)MemberwiseClone();
    }
    [Serializable] public sealed class WorldRequirement
    {
        public string subjectId = "", field = "";
        public int argumentIndex = -1;
        public Datum expected = Datum.Empty;
        public WorldRequirement Copy() => new WorldRequirement { subjectId = subjectId, field = field, argumentIndex = argumentIndex, expected = expected.Copy() };
        public bool Matches(Invocation call)
        {
            Entity subject = argumentIndex >= 0 && argumentIndex < call.Arguments.Length ? call.Runtime.Entity(call.Arguments[argumentIndex].id) :
                string.IsNullOrEmpty(subjectId) ? call.Target : call.Runtime.Entity(subjectId);
            if (subject == null || subject.GetVariableDefinition(field) == null) return false;
            return SameValue(subject.GetValue(field), expected);
        }
        internal static bool SameValue(Datum actual, Datum expected)
        {
            if (actual.CanReferenceEntity && expected.CanReferenceEntity) return actual.id == expected.id;
            if (actual.kind != expected.kind) return false;
            if (actual.kind == DataKind.Array || actual.kind == DataKind.Dictionary)
            {
                Datum[] left = actual.Elements, right = expected.Elements;
                return left.Length == right.Length && left.Zip(right, SameValue).All(equal => equal);
            }
            return actual.id == expected.id && actual.text == expected.text && actual.number == expected.number;
        }
    }
    [Serializable] public sealed class ActionResponseDefinition
    {
        public string[] argumentIds = Array.Empty<string>();
        public StoryCondition condition = new StoryCondition();
        public WorldRequirement[] world = Array.Empty<WorldRequirement>();
        public ObservationDefinition[] reports = Array.Empty<ObservationDefinition>();
        public string[] discoveries = Array.Empty<string>();
        public OperationFieldWrite[] writes = Array.Empty<OperationFieldWrite>();
        public StoryEffects effects = new StoryEffects();
        public StoryEffects onReport = new StoryEffects();
        public MemberToggle[] memberChanges = Array.Empty<MemberToggle>();
        public string variantId = "";
        public double workMinutes;
        public int workRamKB;
        public string programStep = "";
        public string caseCommandNodeId = "";
        public bool reverseComparison;
        public PhotoRegion photoRegion;
        public string partId = "", toolPartId = "";
        public string inspectedFlag = "";
        public Datum result = Datum.Empty;
        public ActionResponseDefinition Copy() => new ActionResponseDefinition { argumentIds = argumentIds.ToArray(), condition = condition.Copy(), world = world.Select(w => w.Copy()).ToArray(),
            reports = reports.Select(r => r.Copy()).ToArray(), discoveries = discoveries.ToArray(), writes = writes.Select(w => w.Copy()).ToArray(),
            effects = effects.Copy(), onReport = onReport?.Copy() ?? new StoryEffects(), memberChanges = (memberChanges ?? Array.Empty<MemberToggle>()).Select(m => m.Copy()).ToArray(),
            variantId = variantId, workMinutes = workMinutes, workRamKB = workRamKB, programStep = programStep,
            caseCommandNodeId = caseCommandNodeId, reverseComparison = reverseComparison, photoRegion = photoRegion, partId = partId, toolPartId = toolPartId,
            inspectedFlag = inspectedFlag, result = result.Copy() };
        public bool Matches(Invocation call) => condition.Matches(call.Runtime) && world.All(w => w.Matches(call)) && argumentIds.Length <= call.Arguments.Length &&
            argumentIds.Select((id, i) => string.IsNullOrEmpty(id) || call.Arguments[i].id == id).All(v => v);
    }

    /// <summary>Serializable function behavior. All targets are resolved in the invocation's world, including a test copy.</summary>
    [Serializable] public sealed class OperationDefinition
    {
        public int FormatVersion = 2;
        public string CaseNodeId = "";
        public bool CaseArgumentsOnly;
        public string Code;
        public string Label;
        public string[] Aliases = Array.Empty<string>();
        public LocalizedCommandName[] Names = Array.Empty<LocalizedCommandName>();
        public OperationInput[] Parameters = Array.Empty<OperationInput>();
        public DataKind ReturnKind;
        public string ReturnSchemaId = "";
        public bool Property;
        public bool Overrides;
        public double Minutes;
        public AccessRule Access = new AccessRule();
        public Datum Result = Datum.Empty;
        public string ReturnField = "";
        public string ReturnEntityId = "";
        public OperationFieldWrite[] FieldWrites = Array.Empty<OperationFieldWrite>();
        public string[] UnlockFacts = Array.Empty<string>();
        public string[] GrantAuthorities = Array.Empty<string>();
        public MemberToggle[] MemberChanges = Array.Empty<MemberToggle>();
        public StoryEffects StoryEffects = new StoryEffects();
        public StoryEffects ReportEffects = new StoryEffects();
        public bool DispatchToThread;
        public ObservationDefinition[] Reports = Array.Empty<ObservationDefinition>();
        public string[] Discoveries = Array.Empty<string>();
        public string[] Incidents = Array.Empty<string>();
        public ActionResponseDefinition[] Responses = Array.Empty<ActionResponseDefinition>();
        private int responseIndex = -1;
        private string responseId = "";

        public OperationDefinition Copy() => new OperationDefinition { Code = Code, Label = Label, CaseNodeId = CaseNodeId,
            CaseArgumentsOnly = CaseArgumentsOnly, Aliases = Aliases.ToArray(),
            Names = Names.Select(n => new LocalizedCommandName(n.language, n.name, n.description)).ToArray(),
            Parameters = Parameters.Select(p => p.Copy()).ToArray(), ReturnKind = ReturnKind, ReturnSchemaId = ReturnSchemaId,
            Property = Property, Overrides = Overrides, Minutes = Minutes, Access = Access.Copy(), Result = Result.Copy(),
            ReturnField = ReturnField, ReturnEntityId = ReturnEntityId, FieldWrites = FieldWrites.Select(CopyWrite).ToArray(),
            UnlockFacts = UnlockFacts.ToArray(), GrantAuthorities = GrantAuthorities.ToArray(), MemberChanges = MemberChanges.Select(m => m.Copy()).ToArray(), StoryEffects = StoryEffects?.Copy() ?? new StoryEffects(),
            DispatchToThread = DispatchToThread, ReportEffects = ReportEffects?.Copy() ?? new StoryEffects(), Reports = (Reports ?? Array.Empty<ObservationDefinition>()).Select(r => r.Copy()).ToArray(),
            Discoveries = (Discoveries ?? Array.Empty<string>()).ToArray(), Incidents = (Incidents ?? Array.Empty<string>()).ToArray(),
            Responses = (Responses ?? Array.Empty<ActionResponseDefinition>()).Select(r => r.Copy()).ToArray() };
        private OperationFieldWrite CopyWrite(OperationFieldWrite write)
        { OperationFieldWrite copy = write.Copy(); if (FormatVersion < 2) copy.TargetArgumentIndex = -1; return copy; }

        public Operation Compile()
        {
            if (FormatVersion < 2) return Copy().Compile();
            StoryEffects?.Validate();
            ReportEffects?.Validate();
            Access.Story?.ValidateChecks();
            if (Access.Condition != null || Access.TargetCondition != null)
                throw new CommandException("저장 가능한 함수 선언에는 사실/권한 조건을 사용하세요.");
            if (!CommandParser.IsIdentifier(Code) || CommandParser.IsAllocationKeyword(Code) || double.IsNaN(Minutes) || double.IsInfinity(Minutes) || Minutes < 0)
                throw new CommandException("함수 이름 또는 소요 시간이 유효하지 않습니다: " + Code);
            if (Parameters.Any(p => !CommandParser.IsIdentifier(p.Name)) || Parameters.Select(p => p.Name).Distinct().Count() != Parameters.Length ||
                FieldWrites.Any(w => !CommandParser.IsIdentifier(w.Field) || w.ArgumentIndex < -1 || w.ArgumentIndex >= Parameters.Length || w.TargetArgumentIndex < -1 || w.TargetArgumentIndex >= Parameters.Length) ||
                MemberChanges.Any(m => !CommandParser.IsIdentifier(m.Name)) || (Property && Parameters.Length != 0))
                throw new CommandException("함수 입력/변수 변경 선언이 유효하지 않습니다: " + Code);
            foreach (ActionResponseDefinition response in Responses ?? Array.Empty<ActionResponseDefinition>())
            {
                response.effects.Validate();
                response.onReport?.Validate();
                response.condition.ValidateChecks();
                if (response.argumentIds.Length > Parameters.Length || response.world.Any(w => !CommandParser.IsIdentifier(w.field) || w.argumentIndex < -1 || w.argumentIndex >= Parameters.Length) ||
                    response.writes.Any(w => !CommandParser.IsIdentifier(w.Field) || w.ArgumentIndex < -1 || w.ArgumentIndex >= Parameters.Length || w.TargetArgumentIndex < -1 || w.TargetArgumentIndex >= Parameters.Length) ||
                    (response.memberChanges ?? Array.Empty<MemberToggle>()).Any(m => !CommandParser.IsIdentifier(m.Name)))
                    throw new CommandException("대상별 응답의 입력/조건/변경 설정이 유효하지 않습니다: " + Code);
            }
            OperationDefinition definition = Copy();
            AccessRule access = Access.Copy();
            access.TargetCondition = (r, e) => definition.HasTargets(e);
            return new Operation { Code = Code, Label = Label, Aliases = Aliases.ToArray(), Names = definition.Names,
                Parameters = Parameters.Select(p => new Parameter(p.Name, p.Kind, p.SchemaId)).ToArray(), ReturnKind = ReturnKind, ReturnSchemaId = ReturnSchemaId,
                Property = Property, Overrides = Overrides, Minutes = Minutes, Access = access, Invoke = definition.Invoke, DispatchToThread = DispatchToThread,
                StableHistoryId = CaseNodeId, CaseBindings = CaseArgumentsOnly ? definition.Responses : null,
                RepeatContent = call => definition.SelectResponse(call).DescribeContent(call) };
        }

        private bool HasTargets(Entity entity) => (string.IsNullOrEmpty(ReturnField) || entity.GetVariableDefinition(ReturnField) != null) &&
            FieldWrites.All(w => !string.IsNullOrEmpty(w.TargetEntityId) || w.TargetArgumentIndex >= 0 || entity.GetVariableDefinition(w.Field) != null) && MemberChanges.All(m => m.Function ?
                entity.AllOperations.Any(o => o.Matches(m.Name)) : entity.GetVariableDefinition(m.Name) != null);

        private OperationDefinition SelectResponse(Invocation invocation)
        {
            if (Responses.Length == 0) return this;
            int index = Array.FindIndex(Responses, response => response.Matches(invocation) &&
                (Code != "inspectPhoto" && string.IsNullOrEmpty(response.partId) || response.variantId == invocation.InspectionVariant));
            if (index < 0) throw new CommandException("현재 소재/상황에 해당하는 응답이 없습니다.");
            ActionResponseDefinition response = Responses[index];
            var selected = Copy(); selected.Responses = Array.Empty<ActionResponseDefinition>();
            selected.responseIndex = index;
            selected.responseId = response.variantId;
            selected.Reports = Reports.Concat(response.reports).ToArray(); selected.Discoveries = Discoveries.Concat(response.discoveries).ToArray();
            selected.FieldWrites = FieldWrites.Concat(response.writes).ToArray(); selected.Result = response.result.Copy();
            selected.StoryEffects = selected.StoryEffects.FollowedBy(response.effects.Copy());
            selected.ReportEffects = selected.ReportEffects.FollowedBy(response.onReport?.Copy() ?? new StoryEffects());
            selected.MemberChanges = selected.MemberChanges.Concat(response.memberChanges ?? Array.Empty<MemberToggle>()).ToArray();
            return selected;
        }

        private IEnumerable<(Entity Target, OperationFieldWrite Definition, Datum Value)> Assignments(Invocation call) =>
            FieldWrites.SelectMany(write =>
            {
                if (!string.IsNullOrEmpty(write.TargetEntityId))
                    return new[] { (call.Runtime.Entity(write.TargetEntityId), write, write.ArgumentIndex >= 0 ? call.Arguments[write.ArgumentIndex] : write.Value) };
                Datum[] subjects = write.TargetArgumentIndex < 0 ? new[] { call.Runtime.Reference(call.Target) } :
                    call.Arguments[write.TargetArgumentIndex].kind == DataKind.Array
                        ? call.Arguments[write.TargetArgumentIndex].Elements : new[] { call.Arguments[write.TargetArgumentIndex] };
                return subjects.Select(subject => (call.Runtime.Entity(subject.id), write,
                    write.ArgumentIndex >= 0 ? call.Arguments[write.ArgumentIndex] : write.Value));
            });

        private string DescribeContent(Invocation call)
        {
            KernelRuntime runtime = call.Runtime;
            var content = new CommandFingerprint();
            if (string.IsNullOrEmpty(responseId)) content.Add(responseIndex); else content.Add(responseId);
            content.Add(ReturnField); content.Add(ReturnEntityId);
            content.Add(!string.IsNullOrEmpty(ReturnField) ? call.Target.GetValue(ReturnField) :
                !string.IsNullOrEmpty(ReturnEntityId) ? runtime.Reference(runtime.Entity(ReturnEntityId)) : Result);
            foreach (ObservationDefinition report in Reports)
            {
                string subjectId = string.IsNullOrEmpty(report.subjectId) ? call.Target.Id : report.subjectId;
                content.Add("report"); content.Add(subjectId); content.Add(report.field); content.Add(report.keywordId);
                content.Add(report.sourceId); content.Add(report.source); content.Add(report.sourceKey);
                content.Add(report.statement); content.Add(report.statementKey); content.Add((int)report.kind);
                content.Add(report.aboutTime?.ToString()); content.Add(report.observedAt?.ToString());
                content.Add(report.useCurrentField
                    ? (runtime.Entity(subjectId) ?? throw new CommandException("관측 대상이 없습니다.")).GetValue(report.field)
                    : report.value);
            }
            foreach (var write in Assignments(call))
            {
                Entity target = write.Target ?? throw new CommandException("행동 대상이 없습니다.");
                content.Add("write"); content.Add(target.Id); content.Add(write.Definition.Field);
                content.Add(write.Value); content.Add(target.GetValue(write.Definition.Field));
            }
            foreach (string id in Discoveries) { content.Add("discover"); content.Add(id); }
            foreach (string incident in Incidents) { content.Add("incident"); content.Add(incident); }
            foreach (string flag in UnlockFacts) { content.Add("fact"); content.Add(flag); content.Add(runtime.KnowsFlag(flag) ? 1 : 0); }
            foreach (string authority in GrantAuthorities)
            { content.Add("authority"); content.Add(authority); content.Add(runtime.HasAuthority(authority) ? 1 : 0); }
            foreach (TriggerValue effect in StoryEffects.triggers)
            {
                content.Add("trigger"); content.Add(effect.id);
                content.Add(effect.value ? 1 : 0); content.Add(runtime.GetTrigger(effect.id) ? 1 : 0);
            }
            foreach (QuestProgress effect in StoryEffects.quests)
            {
                QuestProgress current = runtime.GetQuest(effect.id);
                content.Add("quest"); content.Add(effect.id); content.Add(effect.stage); content.Add((int)effect.status);
                content.Add(current.stage); content.Add((int)current.status);
            }
            foreach (StoryEffects effects in new[] { StoryEffects, ReportEffects })
            {
                foreach (string id in effects.withdrawEvidence) { content.Add("withdraw"); content.Add(id); }
                foreach (string name in effects.releaseReferences) { content.Add("release"); content.Add(name); }
            }
            foreach (TriggerValue effect in ReportEffects.triggers)
            { content.Add("report-trigger"); content.Add(effect.id); content.Add(effect.value ? 1 : 0); }
            foreach (QuestProgress effect in ReportEffects.quests)
            { content.Add("report-quest"); content.Add(effect.id); content.Add(effect.stage); content.Add((int)effect.status); }
            foreach (MemberToggle change in MemberChanges)
            {
                content.Add("member"); content.Add(change.Name); content.Add(change.Function ? 1 : 0); content.Add(change.Enabled ? 1 : 0);
                bool enabled = change.Function ? call.Target.Find(change.Name) != null : call.Target.FindVariable(change.Name) != null;
                content.Add(enabled ? 1 : 0);
            }
            return content.Finish();
        }

        private Datum Invoke(Invocation invocation)
        {
            OperationDefinition selected = SelectResponse(invocation);
            if (selected != this) return selected.Invoke(invocation);
            Entity target = invocation.Target; KernelRuntime runtime = invocation.Runtime;
            if (!HasTargets(target)) throw new CommandException("함수에 필요한 인스턴스 멤버가 없습니다: " + Code);
            runtime.ValidateReports(invocation, Reports, Discoveries);
            Datum returned = string.IsNullOrEmpty(ReturnEntityId) ? null : runtime.Reference(runtime.Entity(ReturnEntityId));
            var writes = Assignments(invocation).ToArray();
            foreach (var write in writes)
            {
                VariableDefinition field = write.Target?.GetVariableDefinition(write.Definition.Field) ?? throw new CommandException("행동 대상의 변수가 없습니다: " + write.Definition.Field);
                if (field.Getter != null || (write.Value.kind != DataKind.Empty && !runtime.Schemas.Accepts(field.Kind, field.SchemaId, write.Value, runtime.Entity)))
                    throw new CommandException("함수의 변수 변경 자료형이 맞지 않습니다: " + field.Code);
            }
            // Validate every write before changing values, knowledge, or available conversation topics.
            foreach (var write in writes) write.Target.SetValue(write.Definition.Field, write.Value);
            runtime.GrantKnowledge(UnlockFacts, GrantAuthorities);
            runtime.ApplyStoryEffects(StoryEffects);
            foreach (MemberToggle change in MemberChanges)
                if (change.Function) target.SetFunctionEnabled(change.Name, change.Enabled); else target.SetVariableEnabled(change.Name, change.Enabled);
            runtime.ApplyReports(invocation, Reports, Discoveries, Incidents);
            runtime.ApplyReportEffects(ReportEffects);
            invocation.CompletedContent = () => DescribeContent(invocation);
            Datum value = !string.IsNullOrEmpty(ReturnField) ? target.GetValue(ReturnField) : returned ?? Result.Copy();
            if ((value.kind == DataKind.Text || (Code == "combine" && value.kind == DataKind.Item && value.authoredNarrative)) &&
                string.IsNullOrEmpty(ReturnField) && returned == null)
            {
                value.authoredNarrative = true;
                runtime.EncounterTextReferences(runtime.NarrativeText(value), target.Label);
            }
            return value;
        }
    }
}
