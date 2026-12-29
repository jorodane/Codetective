using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Codetective.Operations
{
    [Serializable] public sealed class TerminalConsoleSettings
    {
        public const int MinimumFontSize = 20, MaximumFontSize = 36, DefaultFontSize = 26;
        public int fontSize = DefaultFontSize;
        // Empty means the original CRT palette.
        public string textColor = "", backgroundColor = "";
        public TerminalConsoleSettings Copy() => (TerminalConsoleSettings)MemberwiseClone();
    }

    [Serializable] public sealed class TerminalConsoleEntry
    {
        public long order;
        public string text = "", conversationId = "";
        public bool response, linked;
        public TerminalConnectionNotice notice;
        public TerminalConsoleEntry Copy() => (TerminalConsoleEntry)MemberwiseClone();
    }

    [Serializable] public sealed class TerminalConsoleClear
    {
        public string contact;
        public long order;
    }

    [Serializable] public sealed class TerminalConsoleSnapshot
    {
        public long sequence;
        public bool startupCleared;
        public TerminalConsoleEntry[] general;
        public TerminalConsoleClear[] clearedContacts;
        public TerminalConsoleSettings settings;
    }

    public sealed partial class KernelRuntime
    {
        public const string GeneralConsolePage = "kernel";
        private const int ConsoleEntryLimit = 128, ConsoleCharacterLimit = 12000;
        private readonly List<TerminalConsoleEntry> consoleGeneral = new List<TerminalConsoleEntry>();
        private readonly Dictionary<string, long> consoleClears = new Dictionary<string, long>(StringComparer.Ordinal);
        private long consoleSequence;
        private bool consoleStartupCleared;
        private TerminalConsoleSettings consoleSettings = new TerminalConsoleSettings();
        public TerminalConsoleSettings ConsoleSettings => consoleSettings.Copy();
        public string TerminalConsolePageKey => TerminalConversationActive || TerminalEndedConnectionId != null
            ? ContactConsoleKey(ConversationDefinition) : GeneralConsolePage;

        private static string ContactConsoleKey(TerminalConversationDefinition definition) =>
            !string.IsNullOrWhiteSpace(definition.contactId) ? "contact:" + definition.contactId :
            "speaker:" + (!string.IsNullOrWhiteSpace(definition.speakerKey) ? definition.speakerKey :
                !string.IsNullOrWhiteSpace(definition.speaker) ? definition.speaker : definition.id);
        private long NextConsoleOrder() => ++consoleSequence;

        private void RecordGeneral(TerminalConsoleEntry entry)
        {
            if (entry.order == 0) entry.order = NextConsoleOrder();
            consoleGeneral.Add(entry);
            int length = consoleGeneral.Sum(item => Math.Min(ConsoleCharacterLimit, item.text.Length) + 2);
            while (consoleGeneral.Count > 1 && (consoleGeneral.Count > ConsoleEntryLimit || length > ConsoleCharacterLimit))
            {
                length -= Math.Min(ConsoleCharacterLimit, consoleGeneral[0].text.Length) + 2;
                consoleGeneral.RemoveAt(0);
                consoleStartupCleared = true;
            }
            Revision++;
        }

        private void RecordFieldReport(string line, bool linked = true)
        {
            RecordGeneral(new TerminalConsoleEntry { text = line, response = true, linked = linked });
            if (TerminalConversationActive)
                AddConversationLog(Conversation, new TerminalConversationLog { text = line, complete = true, commandResult = true, linkedResult = linked });
        }

        private void RecordConsoleCommand(TerminalConversationProgress contact, string source, ExecutionResult result = null)
        {
            string text = result == null ? "> " + source : result.LinkedContent?.ToSource() ?? (result.Success ? "" : "오류 ") + result.Message;
            if (contact != null)
                AddConversationLog(contact, new TerminalConversationLog { text = text, complete = true, commandResult = result != null, linkedResult = result?.LinkedContent != null });
            else
                RecordGeneral(new TerminalConsoleEntry { text = text, response = result != null, linked = result?.LinkedContent != null });
        }

        private TerminalTranscript ConnectionNotice(string id, TerminalConnectionNotice notice)
        {
            bool started = notice == TerminalConnectionNotice.Started;
            string text = DisplayLanguage == "en" ? (started ? "→ Connection started" : "← Connection ended") :
                (started ? "→ 연결 시작" : "← 연결 종료");
            TerminalContact contact = ContactForTerminalConversation(id);
            string caption = text + " (" + contact.Name + ")";
            if (string.IsNullOrEmpty(contact.ProfileId) || !CanLinkObject(contact.ProfileId) || !ObjectReferenceText.IsReferenceLabel(contact.Name))
                return new TerminalTranscript(caption);
            return new TerminalTranscript(new ObjectReferenceText(caption,
                new[] { new ObjectReferenceSpan(text.Length + 2, contact.Name.Length, contact.ProfileId) }));
        }

        /// <summary>The console page the player is actually using. Story progress is independent of clearing or visiting this view.</summary>
        public TerminalTranscript TerminalConsoleTranscript()
        {
            string page = TerminalConsolePageKey;
            var lines = new List<TerminalTranscript>();
            if (page == GeneralConsolePage)
            {
                if (!consoleStartupCleared && !TerminalUsesGuidedStartup)
                    lines.Add(new TerminalTranscript(DisplayLanguage == "en" ? "CODETECTIVE terminal ready\n\nKernel network connected\n" + StartupGuide :
                        "CODETECTIVE 메모리 터미널 준비 완료\n\nKernel 작전망 연결 완료\n" + StartupGuide));
                foreach (TerminalConsoleEntry entry in consoleGeneral)
                {
                    if (entry.notice != TerminalConnectionNotice.None)
                    {
                        lines.Add(ConnectionNotice(entry.conversationId, entry.notice)); continue;
                    }
                    ObjectReferenceText content = entry.linked ? ObjectReferenceText.Parse(entry.text) : new ObjectReferenceText(entry.text);
                    lines.Add(entry.response ? TerminalTranscript.Response(content) : new TerminalTranscript(content));
                }
            }
            else
            {
                consoleClears.TryGetValue(page, out long after);
                var entries = terminalConversationProgress.Values
                    .Where(p => terminalConversations.TryGetValue(p.id, out TerminalConversationDefinition definition) && ContactConsoleKey(definition) == page)
                    .SelectMany(p => p.log.Select((entry, index) => (Progress: p, Entry: entry, Index: index)))
                    .Where(item => item.Entry.consoleOrder > after).OrderBy(item => item.Entry.consoleOrder);
                foreach (var item in entries)
                {
                    TerminalTranscript line = FormatConversationEntry(item.Progress, item.Index, includeAnswerPrompts: false, styleForConsole: true, sessionView: true);
                    if (line != null) lines.Add(line);
                }
            }
            TerminalTranscript contentPage = JoinConsoleLines(lines);
            int start = Math.Max(0, contentPage.Text.Length - ConsoleCharacterLimit);
            if (start > 0 && char.IsLowSurrogate(contentPage.Text[start])) start++;
            return start == 0 ? contentPage : contentPage.Slice(start, contentPage.Text.Length - start);
        }

        private void ClearConsolePage()
        {
            if (TerminalConsolePageKey == GeneralConsolePage) { consoleGeneral.Clear(); consoleStartupCleared = true; }
            else
            {
                consoleClears[TerminalConsolePageKey] = consoleSequence;
                // Keep the dialogue state, but only reveal newly arriving text
                // after a clear; the already erased prefix must not return.
                if (TerminalLineInProgress && Conversation.activeLog >= 0)
                {
                    TerminalConversationLog entry = Conversation.log[Conversation.activeLog];
                    if (!entry.complete)
                    {
                        entry.consoleStartElement = entry.visibleElements;
                        entry.consoleOrder = NextConsoleOrder();
                    }
                }
            }
            ConversationChanged(true);
        }

        private TerminalConsoleSnapshot CaptureConsole() => new TerminalConsoleSnapshot
        {
            sequence = consoleSequence, startupCleared = consoleStartupCleared,
            general = consoleGeneral.Select(entry => entry.Copy()).ToArray(),
            clearedContacts = consoleClears.Select(pair => new TerminalConsoleClear { contact = pair.Key, order = pair.Value }).ToArray(),
            settings = consoleSettings.Copy()
        };

        private void RestoreConsole(KernelSnapshot snapshot)
        {
            TerminalConsoleSnapshot state = snapshot.terminalConsole;
            consoleGeneral.Clear(); consoleClears.Clear();
            consoleSequence = 0; consoleStartupCleared = state?.startupCleared == true;
            consoleSettings = state?.settings?.Copy() ?? new TerminalConsoleSettings();
            if (consoleSettings.fontSize < TerminalConsoleSettings.MinimumFontSize || consoleSettings.fontSize > TerminalConsoleSettings.MaximumFontSize)
                consoleSettings.fontSize = TerminalConsoleSettings.DefaultFontSize;
            if (!IsStoredColor(consoleSettings.textColor)) consoleSettings.textColor = "";
            if (!IsStoredColor(consoleSettings.backgroundColor)) consoleSettings.backgroundColor = "";
            if (state == null) return;
            if (state.sequence < 0 || state.sequence > long.MaxValue / 2 || (state.general?.Length ?? 0) > ConsoleEntryLimit ||
                (state.general ?? Array.Empty<TerminalConsoleEntry>()).Any(entry => entry == null || entry.text == null || entry.order <= 0 ||
                    entry.order > state.sequence || !Enum.IsDefined(typeof(TerminalConnectionNotice), entry.notice)) ||
                (state.clearedContacts ?? Array.Empty<TerminalConsoleClear>()).Any(clear => clear == null || string.IsNullOrEmpty(clear.contact) || clear.order < 0 || clear.order > state.sequence))
                throw new CommandException("저장된 터미널 화면 기록이 유효하지 않습니다.");
            consoleSequence = state.sequence;
            consoleGeneral.AddRange((state.general ?? Array.Empty<TerminalConsoleEntry>()).Select(entry => entry.Copy()).OrderBy(entry => entry.order));
            foreach (TerminalConsoleClear clear in state.clearedContacts ?? Array.Empty<TerminalConsoleClear>()) consoleClears[clear.contact] = clear.order;
        }

        private void RestoreConsoleOrders(bool legacy)
        {
            foreach (TerminalConversationProgress progress in terminalConversationProgress.Values)
            {
                if (!terminalConversations.ContainsKey(progress.id)) continue;
                foreach (TerminalConversationLog entry in progress.log)
                {
                    if (entry.consoleOrder < 0 || entry.consoleOrder > long.MaxValue / 2 || entry.consoleStartElement < 0)
                        throw new CommandException("저장된 대화 화면 기록이 유효하지 않습니다.");
                    consoleSequence = Math.Max(consoleSequence, entry.consoleOrder);
                }
            }
            foreach (TerminalConversationProgress progress in terminalConversationProgress.Values)
            {
                if (!terminalConversations.ContainsKey(progress.id)) continue;
                foreach (TerminalConversationLog entry in progress.log)
                {
                    bool unstamped = entry.consoleOrder == 0;
                    if (unstamped) entry.consoleOrder = NextConsoleOrder();
                    if ((legacy || unstamped) && entry.connectionNotice != TerminalConnectionNotice.None)
                        RecordGeneral(new TerminalConsoleEntry { order = entry.consoleOrder, conversationId = progress.id, notice = entry.connectionNotice });
                }
            }
        }

        // Screen is a local system target, not case evidence or a discoverable world object.
        private static readonly (string English, string Korean, string ArgumentEnglish, string ArgumentKorean)[] ScreenActions =
        {
            ("clear", "클리어", "", ""), ("fontSize", "글자크기", "number", "숫자"),
            ("textColor", "글자색상", "color", "색상"), ("backgroundColor", "배경색상", "color", "색상"),
            ("casebook", "수사기록", "chapter", "사건번호")
        };
        private static readonly (string English, string Korean, string Hex)[] ScreenColors =
        {
            ("default", "기본", ""), ("white", "흰색", "#FFFFFF"), ("black", "검정", "#000000"),
            ("green", "초록", "#99E6B3"), ("amber", "주황", "#FFB65A"), ("red", "빨강", "#FF7777"),
            ("blue", "파랑", "#7FAEFF"), ("cyan", "청록", "#73E5E5"), ("yellow", "노랑", "#FFE780"), ("gray", "회색", "#B5B5B5")
        };
        private static bool IsScreenName(string name) => name == "screen" || name == "화면";
        private static bool IsStoredColor(string value) => value != null && (value.Length == 0 || value.Length == 7 && value[0] == '#' &&
            value.Skip(1).All(Uri.IsHexDigit));
        private string ScreenHelp => Language == CommandLocale.Korean ?
            "화면.클리어() · 화면.글자크기(20~36) · 화면.글자색상(색상) · 화면.배경색상(색상)\n색상: 기본, 흰색, 검정, 초록, 주황 등 또는 \"#RRGGBB\"." :
            "screen.clear() · screen.fontSize(20~36) · screen.textColor(color) · screen.backgroundColor(color)\nColors: default, white, black, green, amber, etc. or \"#RRGGBB\".";

        private bool TryExecuteScreenCommand(string source, out ExecutionResult result, out bool cleared)
        {
            result = null; cleared = false;
            string line = Normalize(source ?? "").Trim();
            int dot = line.IndexOf('.');
            if (dot < 0 || !IsScreenName(line.Substring(0, dot).Trim())) return false;
            try
            {
                if (line.IndexOfAny(new[] { '\r', '\n' }) >= 0) throw new CommandException("한 번에 한 줄만 입력하세요.");
                Statement statement = new CommandParser(line).ReadSingle();
                Expression call = statement.Value;
                if (statement.Assign != null || statement.AssignPath != null || !call.IsCall || call.Path?.Length != 2)
                    throw new CommandException(ScreenHelp);
                int action = Array.FindIndex(ScreenActions, item => item.English == call.Path[1] || item.Korean == call.Path[1]);
                if (action == 4 && HasCasebook)
                {
                    double number = call.Arguments.FirstOrDefault()?.Literal?.number ?? 0;
                    if (call.Arguments.Count > 1 || call.Arguments.Count == 1 &&
                        (call.Arguments[0].Literal?.kind != DataKind.Number || number < 1 || number > int.MaxValue || number != Math.Truncate(number)))
                        throw new CommandException("화면.수사기록() · 화면.수사기록(사건번호)");
                    result = OpenCasebook((int)number);
                    return true;
                }
                if (action < 0 || action == 4 || call.Arguments.Count != (action == 0 ? 0 : 1)) throw new CommandException(ScreenHelp);
                if (action == 0)
                {
                    ClearConsolePage(); cleared = true; result = ExecutionResult.Ok(""); return true;
                }
                Expression arg = call.Arguments[0];
                Datum value = arg.Literal;
                string identifier = !arg.IsCall && arg.Path?.Length == 1 ? arg.Path[0] : null;
                if (identifier != null && data.TryGetValue(identifier, out DataSlot slot)) { value = slot.value; identifier = null; }
                if (action == 1)
                {
                    double size = value?.kind == DataKind.Number ? value.number : double.NaN;
                    if (double.IsNaN(size) || size != Math.Truncate(size) || size < TerminalConsoleSettings.MinimumFontSize || size > TerminalConsoleSettings.MaximumFontSize)
                        throw new CommandException(Language == CommandLocale.Korean ? "글자 크기는 20~36 사이의 정수로 지정하세요." : "Font size must be an integer between 20 and 36.");
                    consoleSettings.fontSize = (int)size;
                }
                else
                {
                    string color = identifier ?? (value?.kind == DataKind.Text ? value.text : null);
                    switch (color)
                    {
                        case "녹색": case "초록색": color = "초록"; break;
                        case "검은색": case "검정색": color = "검정"; break;
                        case "하얀색": color = "흰색"; break;
                        case "빨간색": color = "빨강"; break;
                        case "파란색": color = "파랑"; break;
                        case "노란색": color = "노랑"; break;
                        case "주황색": case "orange": color = "주황"; break;
                    }
                    var preset = Array.FindIndex(ScreenColors, item => string.Equals(item.English, color, StringComparison.OrdinalIgnoreCase) || item.Korean == color);
                    string hex = preset >= 0 ? ScreenColors[preset].Hex : color;
                    if (hex == null || (preset < 0 && hex.Length == 0) || !IsStoredColor(hex)) throw new CommandException(ScreenHelp);
                    if (action == 2) consoleSettings.textColor = hex.ToUpperInvariant(); else consoleSettings.backgroundColor = hex.ToUpperInvariant();
                }
                result = ExecutionResult.Ok(Language == CommandLocale.Korean ? "화면 설정을 변경했습니다." : "Screen settings updated.");
                ConversationChanged(true);
            }
            catch (CommandException error) { result = ExecutionResult.Error(error.Message); }
            return true;
        }

        private Completion[] CompleteScreenPath(string source, bool composing)
        {
            string line = (source ?? "").TrimStart();
            int dot = line.IndexOf('.');
            if (dot < 0 || !IsScreenName(line.Substring(0, dot).Trim())) return null;
            string before = line.Substring(0, dot + 1), input = line.Substring(dot + 1).TrimStart();
            bool ko = Language == CommandLocale.Korean;
            int open = input.IndexOf('(');
            if (open >= 0)
            {
                if (input.Contains(")")) return Array.Empty<Completion>();
                string actionName = input.Substring(0, open).Trim();
                int action = Array.FindIndex(ScreenActions, item => item.English == actionName || item.Korean == actionName);
                string prefix = input.Substring(open + 1).TrimStart();
                string leading = before + input.Substring(0, open + 1);
                if (action == 4 && HasCasebook) return caseReports.Values.Where(report => report.chapter > 0 && ReportAvailable(report))
                    .Select(report => report.chapter.ToString()).Distinct().Where(n => n.StartsWith(prefix, StringComparison.Ordinal))
                    .Select(n => new Completion("CASE " + n, leading + n + ")")).ToArray();
                if (action == 1) return new[] { 20, 26, 32, 36 }.Select(n => n.ToString(CultureInfo.InvariantCulture))
                    .Where(n => Prefix(n, prefix, composing)).Select(n => new Completion(n, leading + n + ")")).ToArray();
                if (action != 2 && action != 3) return Array.Empty<Completion>();
                return ScreenColors.Select(item => CommandVocabulary.Match(ko ? item.Korean : item.English, new[] { item.English, item.Korean }, prefix, composing))
                    .Where(name => name != null).Select(name => new Completion(name + (ko ? " : 색상" : " : Color"), leading + name + ")")).ToArray();
            }
            return ScreenActions.Where(item => item.English != "casebook" || HasCasebook).Select(item =>
            {
                string name = CommandVocabulary.Match(ko ? item.Korean : item.English, new[] { item.English, item.Korean }, input, composing);
                if (name == null) return null;
                string argument = ko ? item.ArgumentKorean : item.ArgumentEnglish;
                return new Completion(name + "(" + argument + ")", before + name + (argument.Length == 0 ? "()" : "("));
            }).Where(item => item != null).ToArray();
        }

        private bool HasCasebook => caseReports.Values.Any(report => report.chapter > 0 && ReportAvailable(report));

        public string KnownSummary(string id) => string.IsNullOrEmpty(id) || !IsDiscovered(id) || !CanLinkObject(id) ? "" : string.Join(" · ",
            new[] { "occupation", "description", "content" }.Select(code => LastKnownValue(id, code))
                .Where(value => value.kind == DataKind.Text && !string.IsNullOrWhiteSpace(value.text))
                .Select(value => ObjectReferenceText.PlainText(Format(value))));

        private ExecutionResult OpenCasebook(int chapter)
        {
            var lines = new List<string>();
            foreach (CaseReportDefinition report in caseReports.Values.Where(item => item.chapter > 0).OrderBy(item => item.chapter))
            {
                CaseReportView view = GetCaseReport(report.caseId);
                if (chapter == 0)
                {
                    // A returned final belongs to the original case. Only the opened notice changes its status.
                    if (!string.IsNullOrEmpty(report.returnedCaseId) && caseReports.ContainsKey(report.returnedCaseId)) continue;
                    if (view == null && !report.showInIndex) continue;
                    bool returned = view?.completed == true && caseReports.Values.Any(other => other.returnedCaseId == report.caseId &&
                        ReportAvailable(other) && !IsCaseReportPageSubmitted(other.caseId, other.pages.Last().id));
                    string status = view == null ? "대기" : !view.completed ? "조사 중" : returned ? "조사 완료 · 최종 보고서 반려" : "종결";
                    lines.Add(report.title + "  ·  " + status);
                    continue;
                }
                if (report.chapter != chapter || view == null) continue;
                lines.Add(view.additional ? "최종 보고서 · 추가 제출" : report.title);
                if (!string.IsNullOrWhiteSpace(view.lead)) lines.Add(view.lead);
                foreach (CaseReportQuestionView question in view.questions) lines.Add("  · " + question.prompt);
                foreach (string id in report.objectIds.Where(id => IsDiscovered(id) && CanLinkObject(id)))
                {
                    lines.Add("[[" + id + "|" + KnownName(id) + "]]  " + KnownSummary(id));
                }
            }
            if (chapter == 0) lines.Add("화면.수사기록(사건번호)   예) 화면.수사기록(1)");
            if (lines.Count == 0) return ExecutionResult.Error("열람 가능한 수사기록이 없습니다.");
            ObjectReferenceText content = ObjectReferenceText.Parse(string.Join("\n", lines));
            ExecutionResult result = ExecutionResult.Ok(content.Text);
            result.LinkedContent = content;
            return result;
        }

        private Completion ScreenRoot(string source, bool composing)
        {
            string prefix = (source ?? "").TrimStart();
            bool ko = Language == CommandLocale.Korean;
            string name = CommandVocabulary.Match(ko ? "화면" : "screen", new[] { "screen", "화면" }, prefix, composing);
            return name == null ? null : new Completion(name + (ko ? " : 화면 설정" : " : Screen settings"), name + ".");
        }
    }
}
