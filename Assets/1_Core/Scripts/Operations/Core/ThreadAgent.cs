using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    internal sealed class ProtocolFrame
    {
        public Protocol Protocol;
        public Dictionary<string, Datum> Locals;
        public int Cursor;
        public string ReturnTarget;
    }

    public sealed class ThreadAgent
    {
        public string Id { get; }
        public AgentState State { get; internal set; }
        public string Message { get; internal set; } = "명령 대기";
        public Datum Report { get; internal set; } = Datum.Empty;
        public string Location { get; internal set; } = "비공개 대기 지점";
        public string PlaceId { get; internal set; } = "";
        public string DestinationId { get; internal set; } = "";
        public bool Travelling => !string.IsNullOrEmpty(DestinationId);
        public double MinutesLeft => State == AgentState.Executing || State == AgentState.Waiting ? Math.Max(0, Delay) : 0;
        internal readonly List<ProtocolFrame> Frames = new List<ProtocolFrame>();
        internal double Delay = -1;
        internal string SceneAction;
        public string TransferItemId { get; internal set; }
        public bool IsTransferring => !string.IsNullOrEmpty(TransferItemId);
        internal string ReplyConversationId;
        internal readonly List<ObservationRecord> Observations = new List<ObservationRecord>();
        internal readonly List<StoryEffects> ReportEffects = new List<StoryEffects>();
        internal readonly List<string> Discoveries = new List<string>();
        internal readonly List<DiscoveryRecord> IdentityHints = new List<DiscoveryRecord>();
        internal readonly Dictionary<string, Datum> CipherTable = new Dictionary<string, Datum>(StringComparer.Ordinal);
        internal readonly HashSet<string> KnowledgeFlags = new HashSet<string>(StringComparer.Ordinal);
        internal readonly HashSet<string> GrantedAuthorities = new HashSet<string>(StringComparer.Ordinal);
        internal readonly CommandExecutionHistory CommandExecutions = new CommandExecutionHistory();
        public string ProtocolName => Frames.Count > 0 ? Frames[0].Protocol.Name : SceneAction ?? "";
        public string CurrentCommand
        {
            get
            {
                if (Frames.Count == 0) return SceneAction ?? "";
                ProtocolFrame frame = Frames.Last();
                if (frame.Cursor >= frame.Protocol.Body.Count) return "반환 준비";
                Statement statement = frame.Protocol.Body[frame.Cursor];
                return statement.Return ? "return" : statement.Value.Path == null ? "데이터 대입" : string.Join(".", statement.Value.Path);
            }
        }
        public ThreadAgent(string id) { Id = id; }
    }

    public sealed partial class KernelRuntime
    {
        public Datum StartProtocol(string id, string protocolName, Datum[] arguments)
        {
            RequireConsole();
            ThreadAgent agent = Agent(id);
            if (agent == null || agent.State != AgentState.Ready) throw new CommandException("해당 Thread는 대기 상태가 아닙니다.");
            if (!protocols.TryGetValue(protocolName, out Protocol protocol)) throw new CommandException("저장된 프로토콜이 없습니다: " + protocolName);
            agent.CipherTable.Clear(); foreach (var pair in data) agent.CipherTable[pair.Key] = pair.Value.value.Copy();
            Dictionary<string, Datum> locals = Bind(protocol, arguments, agent.CipherTable);
            agent.Frames.Clear();
            agent.Observations.Clear(); agent.Discoveries.Clear(); agent.IdentityHints.Clear();
            agent.ReportEffects.Clear();
            agent.KnowledgeFlags.Clear(); agent.GrantedAuthorities.Clear();
            agent.CommandExecutions.Clear();
            // Each running operation keeps its authored source, independently of later edits.
            Protocol snapshot = new CommandParser(protocol.Source).ReadProtocol(protocol.Source, legacyDeclarations: true);
            agent.Frames.Add(new ProtocolFrame { Protocol = snapshot, Locals = locals });
            agent.Delay = -1;
            agent.State = AgentState.Executing;
            agent.Message = "프로토콜 수행: " + protocolName;
            Report(agent.Id + ": " + agent.Message);
            return Datum.Ref(DataKind.Task, id, id + " / " + protocolName);
        }

        public void Interrupt(string id, string reason)
        {
            ThreadAgent agent = Agent(id);
            if (agent == null || agent.State != AgentState.Executing || agent.IsTransferring) return;
            agent.State = AgentState.Waiting;
            agent.Message = reason;
            InspectionReport(agent, reason);
            Report(id + " / WAITING: " + reason);
        }

        public void Disconnect(string id)
        {
            ThreadAgent agent = Agent(id);
            if (agent == null) return;
            ResolveCombinationSlot(id, null);
            RefreshFieldSight();
            agent.DestinationId = "";
            if (agent.IsTransferring) ParcelRevision++;
            agent.SceneAction = agent.TransferItemId = null;
            agent.State = AgentState.Disconnected;
            agent.ReplyConversationId = null;
            agent.Message = "통신 두절";
            Revision++;
            NarrativeUpdated();
            InspectionReport(agent, agent.Message);
            Report(id + ": 통신 두절");
        }

        public void Resume(string id)
        {
            RequireConsole();
            ThreadAgent agent = Agent(id);
            if (agent == null || agent.State != AgentState.Waiting || agent.SceneAction != null)
                throw new CommandException("재개 가능한 프로토콜이 없습니다.");
            agent.State = AgentState.Executing;
            agent.Message = "명령 재개";
        }

        public void Recall(string id)
        {
            RequireConsole();
            ThreadAgent agent = Agent(id);
            if (agent == null || agent.State == AgentState.Disconnected) throw new CommandException("Thread와 통신할 수 없습니다.");
            if (agent.SceneAction != null) throw new CommandException("현장 전달 중에는 완료 보고를 기다리세요.");
            ResolveCombinationSlot(id, null);
            agent.Frames.Clear();
            agent.State = AgentState.Ready;
            agent.ReplyConversationId = null;
            agent.Observations.Clear(); agent.Discoveries.Clear(); agent.IdentityHints.Clear(); agent.CipherTable.Clear();
            agent.ReportEffects.Clear();
            agent.KnowledgeFlags.Clear(); agent.GrantedAuthorities.Clear();
            agent.CommandExecutions.Clear();
            agent.DestinationId = "";
            agent.Delay = -1;
            agent.Message = "복귀 완료";
            InspectionReport(agent, agent.Message);
            Revision++; RefreshFieldSight();
        }

        private void TickAgent(ThreadAgent agent, double minutes)
        {
            int steps = 0;
            while (agent.State == AgentState.Executing && ++steps <= 1024)
            {
                if (agent.IsTransferring)
                {
                    agent.Delay -= minutes;
                    if (agent.Delay <= MinuteEpsilon) ReachHeadquarters(agent);
                    return;
                }
                if (agent.Travelling)
                {
                    if (agent.Delay > minutes + MinuteEpsilon) { agent.Delay -= minutes; return; }
                    minutes = Math.Max(0, minutes - agent.Delay);
                    Arrive(agent);
                    if (agent.State != AgentState.Executing) return;
                }
                if (agent.Frames.Count == 0) { FinishAgent(agent, Datum.Empty); return; }
                ProtocolFrame frame = agent.Frames.Last();
                if (frame.Cursor >= frame.Protocol.Body.Count) { ReturnFrame(agent, Datum.Empty); continue; }
                Statement statement = frame.Protocol.Body[frame.Cursor];
                try
                {
                    if (agent.Delay < 0)
                    {
                        string previous = executingAgent; executingAgent = agent.Id;
                        try
                        {
                            PrepareStep(agent, statement, frame.Locals);
                        }
                        finally { executingAgent = previous; }
                        if (agent.Travelling) continue;
                        agent.Message = "수행 중: " + agent.CurrentCommand;
                    }
                    if (agent.Delay > minutes + MinuteEpsilon) { agent.Delay -= minutes; return; }
                    minutes = Math.Max(0, minutes - agent.Delay);
                    agent.Delay = -1;
                    Expression call = statement.Value;
                    if (!statement.Return && call.IsCall && call.Path.Length == 1 && protocols.TryGetValue(call.Path[0], out Protocol child))
                    {
                        if (agent.Frames.Count >= 24) throw new CommandException("프로토콜 호출 깊이(24)를 초과했습니다.");
                        Datum[] args;
                        string previous = executingAgent; executingAgent = agent.Id;
                        try { args = call.Arguments.Select(e => Evaluate(e, frame.Locals, agent.Id)).ToArray(); }
                        finally { executingAgent = previous; }
                        var locals = Bind(child, args, agent.CipherTable);
                        frame.Cursor++;
                        agent.Frames.Add(new ProtocolFrame { Protocol = new CommandParser(child.Source).ReadProtocol(child.Source, legacyDeclarations: true),
                            Locals = locals, ReturnTarget = statement.Assign });
                        continue;
                    }
                    budget = 1024; depth = 0;
                    Datum value = ExecuteStatement(statement, frame.Locals, agent.Id);
                    // A following move can begin in the very same tick. Record the room after
                    // this step (e.g. picking up a tool) while the Thread is still there.
                    RefreshFieldSight();
                    frame.Cursor++;
                    if (statement.Return) ReturnFrame(agent, value);
                }
                catch (CommandException error)
                {
                    // Re-plan a field assignment after the commander corrects a location or a missing tool.
                    agent.Delay = fieldRooms.Count > 0 ? -1 : 0;
                    agent.State = AgentState.Waiting;
                    agent.Message = error.Message;
                    InspectionReport(agent, agent.Message);
                    Report(agent.Id + " / WAITING: " + error.Message);
                    return;
                }
            }
            if (steps > 1024 && agent.State == AgentState.Executing)
                Interrupt(agent.Id, "단계 예산을 초과했습니다. 프로토콜을 확인하세요.");
        }

        private void ReturnFrame(ThreadAgent agent, Datum value)
        {
            ProtocolFrame finished = agent.Frames.Last();
            agent.Frames.RemoveAt(agent.Frames.Count - 1);
            if (agent.Frames.Count == 0) FinishAgent(agent, value);
            else if (finished.ReturnTarget != null) agent.Frames.Last().Locals[finished.ReturnTarget] = value.Copy();
        }

        // Only the original assignment awaits this report. Freeing or overwriting
        // the slot while the Thread works must not resurrect an old binding.
        private string ResolveCombinationSlot(string threadId, Datum product)
        {
            DataSlot slot = data.Values.FirstOrDefault(s => s.pendingCombination && s.value.kind == DataKind.Task && s.value.id == threadId);
            if (slot == null) return null;
            if (product?.kind != DataKind.Item) { Free(slot.name); return null; }
            Store(slot.name, product);
            return slot.name;
        }

        private void FinishAgent(ThreadAgent agent, Datum value)
        {
            string replyTo = agent.ReplyConversationId;
            agent.ReplyConversationId = null;
            foreach (string id in agent.Discoveries)
                if (placements.TryGetValue(id, out var p) && p.handToThread && !IsDiscovered(id) && p.placeId == agent.PlaceId)
                    ReceiveTool(agent, Reference(Entity(id)));
            DeliverAgentKnowledge(agent);
            Datum narrative = value.authoredNarrative ? value : null;
            if (value.kind == DataKind.Item && narrative != null) value = Reference(Entity(value.id));
            string bound = ResolveCombinationSlot(agent.Id, value);
            agent.CommandExecutions.PublishTo(commandExecutions);
            if (dayLedger != null) dayLedger.completedThreadTasks++;
            agent.Frames.Clear();
            agent.State = AgentState.Ready;
            agent.Report = value.Copy();
            agent.Message = "수행 완료: " + value;
            if (value.kind != DataKind.Empty)
            {
                CollectEvidence(value, agent.Id, true, true, false);
            }
            foreach (StoryEffects effects in agent.ReportEffects) ApplyStoryEffects(effects);
            if (agent.ReportEffects.Any(effects => effects.disconnectReportingThread)) Disconnect(agent.Id);
            agent.ReportEffects.Clear();
            if (ActiveInspection?.ReportingAgent == agent.Id)
                InspectionReport(agent, narrative != null ? NarrativeText(narrative).Text : Format(value));
            // A dispatched action returns after the command echo. Preserve clickable spans in
            // the console, without echoing unrelated clinic, system or mail notifications.
            if (narrative != null || bound != null)
            {
                string response = narrative == null ? null : NarrativeText(narrative).ToSource();
                string line = agent.Id + " › " + response;
                if (bound != null && data.TryGetValue(bound, out DataSlot slot) && slot.value.id == value.id)
                    line += (narrative == null ? "" : "\n") + bound + " = " + Format(value);
                if (analysis?.OccupiesConsole != true && response != null && !string.IsNullOrEmpty(replyTo) &&
                    terminalConversationProgress.TryGetValue(replyTo, out var contact))
                {
                    // Keep the answer in the original call, including after a save or hangup.
                    AddConversationLog(contact, new TerminalConversationLog { text = response, complete = true, authored = true });
                    if (!TerminalConversationActive || Conversation != contact)
                        RecordGeneral(new TerminalConsoleEntry { text = line, response = true, linked = true });
                }
                else if (!QueueFieldReport(line)) RecordFieldReport(line);
            }
            else if (analysis?.OccupiesConsole == true)
                QueueFieldReport(agent.Id + " › " + Format(value));
            RefreshFieldSight();
            CheckCaseOutcomes();
            Report(agent.Id + ": " + agent.Message);
        }

        public Datum RequestCoffee()
        {
            RequireConsole();
            if (DeliveryBusy) throw new CommandException("보안 전달이 진행 중입니다.");
            ThreadAgent agent = Threads.FirstOrDefault(t => t.State == AgentState.Ready);
            if (agent == null) throw new CommandException("활동 가능한 Thread가 없습니다.");
            agent.SceneAction = "coffee";
            agent.State = AgentState.Waiting;
            agent.Message = "보안 절차에 따라 커피 전달 중";
            if (DryRun) CompleteCoffee(agent.Id);
            else SceneActionRequested?.Invoke(agent.Id, "coffee");
            return Datum.Ref(DataKind.Task, agent.Id, "커피 전달 요청 / " + agent.Id);
        }

        public void CompleteCoffee(string agentId)
        {
            ThreadAgent agent = Agent(agentId);
            if (agent == null || agent.SceneAction != "coffee") return;
            agent.SceneAction = null;
            CoffeeReceived = true;
            Facts.Add("coffee_received");
            CollectEvidence(Datum.Ref(DataKind.Item, "coffee", "Kernel의 커피", "손님용과 같은 컵으로 전달받은 커피"), "커피 전달");
            FinishAgent(agent, Datum.Ref(DataKind.Item, "coffee", "Kernel의 커피", "손님용과 같은 컵으로 전달받은 커피"));
        }

        public void RetrySceneActions()
        {
            foreach (ThreadAgent agent in Threads)
                if (agent.State == AgentState.Waiting && agent.SceneAction != null)
                {
                    if (agent.IsTransferring && SceneActionRequested == null) CompleteParcel(agent.Id, agent.TransferItemId);
                    else SceneActionRequested?.Invoke(agent.Id, agent.SceneAction);
                }
        }
    }
}
