using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    public enum TerminalConnectionMode { OnPageOpen, Incoming, Outgoing }
    public enum TerminalDisconnectPolicy { Resume, Locked, Abandon }
    public enum TerminalResumePolicy { ContinueLine, RestartStep }

    public readonly struct TerminalContact
    {
        public string Name { get; }
        public string ProfileId { get; }

        internal TerminalContact(string name, string profileId)
        {
            Name = name;
            ProfileId = profileId;
        }
    }

    public sealed partial class KernelRuntime
    {
        public string TerminalIncomingConnectionId
        {
            get
            {
                if (TerminalConversationActive || IsDayEnded || (DayMailDeferred && !DayIntroSeen)) return null;
                foreach (TerminalConversationDefinition definition in terminalConversations.Values)
                {
                    TerminalConversationProgress progress = terminalConversationProgress[definition.id];
                    bool redialDue = progress.disconnected && definition.redialSeconds > 0 && progress.redialRemaining <= 0;
                    bool newCaller = definition.connectionMode == TerminalConnectionMode.Incoming && progress.phase == TerminalConversationPhase.Dormant;
                    if (redialDue || (newCaller && CanOpenNewConversation(definition))) return definition.id;
                }
                return null;
            }
        }

        public IEnumerable<string> TerminalReconnectIds => TerminalConversationActive || IsDayEnded ?
            Array.Empty<string>() : terminalConversations.Values.Where(definition =>
                definition.redialSeconds == 0 &&
                terminalConversationProgress[definition.id].disconnected).Select(definition => definition.id);

        public string TerminalReconnectId => TerminalReconnectIds.FirstOrDefault();
        public bool TerminalCanDisconnect => InterviewOpen || ScriptedConversationActive && ConversationDefinition.disconnectPolicy != TerminalDisconnectPolicy.Locked;

        // The completed call can remain on screen without keeping the call (or its world pause) alive.
        public string TerminalEndedConnectionId => TerminalConversationCompleted && Conversation.endScreenOpen &&
            TerminalIncomingConnectionId == null ? Conversation.id : null;

        public bool LeaveEndedConnection(string id)
        {
            if (string.IsNullOrEmpty(id) || TerminalEndedConnectionId != id) return false;
            Conversation.endScreenOpen = false;
            ConversationChanged(true);
            return true;
        }

        public TerminalContact ContactForTerminalConversation(string id)
        {
            if (id == null || !terminalConversations.TryGetValue(id, out TerminalConversationDefinition definition)) return default;
            string name = ObjectReferenceText.PlainText(Texts.Resolve(definition.speakerKey, definition.speaker, DisplayLanguage));
            return new TerminalContact(name, definition.contactId);
        }

        public bool AcceptTerminalConnection(string id)
        {
            if (string.IsNullOrEmpty(id) || TerminalIncomingConnectionId != id) return false;
            ConnectTerminalConversation(id);
            return true;
        }

        public bool ResumeTerminalConnection(string id)
        {
            if (string.IsNullOrEmpty(id) || TerminalIncomingConnectionId != null || !TerminalReconnectIds.Contains(id)) return false;
            ConnectTerminalConversation(id);
            return true;
        }

        public bool TryPlaceTerminalCall(string id)
        {
            if (string.IsNullOrEmpty(id) || ScriptedConversationActive || TerminalIncomingConnectionId != null || IsDayEnded ||
                !terminalConversations.TryGetValue(id, out TerminalConversationDefinition definition) || definition.connectionMode != TerminalConnectionMode.Outgoing)
                return false;
            TerminalConversationProgress progress = terminalConversationProgress[id];
            if (!progress.disconnected && (progress.phase != TerminalConversationPhase.Dormant || !CanOpenNewConversation(definition))) return false;
            if (progress.disconnected && definition.redialSeconds > 0) return false;
            ConnectTerminalConversation(id);
            return true;
        }

        public bool DisconnectTerminalConversation(string id)
        {
            if (!TerminalCanDisconnect || Conversation.id != id) return false;
            TerminalConversationProgress progress = Conversation;
            if (InterviewOpen)
            {
                progress.phase = TerminalConversationPhase.Completed;
                AddTerminalConnectionNotice(TerminalConnectionNotice.Ended);
                ConversationChanged(true);
                return true;
            }
            if (ConversationDefinition.disconnectPolicy == TerminalDisconnectPolicy.Abandon)
            {
                if (progress.phase == TerminalConversationPhase.Speaking && progress.activeLog >= 0 && !progress.log[progress.activeLog].complete)
                    progress.log.RemoveAt(progress.activeLog);
                progress.pending.Clear(); progress.activeLog = -1; progress.pendingIndex = 0; progress.receiving = false;
                progress.phase = TerminalConversationPhase.Cancelled; progress.disconnected = false; progress.redialRemaining = 0;
                AddTerminalConnectionNotice(TerminalConnectionNotice.Ended);
                ApplyStoryEffects(ConversationDefinition.onCancel);
                CheckCaseOutcomes();
                ConversationChanged(true);
                return true;
            }
            progress.disconnected = true;
            progress.redialRemaining = ConversationDefinition.redialSeconds;
            AddTerminalConnectionNotice(TerminalConnectionNotice.Ended);
            ConversationChanged(true);
            return true;
        }

        public void AdvanceTerminalRedial(double seconds)
        {
            if (!(seconds > 0) || double.IsInfinity(seconds) || IsDayEnded) return;
            bool ringing = false;
            foreach (TerminalConversationProgress progress in terminalConversationProgress.Values)
            {
                if (!progress.disconnected || progress.redialRemaining <= 0) continue;
                progress.redialRemaining = Math.Max(0, progress.redialRemaining - seconds);
                ringing |= progress.redialRemaining == 0;
            }
            if (ringing) ConversationChanged(true);
        }

        private void ConnectTerminalConversation(string id)
        {
            TerminalConversationProgress progress = terminalConversationProgress[id];
            if (!progress.disconnected) { StartTerminalConversation(id); return; }
            if (InterviewOpen) DisconnectTerminalConversation(Conversation.id);
            activeTerminalConversation = id;
            progress.disconnected = false;
            progress.redialRemaining = 0;

            // Resume an interrupted line in the new connection, retaining its reveal progress.
            TerminalConversationLog interrupted = null;
            if (progress.phase == TerminalConversationPhase.Speaking && !progress.log[progress.activeLog].complete)
            {
                interrupted = progress.log[progress.activeLog];
                progress.log.RemoveAt(progress.activeLog);
                progress.activeLog = -1;
            }
            AddTerminalConnectionNotice(TerminalConnectionNotice.Started);
            if (ConversationDefinition.resumePolicy == TerminalResumePolicy.RestartStep &&
                progress.phase != TerminalConversationPhase.Introducing)
            {
                progress.answerKey = "";
                progress.reply = false;
                BeginConversationSpeech(ConversationStep.lines, false);
            }
            else if (interrupted != null) progress.activeLog = AddConversationLog(interrupted);
            ConversationChanged(true);
        }

        // Only a permitted talk() on the actual recipient can bring a call back.
        // A future chapter may have a different, still dormant block for the same person.
        private TerminalConversationProgress PreviousCall(string contactId) =>
            terminalConversations.Values.Where(d => d.contactId == contactId)
                .Select(d => terminalConversationProgress[d.id])
                .Where(p => p.log.Count > 0 && (p.disconnected || p.phase == TerminalConversationPhase.Completed))
                .OrderByDescending(p => p.disconnected).ThenByDescending(p => p.log.Last().consoleOrder).FirstOrDefault();

        private Datum DispatchInterviewAction(Entity person, Operation operation, Datum[] arguments)
        {
            bool sameContact = TerminalConversationActive && ConversationDefinition.contactId == person.Id;
            TerminalConversationProgress previous = operation.Contact == ContactAction.Call &&
                !sameContact && !ScriptedConversationActive ? PreviousCall(person.Id) : null;
            if (previous != null)
            {
                if (TerminalIncomingConnectionId != null || previous.disconnected && terminalConversations[previous.id].redialSeconds > 0)
                    throw new CommandException(Language == CommandLocale.Korean ? "먼저 연결 요청을 받으세요." : "Answer the incoming call first.");
                if (previous.disconnected)
                {
                    // Resume the pending line or question, without running the later case response.
                    ConnectTerminalConversation(previous.id);
                    return Datum.Text(Language == CommandLocale.Korean ? "다시 연결했습니다." : "Reconnected.");
                }
            }

            // Dispatch first so a failed assignment cannot change the current contact.
            Datum task = DispatchResolved(null, person, operation, arguments);
            if (previous != null) ReopenInterview(previous);
            if (previous != null || sameContact)
                Agent(task.id).ReplyConversationId = Conversation.id;
            return task;
        }

        private void ReopenInterview(TerminalConversationProgress progress)
        {
            if (InterviewOpen) DisconnectTerminalConversation(Conversation.id);
            activeTerminalConversation = progress.id;
            progress.endScreenOpen = false;
            progress.phase = TerminalConversationPhase.OnCall;
            AddTerminalConnectionNotice(TerminalConnectionNotice.Started);
            ConversationChanged(true);
        }
    }
}
