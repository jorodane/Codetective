using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Codetective.Operations
{
    public sealed partial class KernelRuntime
    {
        private readonly Dictionary<string, Entity> roots = new Dictionary<string, Entity>(StringComparer.Ordinal);
        private readonly Dictionary<string, Entity> entities = new Dictionary<string, Entity>(StringComparer.Ordinal);
        private readonly Dictionary<string, DataSlot> data = new Dictionary<string, DataSlot>(StringComparer.Ordinal);
        private readonly Dictionary<string, Protocol> protocols = new Dictionary<string, Protocol>(StringComparer.Ordinal);
        private int nextDataId = 1;
        private int budget;
        private int depth;
        private const string FrozenCipherScope = "\u0001cipher";
        public int Revision { get; private set; }
        private bool actionsFirst = true;
        public bool ActionsFirst
        {
            get => actionsFirst;
            set
            {
                if (actionsFirst == value) return;
                actionsFirst = value;
                Revision++;
            }
        }

        public readonly HashSet<string> Facts = new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> Authorities = new HashSet<string>(StringComparer.Ordinal);
        public readonly List<ThreadAgent> Threads = new List<ThreadAgent>();
        public readonly List<ConsultationLine> Consultation = new List<ConsultationLine>();
        public readonly HashSet<string> RecordedClues = new HashSet<string>(StringComparer.Ordinal);
        public IReadOnlyDictionary<string, DataSlot> Data => data;
        public IReadOnlyDictionary<string, Protocol> Protocols => protocols;
        public string CampaignId { get; set; } = "";
        public bool DryRun { get; private set; }
        public event Action<string> Message;
        public event Action<string, string> SceneActionRequested;
        public event Action DayEnded;
        public event Action<bool> TerminalCommandEvaluated;

        public const string Help = "<name> = <target> : register or update a substitution\n" +
            "Click an object reference, type its displayed name, or select it from the permissions list.\nfree <name> : discard a substitution\n" +
            "answer <choice> : respond to the current question (or enter just the choice)\nhelp : list commands\n\n" +
            "Assign references to existing objects; new/malloc are unavailable.\n" +
            "object. lists currently available commands.\nname = target\nname = object.command(input)\n" +
            "For example, name the headquarters reference office and enter office.requestCoffee().\n" +
            "Click a room on the map to insert it. Send thread01.move(place) and check thread01.status.\n" +
            "Use thread01.pickUp(item), thread01.drop(item) and thread01.inventory to manage items.\n" +
            "Use items with door.open(key) or cover.disassemble(tool).\n" +
            "Use tool = combine(part1, part2) to bind the finished item when the field report arrives.\n" +
            "Save a program and digital file in the library, then use report = program.run(file). Use program.run(file, reference) for comparisons. Analysis leaves field Threads available.\n" +
            "Turn and examine a document or tool with item.examine().\n" +
            "Click a part to choose an available tool from the command list and send the order.\n" +
            "Inspect a picture with photo.view(). Review a silent transcript with recording.play().\n" +
            "Protocol editor: protocol recon(Place target) { return target.inspect(); }";

        public void Register(Entity entity, params string[] rootAliases) => Register(entity, true, rootAliases);
        public void Register(Entity entity, bool initiallyKnown, params string[] rootAliases)
        {
            foreach (string alias in entity.AllNames.Concat(rootAliases))
            {
                if (!CommandVocabulary.ValidObjectName(alias) ||
                    data.ContainsKey(alias) || protocols.ContainsKey(alias)) throw new CommandException("객체 이름이 유효하지 않거나 예약된 이름입니다: " + alias);
                if (roots.TryGetValue(alias, out Entity other) && other != entity) throw new CommandException("객체 별칭이 중복됩니다: " + alias);
            }
            IndexEntity(entity, new HashSet<Entity>());
            foreach (string alias in entity.AllNames.Concat(rootAliases)) roots[alias] = entity;
            if (initiallyKnown)
            {
                var pending = new Stack<Entity>(); var visited = new HashSet<Entity>(); pending.Push(entity);
                while (pending.Count > 0)
                {
                    Entity initial = pending.Pop(); if (!visited.Add(initial)) continue;
                    Discover(initial.Id, "초기 작전망", true);
                    foreach (Entity child in initial.Children.Values) pending.Push(child);
                }
            }
            Revision++;
        }

        private void IndexEntity(Entity entity, HashSet<Entity> visited)
        {
            if (!visited.Add(entity)) return;
            if (string.IsNullOrWhiteSpace(entity.Id) || entity.Id.Length > 256) throw new CommandException("객체 ID가 유효하지 않습니다: " + entity.Id);
            if (entity.Schema == null) entity.Schema = Schemas.ForKind(entity.Kind);
            Schemas.Register(entity.Schema);
            if (entities.TryGetValue(entity.Id, out Entity other) && other != entity) throw new CommandException("객체 ID가 중복됩니다: " + entity.Id);
            entities[entity.Id] = entity;
            ConfigureInstance(entity);
            foreach (var child in entity.Children)
            {
                foreach (string name in child.Value.AllNames.Concat(new[] { child.Key }))
                    if (entity.FindVariable(name) != null || entity.Find(name) != null) throw new CommandException("하위 개체 이름이 멤버와 충돌합니다: " + name);
                IndexEntity(child.Value, visited);
            }
            entity.ValidateMembers();
        }

        public Entity Entity(string id) => !string.IsNullOrEmpty(id) && entities.TryGetValue(id, out Entity entity) ? entity : null;
        public ThreadAgent Agent(string id) => Threads.FirstOrDefault(t => t.Id == id);
        public void Report(string message) { Revision++; Message?.Invoke(message); }

        public DataSlot Allocate(string name)
        {
            name = Normalize(name);
            CheckName(name);
            if (data.ContainsKey(name)) throw new CommandException($"'{name}' 공간은 이미 할당되어 있습니다.");
            var slot = new DataSlot { id = nextDataId++, name = name };
            data.Add(name, slot);
            Revision++;
            return slot;
        }

        public void Store(string name, Datum value) => Store(name, value, false);
        public void StoreInitialReference(string name, Datum value) => Store(name, value, true);
        private void Store(string name, Datum value, bool initialReference)
        {
            name = Normalize(name);
            CheckName(name);
            data.TryGetValue(name, out DataSlot slot);
            if (!string.IsNullOrEmpty(slot?.declaredType))
            {
                Parameter type = DataTypes.Parameter(name, slot.declaredType);
                if (!Accepts(type, value)) throw new CommandException("치환 대상의 자료형이 다릅니다: " + slot.declaredType);
            }
            Datum normalized = NormalizeReference(value);
            bool local = !initialReference && PrepareLocalCopy(normalized, slot);
            slot ??= Allocate(name);
            if (analysis?.outputSlot == slot.id) analysis.outputSlot = 0;
            slot.value = normalized;
            slot.value.dispatchesCombination = slot.value.startsAnalysis = false;
            slot.localFile = local;
            if (local)
                foreach (var alias in data.Values.Where(s => !s.initialReference && s.value.CanReferenceEntity && s.value.id == normalized.id))
                    alias.localFile = true;
            slot.pendingCombination = false;
            slot.initialReference = initialReference;
            Revision++;
        }

        public bool Free(string name) { bool removed = data.Remove(Normalize(name)); if (removed) Revision++; return removed; }

        private void CheckName(string name)
        {
            if (!CommandParser.IsIdentifier(name)) throw new CommandException("이름은 글자 또는 _로 시작하고 글자·숫자·_만 사용하세요.");
            if (roots.ContainsKey(name) || protocols.ContainsKey(name) || CommandVocabulary.IsReservedKeyword(name) || CommandParser.IsAllocationKeyword(name) || IsScreenName(name))
                throw new CommandException("객체·프로토콜·예약 명령과 다른 데이터 이름을 사용하세요.");
        }

        public ExecutionResult Execute(string source) => ExecuteCommand(source, source, false, null);

        public ExecutionResult ExecuteLinkedInput(string source, string displayedSource, IReadOnlyList<DisplayedObjectReference> displayedReferences = null) =>
            ExecuteCommand(source, displayedSource, true, displayedReferences);

        private ExecutionResult ExecuteCommand(string source, string displayedSource, bool linkObjects, IReadOnlyList<DisplayedObjectReference> displayedReferences)
        {
            if (ConsoleOccupied) return ExecutionResult.Error(ConsoleBusyMessage);
            if (TerminalInputLocked) return ExecutionResult.Error(Text("terminal.dialogue.receiving", "수신 중입니다. 안내가 끝난 뒤 입력하세요."));
            bool topLevel = terminalCommandTrace == null && !string.IsNullOrWhiteSpace(source);
            TerminalConversationProgress contact = topLevel && TerminalConversationActive ? Conversation : null;
            if (topLevel && TryExecuteScreenCommand(source, out ExecutionResult screenResult, out bool cleared))
            {
                TerminalCommandEvaluated?.Invoke(screenResult.Success);
                if (!cleared)
                {
                    RecordConsoleCommand(contact, displayedSource);
                    RecordConsoleCommand(contact, displayedSource, screenResult);
                    NarrativeUpdated();
                }
                return screenResult;
            }
            TerminalCommandTrace previous = terminalCommandTrace;
            if (contact != null && ScriptedConversationActive) terminalCommandTrace = new TerminalCommandTrace();
            if (topLevel) RecordConsoleCommand(contact, displayedSource);
            try
            {
                ExecutionResult result = ExecuteTerminalCommand(source, linkObjects, displayedReferences);
                if (topLevel)
                {
                    TerminalCommandEvaluated?.Invoke(result.Success);
                    RecordConsoleCommand(contact, displayedSource, result);
                    if (terminalCommandTrace != null && Conversation == contact && ScriptedConversationActive) ObserveTerminalCommand(terminalCommandTrace, result);
                    NarrativeUpdated();
                }
                if (result.Success) CheckCaseOutcomes();
                return result;
            }
            finally { terminalCommandTrace = previous; }
        }
        private ExecutionResult ExecuteTerminalCommand(string source, bool linkObjects, IReadOnlyList<DisplayedObjectReference> displayedReferences)
        {
            if (string.IsNullOrWhiteSpace(source)) return ExecutionResult.Error("");
            if (source.IndexOfAny(new[] { '\r', '\n' }) >= 0) return ExecutionResult.Error("한 번에 한 줄만 입력하세요. 여러 줄은 프로토콜 편집창에서 작성하세요.");
            try
            {
                source = Normalize(source.Trim()).TrimEnd(';').TrimEnd();
                if (source.Length == 0) return ExecutionResult.Error("실행할 명령을 입력하세요.");
                TerminalAnswer shortAnswer = FindWaitingAnswer(source);
                if (shortAnswer != null) return AcceptTerminalAnswer(shortAnswer);
                string[] words = source.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                string keyword = CommandVocabulary.Keyword(words[0]);
                if (terminalCommandTrace != null) { terminalCommandTrace.keyword = keyword; terminalCommandTrace.argument = words.Length == 2 ? words[1] : ""; }
                if (keyword == "help") return words.Length == 1 ? ExecutionResult.Ok(HelpForLanguage) : ExecutionResult.Error("사용법: " + words[0]);
                if (keyword == "answer" && (words.Length == 1 ? TerminalAwaitingAnswer :
                    char.IsLetterOrDigit(words[1][0]) || words[1][0] == '_'))
                    return PrepareTerminalAnswer(words);
                if (keyword == "free")
                {
                    if (!CanUseTerminalKeyword(keyword)) throw new CommandException(TutorialPermissionMessage);
                    if (words.Length != 2) return ExecutionResult.Error($"사용법: {words[0]} 이름");
                    return Free(words[1]) ? ExecutionResult.Ok($"'{words[1]}' 치환 규칙을 폐기했습니다.") :
                        ExecutionResult.Error($"'{words[1]}'에 할당된 데이터가 없습니다.");
                }
                budget = 1024; depth = 0;
                if (linkObjects) source = EncodeDisplayedReferences(source, displayedReferences);
                Statement statement = new CommandParser(source).ReadSingle();
                if (linkObjects)
                {
                    if (statement.AssignPath != null) RequireLinkedObject(statement.AssignPath[0]);
                    RequireLinkedObjects(statement.Value);
                }
                RequireTutorialStatementPermission(statement);
                if (terminalCommandTrace != null) terminalCommandTrace.assigned = statement.Assign;
                Datum value = ExecuteStatement(statement, null, null);
                Revision++;
                ExecutionResult result = ExecutionResult.Ok(value.kind == DataKind.Empty ? "명령을 수행했습니다." : Format(value), value);
                if (value.kind == DataKind.Text && value.authoredNarrative) result.LinkedContent = NarrativeText(value);
                return result;
            }
            catch (CommandException error) { return ExecutionResult.Error(error.Message + " (" + CommandVocabulary.KeywordName("help", Language) + "로 사용법 확인)"); }
        }

        private void RequireLinkedObjects(Expression expression)
        {
            if (expression.Path != null && !IsCombination(expression) && (expression.Path.Length > 1 || !protocols.ContainsKey(expression.Path[0])))
                RequireLinkedObject(expression.Path[0]);
            foreach (Expression item in expression.Arguments ?? expression.Elements ?? Enumerable.Empty<Expression>()) RequireLinkedObjects(item);
        }

        private void RequireLinkedObject(string name)
        {
            if (roots.TryGetValue(name, out Entity thread) && thread.Kind == DataKind.Thread && Agent(thread.Id) != null && IsPlayerVisible(thread)) return;
            if (!data.ContainsKey(name) && (roots.ContainsKey(name) || IsDiscovered(name) && Entity(name) != null))
                throw new CommandException(Language == CommandLocale.Korean ? "화면에 표시된 이름을 입력하거나 객체 참조를 선택하세요." : "Type a displayed name or select its object reference.");
        }

        public ExecutionResult SaveProtocol(string source)
        {
            try
            {
                Protocol protocol = new CommandParser(source).ReadProtocol(source);
                ValidateProtocolTypes(protocol);
                if (roots.ContainsKey(protocol.Name) || data.ContainsKey(protocol.Name) ||
                    disks.Values.Any(d => d.slots.Any(s => s.name == protocol.Name)) || CommandVocabulary.IsReservedKeyword(protocol.Name) || CommandParser.IsAllocationKeyword(protocol.Name))
                    throw new CommandException("다른 객체·데이터·기본 명령과 다른 프로토콜 이름을 사용하세요.");
                protocols[protocol.Name] = protocol;
                Revision++;
                return ExecutionResult.Ok("프로토콜 저장: " + protocol.SignatureFor(Language));
            }
            catch (CommandException error) { return ExecutionResult.Error(error.Message); }
        }

        public ExecutionResult TestProtocol(string source, string call)
        {
            KernelRuntime sandbox = CopyWorld();
            ExecutionResult saved = sandbox.SaveProtocol(source);
            return saved.Success ? sandbox.Execute(call) : saved;
        }

        internal Datum ExecuteStatement(Statement statement, Dictionary<string, Datum> locals, string agent)
        {
            string previous = executingAgent; executingAgent = agent;
            try { return ExecuteStatementCore(statement, locals, agent); }
            finally { executingAgent = previous; }
        }
        private Datum ExecuteStatementCore(Statement statement, Dictionary<string, Datum> locals, string agent)
        {
            if (--budget < 0) throw new CommandException("한 번의 실행 예산(1024단계)을 초과했습니다.");
            if (locals == null && statement.Assign != null) CheckName(statement.Assign);
            if (!string.IsNullOrEmpty(statement.DeclaredType)) Schemas.ValidateType(statement.DeclaredType);
            Entity assignedEntity = null;
            VariableDefinition assignedField = null;
            if (statement.AssignPath != null)
            {
                assignedEntity = ResolveEntity(statement.AssignPath.Take(statement.AssignPath.Length - 1).ToArray(), locals);
                assignedField = CheckVariableWrite(assignedEntity, statement.AssignPath.Last(), locals);
            }
            if (statement.ValidateOnly) return Datum.Empty;
            Datum value = Evaluate(statement.Value, locals, agent);
            if (!string.IsNullOrEmpty(statement.DeclaredType) && !Accepts(DataTypes.Parameter(statement.Assign, statement.DeclaredType), value))
                throw new CommandException("선언한 치환 자료형과 대상이 다릅니다: " + statement.DeclaredType);
            if (assignedField != null)
            {
                if (value.kind != DataKind.Empty && !Schemas.Accepts(assignedField.Kind, assignedField.SchemaId, value, Entity))
                    throw new CommandException("변수에 저장할 자료형이 맞지 않습니다: " + assignedField.Code);
                assignedEntity.SetValue(assignedField.Code, value);
                Observe(new ObservationDefinition { subjectId = assignedEntity.Id, field = assignedField.Code, value = value, source = agent ?? "Kernel 명령" });
                Revision++;
            }
            if (statement.Assign != null)
            {
                if (locals != null) locals[statement.Assign] = value.Copy();
                else
                {
                    Store(statement.Assign, value);
                    if (value.startsAnalysis && analysis != null) analysis.outputSlot = data[statement.Assign].id;
                    if (value.dispatchesCombination)
                        data[statement.Assign].pendingCombination = true;
                    if (!string.IsNullOrEmpty(statement.DeclaredType)) data[statement.Assign].declaredType = statement.DeclaredType;
                    if ((value.kind == DataKind.Array || value.kind == DataKind.Dictionary) && !string.IsNullOrEmpty(data[statement.Assign].declaredType))
                        data[statement.Assign].value.schemaId = data[statement.Assign].declaredType;
                }
            }
            return value;
        }

        internal Datum Evaluate(Expression expression, Dictionary<string, Datum> locals, string agent, bool inspectOnly = false)
        {
            if (inspectOnly && expression.IsCall) throw new CommandException("행동을 실행하지 않고 입력값을 확인할 수 없습니다.");
            if (expression.Elements != null) return CollectionValue.Create(expression.Dictionary ? DataKind.Dictionary : DataKind.Array,
                expression.Elements.Select(e => Evaluate(e, locals, agent, inspectOnly)));
            if (expression.Literal != null) return expression.Literal.Copy();
            string[] path = expression.Path;
            if (expression.IsCall && path.Length == 1 && protocols.TryGetValue(path[0], out Protocol protocol))
                return RunProtocol(protocol, expression.Arguments.Select(e => Evaluate(e, locals, agent)).ToArray(), agent);
            if (expression.IsCall)
            {
                if (IsDayEnded && !DryRun) throw new CommandException("오늘의 업무 시간이 끝났습니다. 다음 날로 진행하세요.");
                var call = ResolveAction(expression, locals, agent);
                return ObserveEvidence(Invoke(call.Target, call.Operation, call.Arguments, agent), locals, agent, true);
            }
            if (path.Length == 1)
            {
                if (locals != null && locals.TryGetValue(path[0], out Datum local)) return PlayerValue(local, locals);
                if ((locals == null || !locals.ContainsKey(FrozenCipherScope)) && data.TryGetValue(path[0], out DataSlot slot)) return PlayerValue(slot.value, locals);
                if (protocols.ContainsKey(path[0])) return Datum.Ref(DataKind.Protocol, path[0], path[0]);
            }
            try
            {
                Entity target = ResolveEntity(path, locals);
                return Reference(target);
            }
            catch (CommandException)
            {
                if (path.Length < 2) throw;
                Entity target = ResolveEntity(path.Take(path.Length - 1).ToArray(), locals);
                VariableDefinition field = target.FindVariable(path.Last());
                if (field != null)
                {
                    CheckVariableAccess(target, field, locals);
                    Datum value = ReadPlayerField(target, field);
                    if (inspectOnly) return value;
                    if (!DryRun)
                        RememberCommand(CommandIdentity(target, field.Code + ":field", Array.Empty<Datum>()), CommandFingerprint.Value(value), agent);
                    return ObserveEvidence(value, locals, agent);
                }
                Operation property = target.Find(path.Last());
                if (property == null || !property.Property) throw new CommandException("알 수 없는 데이터/속성입니다: " + path.Last());
                CheckOperationAccess(target, property, locals);
                if (inspectOnly)
                {
                    if (!property.ReadOnly) throw new CommandException("행동을 실행하지 않고 입력값을 확인할 수 없습니다.");
                    Datum value = property.Invoke(new Invocation { Runtime = this, Target = target, Arguments = Array.Empty<Datum>() });
                    return TagReference((value ?? Datum.Empty).Copy());
                }
                return ObserveEvidence(Invoke(target, property, Array.Empty<Datum>(), agent), locals, agent, true);
            }
        }

        internal Entity ResolveEntity(string[] path, Dictionary<string, Datum> locals)
        {
            if (path.Length == 0) throw new CommandException("대상을 지정하세요.");
            Entity entity = null;
            if (CommandObjectReference.TryRead(path[0], out string id)) entity = Entity(id);
            else if (locals != null && locals.TryGetValue(path[0], out Datum local)) entity = ReferenceTarget(local);
            else if ((locals == null || !locals.ContainsKey(FrozenCipherScope)) && data.TryGetValue(path[0], out DataSlot slot)) entity = ReferenceTarget(slot.value);
            else if (!roots.TryGetValue(path[0], out entity) && IsDiscovered(path[0])) entity = Entity(path[0]);
            if (entity == null) throw new CommandException("알 수 없거나 비어 있는 대상입니다: " + (id ?? path[0]));
            CheckEntityAccess(entity, locals);
            for (int i = 1; i < path.Length; i++)
            {
                Entity child = string.IsNullOrEmpty(executingAgent) ? KnownChildren(entity).FirstOrDefault(p => p.Key == path[i] || p.Value.AllNames.Contains(path[i])).Value : entity.Child(path[i]);
                if (child == null && entity.FindVariable(path[i]) is VariableDefinition field)
                {
                    CheckVariableAccess(entity, field, locals);
                    child = ReferenceTarget(ReadPlayerField(entity, field));
                }
                entity = child;
                if (entity == null) throw new CommandException("알 수 없는 대상 경로입니다: " + path[i]);
                CheckEntityAccess(entity, locals);
            }
            return entity;
        }

        private Datum RunProtocol(Protocol protocol, Datum[] arguments, string agent)
        {
            if (++depth > 24) { depth--; throw new CommandException("프로토콜 호출 깊이(24)를 초과했습니다."); }
            try
            {
                Dictionary<string, Datum> locals = Bind(protocol, arguments, string.IsNullOrEmpty(agent) ? null : Agent(agent)?.CipherTable);
                foreach (Statement statement in protocol.Body)
                {
                    Datum value = ExecuteStatement(statement, locals, agent);
                    if (statement.Return) return value;
                }
                return Datum.Empty;
            }
            finally { depth--; }
        }

        internal Dictionary<string, Datum> Bind(Protocol protocol, Datum[] arguments, Dictionary<string, Datum> cipher = null)
        {
            Validate(protocol.Parameters, arguments, false);
            var locals = cipher == null ? new Dictionary<string, Datum>(StringComparer.Ordinal) : cipher.ToDictionary(p => p.Key, p => p.Value.Copy(), StringComparer.Ordinal);
            if (cipher != null) locals[FrozenCipherScope] = Datum.Empty;
            for (int i = 0; i < arguments.Length; i++) locals[protocol.Parameters[i].Name] = arguments[i].Copy();
            return locals;
        }

        private void Validate(Parameter[] parameters, Datum[] arguments, bool variadic)
        {
            if (arguments.Length < parameters.Length || (!variadic && arguments.Length != parameters.Length))
                throw new CommandException("입력 데이터 개수가 맞지 않습니다.");
            for (int i = 0; i < parameters.Length; i++)
                if (!Accepts(parameters[i], arguments[i]))
                    throw new CommandException($"{parameters[i].Name}에는 {parameters[i].TypeName(Language)} 데이터가 필요합니다. 현재: {TypeName(arguments[i])}");
        }

        private void CheckAccess(AccessRule rule, Dictionary<string, Datum> locals = null, Entity target = null)
        {
            string denial = rule.Denial(this, locals?.Values, target, true);
            if (denial != null) throw new CommandException(denial);
        }

        private void PrepareStep(ThreadAgent agent, Statement statement, Dictionary<string, Datum> locals)
        {
            Expression e = statement.Value;
            agent.Delay = 0;
            if (!e.IsCall || (e.Path.Length < 2 && !IsCombination(e))) return;
            var (target, operation, args) = ResolveAction(e, locals, executingAgent);
            // A protocol can move its own Thread, then run the next step at the destination.
            bool relocating = target.Id == agent.Id && operation.Code == "move" && args.Length == 1 && IsMapped(args[0].id);
            if (relocating || Physical(target, operation, args))
            {
                var site = relocating ? (room: args[0].id, holder: agent.Id) : WorkSite(target, operation, args);
                if (site.holder != "" && site.holder != agent.Id) throw new CommandException("다른 Thread가 물건을 소지하고 있습니다.");
                if (site.room.Length > 0 && site.room != agent.PlaceId)
                {
                    double travel = TravelMinutes(agent.Id, site.room);
                    if (travel < 0) throw new CommandException("확인된 이동 경로가 없습니다.");
                    Depart(agent, site.room, travel);
                    return;
                }
                CheckReach(agent, target, operation, args);
            }
            else if (target.Kind == DataKind.Place && fieldRooms.Count == 0) agent.Location = target.Label;
            var call = new Invocation { Runtime = this, Target = target, Arguments = args, AgentId = agent.Id };
            var variant = operation.CaseBindings?.FirstOrDefault(binding => binding.Matches(call));
            agent.Delay = variant?.workMinutes > 0 ? variant.workMinutes : Math.Max(0, operation.Minutes);
        }

        public IReadOnlyList<Completion> Complete(string source, bool composing = false, bool linkObjects = false,
            IReadOnlyList<DisplayedObjectReference> displayedReferences = null)
        {
            if (ConsoleOccupied) return Array.Empty<Completion>();
            Completion[] screenCommands = CompleteScreenPath(source, composing);
            if (screenCommands != null) return screenCommands;
            IReadOnlyList<Completion> candidates = Complete(source, composing, null, linkObjects, displayedReferences);
            Completion screen = ScreenRoot(source, composing);
            if (screen != null) candidates = candidates.Append(screen).ToArray();
            if (!commandExecutions.Any || string.IsNullOrEmpty(source) || (!source.Contains(".") && !source.Contains("("))) return candidates;
            bool insideArguments = ArgumentOpening(source) >= 0;
            foreach (Completion candidate in candidates)
            {
                if (candidate.Replacement.EndsWith("(", StringComparison.Ordinal) || candidate.Replacement.EndsWith(".", StringComparison.Ordinal)) continue;
                string proposed = insideArguments ? candidate.Replacement + ")" : candidate.Replacement;
                candidate.ExecutionRecord = FindCommandExecution(proposed, linkObjects, displayedReferences);
            }
            return candidates;
        }

        // A part mark in 조합(드라이버심(-), …) does not terminate the argument list.
        private static int ArgumentOpening(string input)
        {
            for (int i = input.Length - 1; i >= 0; i--)
            {
                if (input[i] == '(')
                {
                    // Keep the outer completion while a player is typing the sign.
                    if (i + 2 == input.Length && (input[i + 1] == '-' || input[i + 1] == '+') &&
                        i > 0 && input.LastIndexOf('(', i - 1) >= 0) continue;
                    return i;
                }
                if (input[i] != ')') continue;
                if (!CommandParser.PartMarkAt(input, i - 2)) return -1;
                i -= 2;
            }
            return -1;
        }

        private bool CanCombine(Dictionary<string, Datum> locals) =>
            (!IsDayEnded || DryRun) && discoveries.Keys.Select(Entity).Any(item =>
                item?.Kind == DataKind.Item && EntityDenial(item, locals) == null &&
                item.EffectiveOperations.Any(op => op.Code == "combine" && op.Parameters.Length == 1 &&
                    OperationDenial(item, op, locals) == null && (op.CaseBindings == null ||
                    ActiveCaseBindings(op).Any(binding => binding.argumentIds.Length == 1 &&
                        binding.argumentIds[0] != item.Id && Entity(binding.argumentIds[0])?.Kind == DataKind.Item))));

        private IReadOnlyList<Completion> Complete(string source, bool composing, Dictionary<string, Datum> locals, bool linkObjects = false,
            IReadOnlyList<DisplayedObjectReference> displayedReferences = null)
        {
            source = source ?? "";
            if (!linkObjects) displayedReferences = null;
            int equal = source.LastIndexOf('=');
            string leading = equal >= 0 ? source.Substring(0, equal + 1) : "";
            string input = source.Substring(equal + 1).TrimStart();
            leading += source.Substring(equal + 1, source.Substring(equal + 1).Length - input.Length);
            var tutorial = locals == null ? TutorialGoals() : null;
            bool canBind = HasTutorialPermission(tutorial, TerminalGoalKind.BindReference);
            bool dottedCaption = canBind && input.Contains(".") && UsableDisplayedReferences(displayedReferences).Any(r => Prefix(r.Label, input, composing));
            if (tutorial != null && equal >= 0 && (!canBind || input.Contains("(") || input.Contains(".") && !dottedCaption))
                return Array.Empty<Completion>();

            Completion[] CompleteNames(bool displayedOnly = false)
            {
                if (!canBind) return Array.Empty<Completion>();
                return AvailableValues(locals, input, composing, includeObjects: !linkObjects || tutorial == null, displayedReferences: displayedReferences).Where(v =>
                    (!displayedOnly || v.Displayed.HasValue) && Prefix(v.Name, input, composing) && (tutorial == null || v.Value.kind != DataKind.Protocol))
                    .OrderByDescending(v => v.Name == input).Select(v =>
                    {
                        Entity target = equal < 0 ? ReferenceTarget(v.Value) : null;
                        bool memberAccess = target != null && (tutorial == null || tutorial.Any(goal => goal.kind == TerminalGoalKind.Invoke && goal.targetId == target.Id));
                        return ValueCompletion(v, leading, memberAccess ? "." : "", linkObjects);
                    }).ToArray();
            }
            int open = ArgumentOpening(input);
            if (open >= 0)
            {
                if (tutorial != null) return Array.Empty<Completion>();
                int comma = input.LastIndexOf(',');
                int start = Math.Max(open, comma) + 1;
                string prefix = input.Substring(start).TrimStart();
                string before = leading + input.Substring(0, start) + input.Substring(start, input.Substring(start).Length - prefix.Length);
                Parameter[] expected = { new Parameter("input", DataKind.Any) };
                HashSet<string> boundArguments = null;
                string excludedId = null;
                string[] PreviousIds()
                {
                    if (start == open + 1) return Array.Empty<string>();
                    string prior = "arguments(" + input.Substring(open + 1, start - open - 2) + ")";
                    if (linkObjects) prior = EncodeDisplayedReferences(prior, displayedReferences, locals);
                    Expression priorCall = new CommandParser(prior).ReadSingle().Value;
                    if (linkObjects) foreach (Expression argument in priorCall.Arguments) RequireLinkedObjects(argument);
                    return priorCall.Arguments.Select(argument => Evaluate(argument, locals, executingAgent, inspectOnly: true).id).ToArray();
                }
                try
                {
                    string callText = input.Substring(0, open).Trim();
                    if (linkObjects) callText = EncodeDisplayedReferences(callText, displayedReferences, locals, statement: false);
                    string[] call = callText.Split('.').Select(part => part.Trim()).ToArray();
                    int argumentIndex = input.Substring(open + 1).Count(c => c == ',');
                    if (call.Length == 1 && protocols.TryGetValue(call[0], out Protocol p) && argumentIndex < p.Parameters.Length) expected = new[] { p.Parameters[argumentIndex] };
                    else if (call.Length == 1 && IsCombinationName(call[0]))
                    {
                        if (argumentIndex > 1 || !CanCombine(locals)) return Array.Empty<Completion>();
                        // Offer known items without giving away which pairs fit.
                        expected = new[] { new Parameter("part", DataKind.Item) };
                        if (argumentIndex == 1)
                        {
                            excludedId = PreviousIds().FirstOrDefault();
                            if (Entity(excludedId)?.Kind != DataKind.Item) return Array.Empty<Completion>();
                        }
                    }
                    else if (call.Length > 1)
                    {
                        if (linkObjects) RequireLinkedObject(call[0]);
                        Entity target = ResolveCompletionEntity(call.Take(call.Length - 1).ToArray(), locals);
                        Operation[] matching = target.EffectiveOperations.Where(o => !o.Property && o.Matches(call.Last())).ToArray();
                        Operation[] permitted = matching.Where(o => OperationDenial(target, o, locals) == null && argumentIndex < o.Parameters.Length).ToArray();
                        Parameter[] options = permitted.Where(o => o.CaseBindings == null && o.ArgumentCandidates == null)
                            .Select(o => o.Parameters[argumentIndex]).ToArray();
                        if (matching.Any(o => o.CaseBindings != null || o.ArgumentCandidates != null))
                        {
                            expected = options;
                            boundArguments = new HashSet<string>(StringComparer.Ordinal);
                            string[] previousIds = PreviousIds();
                            foreach (Operation action in permitted.Where(o => o.ArgumentCandidates != null))
                                boundArguments.UnionWith(action.ArgumentCandidates(this, previousIds));
                            foreach (Operation action in permitted.Where(o => o.CaseBindings != null))
                                foreach (ActionResponseDefinition binding in ActiveCaseBindings(action))
                                    if (binding.argumentIds.Length > previousIds.Length && binding.argumentIds.Take(previousIds.Length).SequenceEqual(previousIds))
                                        boundArguments.Add(binding.argumentIds[previousIds.Length]);
                        }
                        else if (options.Length > 0) expected = options;
                    }
                }
                catch (CommandException) when (IsCombinationName(input.Substring(0, open).Trim())) { return Array.Empty<Completion>(); }
                catch (CommandException) { }
                if (boundArguments == null && prefix.Contains(".") && !UsableDisplayedReferences(displayedReferences).Any(r => Prefix(r.Label, prefix, composing)))
                    return Complete(prefix, composing, locals, linkObjects, displayedReferences)
                        .Select(c => new Completion(c.Label, before + c.Replacement, c.DisplayedReference)).ToArray();
                return AvailableValues(locals, prefix, composing, boundObjects: boundArguments, displayedReferences: displayedReferences).Where(v =>
                        (excludedId == null || v.Value.id != excludedId) &&
                        (boundArguments?.Contains(v.Value.id) == true || expected.Any(p => Accepts(p, v.Value))) && Prefix(v.Name, prefix, composing))
                    .OrderByDescending(v => v.Name == prefix)
                    .Select(v => ValueCompletion(v, before, "", linkObjects)).ToArray();
            }
            int dot = input.LastIndexOf('.');
            if (dot >= 0)
            {
                string objectPath = input.Substring(0, dot);
                if (tutorial != null && (equal >= 0 || !HasTutorialPermission(tutorial, TerminalGoalKind.Invoke)))
                    return dottedCaption ? CompleteNames(true) : Array.Empty<Completion>();
                string prefix = input.Substring(dot + 1);
                try
                {
                    string resolvedPath = linkObjects ? EncodeDisplayedReferences(objectPath, displayedReferences, locals, statement: false) : objectPath;
                    string[] path = resolvedPath.Split('.').Select(part => part.Trim()).ToArray();
                    if (tutorial != null && path.Length > 1) return dottedCaption ? CompleteNames(true) : Array.Empty<Completion>();
                    if (linkObjects) RequireLinkedObject(path[0]);
                    Entity entity = ResolveCompletionEntity(path, locals);
                    var attributes = new List<Completion>();
                    var actions = new List<Completion>();
                    foreach (var child in KnownChildren(entity).Where(_ => tutorial == null))
                    {
                        string preferred = CommandVocabulary.Name(child.Key, child.Value.Names, Language);
                        string name = CommandVocabulary.Match(preferred, child.Value.AllNames.Concat(new[] { child.Key }), prefix, composing);
                        if (name != null && EntityDenial(child.Value, locals) == null)
                            attributes.Add(new Completion(name + " · " + Text(child.Value.LabelKey, child.Value.LabelFor(Language)), leading + objectPath + "." + name + (equal < 0 ? "." : "")));
                    }
                    foreach (VariableDefinition field in entity.Variables.Where(_ => tutorial == null))
                    {
                        string name = CommandVocabulary.Match(field.NameFor(Language), field.AllNames, prefix, composing);
                        if (name != null && VariableDenial(entity, field, locals) == null)
                            attributes.Add(new Completion(name + " : " + KindName(field.Kind) +
                                " · " + Text(field.LabelKey, field.LabelFor(Language)), leading + objectPath + "." + name));
                    }
                    foreach (Operation op in entity.EffectiveOperations)
                    {
                        if (tutorial != null && (op.Property || !TutorialAllowsOperation(tutorial, entity, op, op.Parameters.Length))) continue;
                        string name = CommandVocabulary.Match(op.NameFor(Language), op.AllNames, prefix, composing);
                        if (name != null && (!IsDayEnded || DryRun || op.Property) && OperationDenial(entity, op, locals) == null)
                        {
                            var group = op.Property ? attributes : actions;
                            group.Add(new Completion(op.SignatureFor(Language, name) + " · " + op.LabelFor(Language),
                                leading + objectPath + "." + name + (op.Property ? "" : op.Parameters.Length == 0 && !op.Variadic ? "()" : "(")));
                        }
                    }
                    var output = ActionsFirst ? actions : attributes;
                    output.AddRange(ActionsFirst ? attributes : actions);
                    return dottedCaption ? output.Concat(CompleteNames(true)).ToArray() : output;
                }
                catch (CommandException)
                {
                    // A caption may itself contain a dot (e.g. Dr. Hale).
                    // In that case the unfinished caption is still a name.
                    return dottedCaption ? CompleteNames(true) : Array.Empty<Completion>();
                }
            }
            string combine = CommandVocabulary.Match(CommandVocabulary.KeywordName("combine", Language),
                CommandVocabulary.KeywordNames("combine"), input, composing);
            if (tutorial == null && combine != null && IsCombinationName(combine) && CanCombine(locals))
                return CompleteNames().Append(new Completion(combine + (Language == CommandLocale.Korean ?
                    "(물건, 물건) · 부품 조합" : "(Item, Item) · Combine parts"), leading + combine + "(")).ToArray();
            return CompleteNames();
        }

        private readonly struct CompletionValue
        {
            public readonly string Name;
            public readonly Datum Value;
            public readonly bool IsObject;
            public readonly DisplayedObjectReference? Displayed;
            public CompletionValue(string name, Datum value, bool isObject = false, DisplayedObjectReference? displayed = null)
            { Name = name; Value = value; IsObject = isObject; Displayed = displayed; }
        }

        private Completion ValueCompletion(CompletionValue candidate, string before, string after, bool linkObjects)
        {
            string type = candidate.Value.CanReferenceEntity && AvailableFile(candidate.Value.id) != null ?
                TypeName(candidate.Value) : KindName(candidate.Value.kind);
            string label = candidate.Name + " : " + type;
            if (candidate.Displayed.HasValue) label += Language == CommandLocale.Korean ? " · 화면 단서" : " · Displayed clue";
            else if (linkObjects && candidate.IsObject && data.ContainsKey(candidate.Name)) label += Language == CommandLocale.Korean ? " · 객체" : " · Object";
            // Using key existence to decide whether to emit a token would
            // silently turn a selected object into a same-named substitution.
            string spelling = linkObjects && candidate.IsObject ? CommandObjectReference.Write(candidate.Value.id) : candidate.Name;
            return new Completion(label, before + spelling + after, candidate.Displayed);
        }

        private IEnumerable<CompletionValue> AvailableValues(Dictionary<string, Datum> locals, string prefix, bool composing,
            bool includeObjects = true, ISet<string> boundObjects = null, IReadOnlyList<DisplayedObjectReference> displayedReferences = null)
        {
            if (locals != null) foreach (var local in locals) if (!local.Key.StartsWith("\u0001", StringComparison.Ordinal) && PlayerValueVisible(local.Value, locals)) yield return new CompletionValue(local.Key, local.Value);
            foreach (var slot in data)
                if ((locals == null || !locals.ContainsKey(slot.Key)) && PlayerValueVisible(slot.Value.value, locals)) yield return new CompletionValue(slot.Key, slot.Value.value);
            DisplayedObjectReference[] displayed = UsableDisplayedReferences(displayedReferences).Where(reference => Prefix(reference.Label, prefix, composing)).ToArray();
            foreach (DisplayedObjectReference reference in displayed)
                yield return new CompletionValue(reference.Label, Reference(Entity(reference.Id)), true, reference);
            if (includeObjects) foreach (var root in roots.Concat(entities.Where(e => IsDiscovered(e.Key) && !roots.ContainsKey(e.Key) &&
                (boundObjects?.Contains(e.Key) == true || discoveries[e.Key].source != "초기 작전망") &&
                !data.Values.Any(s => s.value.CanReferenceEntity && s.value.id == e.Key))))
                if (root.Key == root.Value.Id && EntityDenial(root.Value) == null)
                {
                    string name = CommandVocabulary.Match(root.Value.NameFor(Language), root.Value.AllNames.Concat(roots.Where(r => r.Value == root.Value).Select(r => r.Key)), prefix, composing);
                    if (name != null && (locals == null || !locals.ContainsKey(name)) &&
                        !displayed.Any(reference => reference.Id == root.Value.Id && reference.Label == name))
                        yield return new CompletionValue(name, Reference(root.Value), true);
                }
            foreach (var protocol in protocols)
                yield return new CompletionValue(protocol.Key, Datum.Ref(DataKind.Protocol, protocol.Key, protocol.Key));
        }

        internal static bool Prefix(string candidate, string prefix, bool composing) =>
            (composing ? candidate.Normalize(NormalizationForm.FormKD) : candidate)
                .StartsWith(composing ? prefix.Normalize(NormalizationForm.FormKD) : prefix, StringComparison.Ordinal);

        private static string Normalize(string value) => (value ?? "").Normalize(NormalizationForm.FormC);
    }
}
