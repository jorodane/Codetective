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
        public bool TerminalCanDisconnect => TerminalConversationActive && ConversationDefinition.disconnectPolicy != TerminalDisconnectPolicy.Locked;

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
            if (string.IsNullOrEmpty(id) || TerminalConversationActive || TerminalIncomingConnectionId != null || IsDayEnded ||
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
    }
}
