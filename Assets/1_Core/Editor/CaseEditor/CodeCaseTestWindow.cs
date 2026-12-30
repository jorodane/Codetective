using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    internal sealed class CodeCaseTestWindow : EditorWindow
    {
        [SerializeField] private string caseSource;
        [SerializeField] private WorldDefinition sharedWorld;
        [SerializeField] private string testCommand = "", checkedNodeId = "";
        private CodeCaseDocument document;
        private KernelRuntime preview;
        private CodeCaseCompiler previewGraph;
        private KernelSnapshot checkpoint;
        private Vector2 scroll;
        private string error;
        private GUIStyle wrappedButton, contentColumn;
        private readonly List<string> testLog = new List<string>();

        private bool showMap;
        private bool UsesMailGraph => document?.EntryMail != null;
        private bool UsesActionFlow => document?.UsesActionFlow == true;
        private GUIStyle WrappedButton => wrappedButton ??= new GUIStyle(GUI.skin.button) { wordWrap = true, fixedHeight = 0 };

        internal static KernelRuntime CreateRuntime(CodeCaseDocument snapshot, WorldDefinition world)
        {
            KernelRuntime runtime = world != null ? world.CreateRuntime() : ClinicScenario.Create();
            runtime.Language = CommandLocale.Korean;
            // A single-case preview starts at delivery, without completing the preceding cases.
            CodeCaseCompiler.Install(runtime, new[] { snapshot }, isolatedPreview: true);
            runtime.CaptureScenarioEntityDefaults();
            return runtime;
        }

        internal void OpenCase(string source, WorldDefinition world, string nodeId, string command)
        {
            bool restart = preview == null || command == null || caseSource != source || sharedWorld != world;
            caseSource = source;
            sharedWorld = world;
            checkedNodeId = nodeId;
            testCommand = command ?? "";
            if (restart) StartPreview();
            Repaint();
        }

        private void OnEnable()
        {
            titleContent = new GUIContent("케이스 테스트");
            minSize = new Vector2(450, 400);
            if (!string.IsNullOrEmpty(caseSource)) StartPreview();
        }

        private void OnDisable() => StopPreview();

        private void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label(document?.title ?? "케이스 테스트", EditorStyles.miniBoldLabel);
                GUILayout.FlexibleSpace();
                if (preview != null) GUILayout.Label(preview.ClockText, EditorStyles.miniLabel);
            }
            GUIStyle scrollbar = GUI.skin.verticalScrollbar;
            contentColumn ??= new GUIStyle();
            contentColumn.fixedWidth = Mathf.Max(0, position.width - scrollbar.fixedWidth - scrollbar.margin.left - 16);
            scroll.x = 0;
            scroll = EditorGUILayout.BeginScrollView(scroll, false, true, GUIStyle.none, scrollbar, GUIStyle.none);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(8);
                using (new GUILayout.VerticalScope(contentColumn))
                {
                    EditorGUILayout.Space(6);
                    if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Error);
                    DrawTesting();
                }
            }
            EditorGUILayout.EndScrollView();
        }

        private void StartPreview()
        {
            StopPreview();
            scroll = Vector2.zero;
            Guard(() =>
            {
                document = CodeCaseAsset.Read(caseSource);
                previewGraph = new CodeCaseCompiler(document);
                preview = CreateRuntime(document, sharedWorld);
                preview.Message += LogPreview;
            });
        }

        private void StopPreview()
        {
            if (preview != null) preview.Message -= LogPreview;
            preview = null;
            previewGraph = null;
            checkpoint = null;
            testLog.Clear();
        }

        private void Guard(Action action)
        {
            error = "";
            try { action(); }
            catch (Exception problem) { error = problem.Message; }
        }

        private void DrawNodeChecks()
        {
            CaseNode[] nodes = document.nodes.Where(node => node != null).ToArray();
            int current = Array.FindIndex(nodes, node => node.id == checkedNodeId) + 1;
            int next = EditorGUILayout.Popup("조건 확인", current, new[] { "노드 선택" }.Concat(nodes.Select(node => node.DisplayName)).ToArray());
            checkedNodeId = next == 0 ? "" : nodes[next - 1].id;
            if (next > 0) DrawConditionStatus(nodes[next - 1]);
        }

        private void DrawTesting()
        {
            if (preview == null)
            {
                if (GUILayout.Button("테스트 시작")) StartPreview();
                return;
            }
            EditorGUILayout.LabelField("발견 " + preview.Discoveries.Count + " · 관측 " + preview.Observations.Count + " · 증거 " + preview.Evidence.Count);
            if (UsesMailGraph)
            {
                string id = CodeCaseCompiler.EntryId(document);
                StoryMail entry = preview.Inbox(Mailbox.Kernel).FirstOrDefault(mail => mail.id == id);
                EditorGUILayout.LabelField(entry == null ? "시작 메일 수신 대기" : preview.IsMailRead(id) ? "시작 메일 확인 완료" : entry.subject);
                if (entry != null && preview.IsMailRead(id))
                    EditorGUILayout.LabelField(ObjectReferenceText.PlainText(entry.body), EditorStyles.wordWrappedLabel);
                if (entry != null && !preview.IsMailRead(id) && GUILayout.Button("시작 메일 읽기"))
                    PreviewChange(() => preview.ReadMail(id));
                if (entry != null && preview.IsMailRead(id))
                    foreach (MailChoice choice in entry.choices)
                    {
                        bool selected = preview.SelectedMailChoice(id) == choice.id;
                        using (new EditorGUI.DisabledScope(preview.MailChoiceDenial(id, choice.id) != null))
                            if (GUILayout.Button((selected ? "✓ " : "") + preview.MailChoiceLabel(choice), WrappedButton))
                                PreviewChange(() => preview.ChooseMail(id, choice.id));
                    }
                if (entry == null && preview.Day < document.EntryMail.mail.day)
                {
                    if (preview.IsDayEnded)
                    {
                        if (GUILayout.Button("다음 날")) PreviewChange(() => preview.NextDay());
                    }
                    else if (GUILayout.Button("마감까지 진행")) PreviewChange(() => preview.Tick(1080 - preview.Minute));
                }
            }
            if (UsesActionFlow && preview.TerminalConversationId != null)
            {
                EditorGUILayout.Space(6);
                if (preview.TerminalIntroductionTitle != null &&
                    GUILayout.Button(preview.TerminalIntroductionTitle + " · " + preview.TerminalIntroductionSubtitle + " →"))
                    PreviewChange(() => preview.CompleteTerminalIntroduction(preview.TerminalConversationId));
                EditorGUILayout.LabelField(preview.TerminalConversationTranscript(), EditorStyles.wordWrappedLabel);
                if (preview.TerminalCanContinueLine && GUILayout.Button("다음 대사"))
                    PreviewChange(() =>
                    {
                        preview.AdvanceTerminalConversation(600);
                        if (preview.TerminalCanContinueLine) preview.ContinueTerminalLine();
                    });
            }
            if (preview.GetTrigger("case." + document.id + ".resolved"))
                EditorGUILayout.HelpBox("케이스 결과가 기록됐습니다.", MessageType.Info);
            testCommand = EditorGUILayout.TextField("명령", testCommand);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(testCommand)))
                    if (GUILayout.Button("실행")) PreviewChange(() =>
                    {
                        LogPreview("> " + testCommand);
                        var before = preview.ActiveInspection;
                        ExecutionResult result = preview.Execute(testCommand);
                        if (result.Success && preview.ActiveInspection != null && preview.ActiveInspection != before)
                        {
                            testCommand = "";
                            GUI.FocusControl(null);
                        }
                        LogPreview((result.Success ? "" : "오류 · ") + result.Message);
                    });
                if (GUILayout.Button("1분 진행")) PreviewChange(() => preview.Tick(1));
                if (GUILayout.Button("5분 진행")) PreviewChange(() => preview.Tick(5));
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("상태 기억")) checkpoint = preview.Capture();
                using (new EditorGUI.DisabledScope(checkpoint == null))
                    if (GUILayout.Button("기억한 상태로")) PreviewChange(() => preview.Restore(checkpoint));
                if (GUILayout.Button("초기화")) StartPreview();
            }
            if (document.objects.Any(o => o.map?.enabled == true) || ExternalItems().Any())
            {
                showMap = EditorGUILayout.Foldout(showMap, "현장 지도 · Thread 배치", true);
                if (showMap) DrawFieldTest();
            }
            if (preview.Floppies.Any() || preview.AvailableFiles.Any()) DrawDiskTest();
            if (preview.ActivePhoto != null) DrawPhotoTest(preview.ActivePhoto);
            if (preview.ActiveInspection != null) DrawInspectionTest(preview.ActiveInspection);
            if (preview.ActiveRecording != null) DrawRecordingTest(preview.ActiveRecording);
            DrawReportTest();
            DrawNodeChecks();
            EditorGUILayout.Space(6);
            foreach (string line in testLog) EditorGUILayout.LabelField(line, EditorStyles.wordWrappedLabel);
        }

        private bool showDisk;
        private void DrawDiskTest()
        {
            showDisk = EditorGUILayout.Foldout(showDisk, $"A   {preview.DiskUsedKB} / {KernelRuntime.DiskCapacityKB} KB     B   {preview.ProgramUsedKB} / {KernelRuntime.ProgramCapacityKB} KB", true);
            if (!showDisk) return;
            foreach (var disk in preview.Floppies.ToArray())
            {
                bool loaded = preview.MountedId(disk.program) == disk.id;
                if (GUILayout.Button(disk.Label + (loaded ? "   꺼내기" : "   넣기")))
                    PreviewChange(() => { if (loaded) preview.EjectDisk(disk.program); else preview.InsertDisk(disk.id); });
            }
            EditorGUILayout.LabelField($"RAM   {preview.RamUsedKB} / {KernelRuntime.RamCapacityKB} KB   " +
                (preview.ConsoleOccupied ? $"명령 입력 중지 · 현장 보고 {preview.PendingFieldReportCount}건" : "명령 입력 가능"));
            var job = preview.RunningProgram;
            if (job != null && GUILayout.Button($"{preview.KnownName(job.programId)}   {job.remainingMinutes:0.#}분 남음   ·   중지"))
                PreviewChange(preview.CancelProgram);
            foreach (var file in preview.AvailableFiles.ToArray())
            {
                string title = preview.KnownName(file.Id) + $"   {file.SizeKB} KB" + (file.Program ? $"   임시 {file.ScratchKB} KB" : "");
                var slot = preview.LibraryVariables.FirstOrDefault(s => s.localFile && s.value.id == file.Id);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(title, EditorStyles.wordWrappedLabel);
                    if (slot == null && GUILayout.Button(file.Program ? "별칭" : "저장", GUILayout.Width(64)))
                        PreviewChange(() => preview.ImportLibraryFile(file.Id, preview.SuggestedFileName(file.Id)));
                    if (slot != null && GUILayout.Button("삭제", GUILayout.Width(64)))
                        PreviewChange(() => preview.DeleteLibraryVariable(slot.id));
                }
                if (!file.Program || job != null) continue;
                foreach (var choice in preview.ProgramInputs(file.Id).ToArray())
                {
                    string label = preview.KnownName(choice.file.value.id);
                    if (choice.reference != null) label += " + " + preview.KnownName(choice.reference.value.id);
                    if (GUILayout.Button($"{choice.step} 실행   {label}   {choice.minutes:0.##}분   RAM {choice.ramKB} KB"))
                        PreviewChange(() => LogPreview(preview.RunMountedProgram(file.Id, choice.file, reference: choice.reference).Message));
                }
            }
            if (!string.IsNullOrEmpty(preview.LastProgramReport))
                EditorGUILayout.LabelField(preview.LastProgramReport, EditorStyles.wordWrappedLabel);
        }

        private double lastPlaybackTime;
        private RecordingPlayback lastRecording;
        private void Update()
        {
            RecordingPlayback track = preview?.ActiveRecording;
            double now = EditorApplication.timeSinceStartup;
            if (track != null && track == lastRecording && track.Playing)
            {
                track.Advance(now - lastPlaybackTime);
                Repaint();
            }
            lastPlaybackTime = now;
            lastRecording = track;
        }

        private string soundRoom;
        private int soundIndex, soundBack;

        private IEnumerable<string> ExternalItems() => document.nodes
            .Where(n => n.kind == CaseNodeKind.Condition && (n.condition?.kind == CaseCheckKind.CarriedByThread ||
                n.condition?.kind == CaseCheckKind.AtHeadquarters)).Select(n => n.condition.subject).Distinct();

        private void DrawFieldTest()
        {
            foreach (var id in ExternalItems().Where(preview.CanReceiveNewItem))
                if (GUILayout.Button("상담 수령 가정 · " + preview.Entity(id).Label))
                    PreviewChange(() => preview.ReceiveNewItem(id));
            foreach (var id in preview.ClinicItemIds().Where(preview.IsInClinic))
            {
                EditorGUILayout.LabelField("상담소 실물 · " + preview.ClinicItemName(id), EditorStyles.boldLabel);
                foreach (var t in preview.Threads.Where(t => t.State == AgentState.Ready))
                    if (GUILayout.Button(preview.ObjectName(t.Id) + "에게 전달")) PreviewChange(() => preview.HandItemToThread(id, t.Id));
            }
            var rooms = preview.FieldMap();
            foreach (var room in rooms)
            {
                string stamp = room.Live ? "LIVE" : room.Last == null ? "미답사" :
                    "D" + room.Last.day + " " + KernelRuntime.TimeOfDay(room.Last.minute);
                EditorGUILayout.LabelField(room.Label + "  /  " + stamp, EditorStyles.boldLabel);
                if (room.Last != null)
                    foreach (var p in room.Last.contacts)
                        EditorGUILayout.LabelField("   " + p.label + "  (" + p.x + ", " + p.y + ")  " + p.form, EditorStyles.wordWrappedLabel);
                if (room.HasSoundHistory)
                {
                    bool open = soundRoom == room.Id;
                    if (EditorGUILayout.Foldout(open, room.Label + " 현장음", true) != open)
                    {
                        soundRoom = open ? null : room.Id;
                        soundIndex = soundBack = 0;
                    }
                    if (soundRoom == room.Id) DrawFieldSoundTest(preview.FieldAudio(room.Id));
                }
            }
            foreach (var agent in preview.Threads)
            {
                string name = preview.ObjectName(agent.Id);
                EditorGUILayout.LabelField(name + "  /  " + preview.ThreadStatus(agent), EditorStyles.wordWrappedLabel);
                if (agent.State != AgentState.Ready) continue;
                foreach (var id in preview.ThreadInventory(agent.Id))
                    if (GUILayout.Button(preview.FieldName(id) + " · 지휘소로 요청")) PreviewChange(() => preview.RequestItem(id));
                foreach (var room in rooms)
                {
                    double minutes = preview.TravelMinutes(agent.Id, room.Id);
                    if (minutes > 0 && GUILayout.Button(room.Label + " 이동  ·  " + minutes.ToString("0.0") + "분"))
                        PreviewChange(() =>
                        {
                            string cmd = name + ".이동(" + room.Id + ")";
                            LogPreview("> " + cmd);
                            LogPreview(preview.Execute(cmd).Message);
                        });
                }
            }
        }

        private void DrawFieldSoundTest(FieldSoundArchive audio)
        {
            if (audio == null) return;
            soundBack = Math.Min(soundBack, audio.MaxBack);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(soundBack == audio.MaxBack))
                    if (GUILayout.Button("이전", GUILayout.Width(48))) { soundBack++; soundIndex = 0; }
                GUILayout.Label(FieldSoundArchive.Clock(audio.PageEnd(soundBack)) + "까지");
                using (new EditorGUI.DisabledScope(soundBack == 0))
                    if (GUILayout.Button("다음", GUILayout.Width(48))) { soundBack--; soundIndex = 0; }
            }
            var lines = audio.Page(soundBack).Lines;
            soundIndex = Math.Min(soundIndex, lines.Count - 1);
            RecordingPreview.Draw(lines.Select(l => l.End).ToArray(), lines.Select(l => l.Peaks).ToArray(), soundIndex, 0,
                (index, _) =>
                {
                    soundIndex = index;
                    var origin = lines[index].Origin;
                    if (origin?.CanMark == true && !preview.IsFieldSoundMarked(origin))
                        PreviewChange(() =>
                        {
                            if (preview.MarkFieldSound(origin)) LogPreview("현장음 채록 · " + lines[index].Text);
                        });
                    Repaint();
                });
            var line = lines[soundIndex];
            var point = line.Origin;
            string place = point == null ? "" : FieldSoundArchive.Clock(point.Time) + "  (" + point.X + ", " + point.Y + ")  ";
            string status = point?.CanMark != true ? "" : preview.IsFieldSoundMarked(point) ? "  [채록됨]" : "  [클릭해 채록]";
            EditorGUILayout.LabelField(place + line.Label + "  " + line.Text + status, EditorStyles.wordWrappedLabel);
        }

        private void DrawRecordingTest(RecordingPlayback track)
        {
            EditorGUILayout.LabelField(track.Title + "   " + RecordingPlayback.Clock(track.Position) + " / " +
                RecordingPlayback.Clock(track.Duration), EditorStyles.boldLabel);
            RecordingPreview.Draw(track.Lines.Select(line => line.End).ToArray(), track.Lines.Select(line => line.Peaks).ToArray(),
                track.Index, track.Position, (index, _) => { track.Select(index); Repaint(); });
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("처음")) track.First();
                if (GUILayout.Button("이전 구간")) track.Previous();
                if (GUILayout.Button(track.Playing ? "일시정지" : "재생")) { GUI.FocusControl(null); track.Toggle(); }
                if (GUILayout.Button("다음 구간")) track.Next();
                if (GUILayout.Button("끝")) track.End();
                if (GUILayout.Button("닫기")) preview.CloseRecording();
            }
            RecordingLine line = track.Current;
            EditorGUILayout.LabelField(line.Label + "  /  " + line.Text, EditorStyles.wordWrappedLabel);
            if (line.HasVoice)
            {
                GUI.SetNextControlName("RecordingAlias");
                string alias = EditorGUILayout.TextField("이름 · " + line.Feature, line.Alias);
                if (GUI.GetNameOfFocusedControl() == "RecordingAlias") track.Pause();
                if (alias != line.Alias) preview.NameRecordingVoice(alias);
            }
        }

        private void DrawInspectionTest(EvidenceInspection view)
        {
            EditorGUILayout.LabelField(view.Title, EditorStyles.boldLabel);
            EvidenceSide side = InspectionPreview.Choose(view.Side, view.Paper, position.width - 40);
            if (side != view.Side) view.Show(side);
            Rect frame = InspectionPreview.Draw(view.Drawing, position.width - 40);
            var e = Event.current;
            if (frame.Contains(e.mousePosition))
            {
                var point = Rect.PointToNormalized(frame, e.mousePosition);
                float x = point.x * InspectionDrawing.Width, y = point.y * InspectionDrawing.Height;
                if (e.type == EventType.MouseDown && e.button == 0)
                {
                    PreviewChange(() => LogPreview(preview.InspectPart(x, y).Message));
                    e.Use();
                }
                else if (e.type == EventType.ScrollWheel)
                {
                    view.Turn(e.delta.y > 0 ? -1 : 1);
                    e.Use(); Repaint();
                }
            }
            if (view.Bounds(view.Selected, out int left, out int top, out int w, out int h))
                InspectionPreview.Highlight(InspectionPreview.Box(frame, left, top, w, h), true);
            EditorGUILayout.LabelField(view.SelectionLabel, view.Feedback, EditorStyles.wordWrappedLabel);
            var tools = preview.InspectionTools();
            if (tools != null)
                foreach (var choice in tools.Complete(tools.Prefix))
                    if (GUILayout.Button(choice.Label)) PreviewChange(() =>
                        LogPreview(preview.UseInspectionTool(tools, choice.Replacement, view.Title + "." + choice.Label).Message));
            using (new EditorGUILayout.HorizontalScope())
            {
                if (!string.IsNullOrEmpty(view.ReferenceId) && preview.CanLinkObject(view.ReferenceId) &&
                    GUILayout.Button(preview.KnownName(view.ReferenceId) + " · 명령에 넣기"))
                {
                    testCommand += view.ReferenceId;
                    GUI.FocusControl(null);
                }
                if (GUILayout.Button("닫기")) preview.CloseInspection();
            }
        }

        private void DrawPhotoTest(PhotoInspection photo)
        {
            EditorGUILayout.LabelField(photo.Title, EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("−")) photo.ZoomAt(0.8f);
                if (GUILayout.Button("+")) photo.ZoomAt(1.25f);
                if (GUILayout.Button("좌우 반전")) photo.Flip();
                if (GUILayout.Button("처음")) photo.Reset();
                if (GUILayout.Button("닫기")) preview.ClosePhoto();
            }
            var image = Resources.Load<Texture2D>(photo.Image);
            if (image == null)
            {
                EditorGUILayout.HelpBox("원본 사진을 찾을 수 없습니다. " + photo.Image, MessageType.Warning);
                return;
            }
            Rect frame = PhotoPreview.Draw(image, photo.Mirrored, position.width - 40, 420, photo);
            Event e = Event.current;
            if (frame.Contains(e.mousePosition))
            {
                var point = Rect.PointToNormalized(frame, e.mousePosition);
                if (e.type == EventType.MouseDown && e.button == 0)
                {
                    PreviewChange(() => LogPreview(preview.InspectPhoto(point.x, point.y).Message));
                    e.Use();
                }
                else if (e.type == EventType.ScrollWheel)
                {
                    photo.ZoomAt(e.delta.y < 0 ? 1.25f : 0.8f, point.x, point.y);
                    e.Use(); Repaint();
                }
                else if (e.type == EventType.MouseDrag && e.button == 1)
                {
                    photo.Pan(e.delta.x / frame.width, e.delta.y / frame.height);
                    e.Use(); Repaint();
                }
            }
            EditorGUILayout.LabelField(photo.Feedback ?? "", EditorStyles.wordWrappedLabel);
        }

        private void DrawReportTest()
        {
            if (!document.HasReport) return;
            EditorGUILayout.Space(8);
            CaseReportView report = preview.GetCaseReport(document.id);
            string title = report?.personal == true ? "개인 기록" : report?.IsFinal != true ? "조사 보고서" :
                report.additional ? "최종 보고서 · 추가 제출" : "최종 보고서";
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            if (report == null)
            {
                EditorGUILayout.LabelField("조사 착수 대기");
                return;
            }
            if (report.completed)
            {
                EditorGUILayout.HelpBox(report.personal ? "기록 대조 완료" : report.additional ? "추가 제출 완료" : "조사 완료", MessageType.Info);
                return;
            }
            if (report.waiting)
            {
                if (!string.IsNullOrWhiteSpace(report.lead)) EditorGUILayout.HelpBox(report.lead, MessageType.Info);
                EditorGUILayout.HelpBox(report.pageNumber + " / " + report.pageCount + " · 다음 답안의 조사 조건을 충족할 때까지 대기", MessageType.Info);
                return;
            }
            EditorGUILayout.LabelField(report.pageNumber + " / " + report.pageCount + " · " + report.pageTitle, EditorStyles.boldLabel);
            CaseReportData[] data = preview.CaseReportDataOptions(document.id);
            string[] ids = new[] { "" }.Concat(data.Select(item => item.id)).ToArray();
            string[] labels = new[] { "미제출" }.Concat(data.Select(item => item.name + " · " + item.type)).ToArray();
            foreach (CaseReportQuestionView question in report.questions)
            {
                EditorGUILayout.LabelField(question.prompt, EditorStyles.wordWrappedLabel);
                for (int i = 0; i < question.slots.Length; i++)
                {
                    CaseReportSlotView slot = question.slots[i];
                    int current = Mathf.Max(0, Array.IndexOf(ids, slot.selectedEntityId ?? ""));
                    int selected = EditorGUILayout.Popup(string.IsNullOrEmpty(slot.label) ? "자료 " + (i + 1) : slot.label, current, labels);
                    if (selected != current)
                        PreviewChange(() => preview.SetCaseReportAnswer(document.id, report.pageId, slot.id, ids[selected]));
                }
            }
            if (GUILayout.Button(report.personal ? "기록 대조" : report.IsFinal ? "최종 제출" : "이 페이지 제출"))
                PreviewChange(() =>
                {
                    CaseReportSubmission result = preview.SubmitCaseReportPage(document.id, report.pageId);
                    LogPreview(result.completed ? title + " 완료" :
                        result.accepted ? "보고서 페이지 승인" :
                        "보고서 제출 실패 · 미충족 제출칸 " + result.rejectedSlots.Length + "  " + result.feedback);
                });
        }

        private void PreviewChange(Action action)
        {
            Guard(() =>
            {
                var before = new HashSet<string>(AvailableCommandNodes().Select(node => node.id));
                var reports = document.nodes.Where(node => node.kind == CaseNodeKind.Response &&
                    !preview.GetTrigger(CodeCaseCompiler.ReportFlag(document.id, node.id))).ToArray();
                var discoveries = new HashSet<string>(preview.Discoveries.Select(item => item.entityId));
                var evidence = new HashSet<string>(preview.Evidence.Select(item => item.Id));
                int lastObservation = preview.Observations.Select(item => item.number).DefaultIfEmpty().Max();
                int lastWorldEvent = preview.WorldHistory.Select(item => item.number).DefaultIfEmpty().Max();
                action();
                foreach (CaseNode variant in reports.Where(node => preview.GetTrigger(CodeCaseCompiler.ReportFlag(document.id, node.id))))
                    LogPreview("실행안 완료 · " + variant.DisplayName);
                foreach (DiscoveryRecord item in preview.Discoveries.Where(item => !discoveries.Contains(item.entityId)))
                    LogPreview("발견 · " + preview.DisplayName(preview.Entity(item.entityId)));
                foreach (ObservationRecord item in preview.Observations.Where(item => item.number > lastObservation && item.field != "id" && item.field != "name"))
                    LogPreview("관측 · " + preview.ObservationText(item));
                foreach (WorldEventRecord item in preview.WorldHistory.Where(item => item.number > lastWorldEvent && !string.IsNullOrEmpty(item.field)))
                    LogPreview("세계 변경 · " + item.subjectId + "." + item.field + " → " + preview.Format(item.after));
                evidence.ExceptWith(preview.Evidence.Select(item => item.Id));
                foreach (string id in evidence) LogPreview("증거 회수 · " + id);
                foreach (CaseNode opened in AvailableCommandNodes().Where(node => !before.Contains(node.id)))
                    LogPreview("새 명령 · " + opened.DisplayName);
                Repaint();
            });
        }

        private IEnumerable<CaseNode> AvailableCommandNodes() => document.nodes.Where(node => node.kind == CaseNodeKind.Command &&
            preview.CaseCommandDenial(node.command.targetId, document.id + "." + node.id) == null);

        private void DrawConditionStatus(CaseNode node)
        {
            EditorGUILayout.Space(6);
            StoryCondition condition = previewGraph.Conditions(node);
            bool[] matches = condition.EvaluateChecks(preview);
            for (int i = 0; i < matches.Length; i++)
                EditorGUILayout.LabelField((matches[i] ? "충족 · " : "대기 · ") + condition.checks[i].Description, EditorStyles.wordWrappedLabel);
            if (node.kind != CaseNodeKind.Command) return;
            string denial = preview.CaseCommandDenial(node.command.targetId, document.id + "." + node.id);
            if (denial != null) EditorGUILayout.LabelField("대기 · " + denial, EditorStyles.wordWrappedLabel);
            foreach (CaseNode variant in previewGraph.Responses(node))
            {
                bool eligible = denial == null && previewGraph.Conditions(variant).Matches(preview) &&
                    (!UsesMailGraph || (UsesActionFlow ? node.command.argumentIds : variant.response.argumentIds).All(preview.CanLinkObject));
                bool completed = preview.GetTrigger(CodeCaseCompiler.ReportFlag(document.id, variant.id));
                string caption = (eligible ? "실행 조건 충족" : "실행 조건 대기") + " · " + variant.DisplayName + (completed ? " ✓" : "");
                EditorGUILayout.LabelField(caption, EditorStyles.wordWrappedLabel);
            }
        }

        private void LogPreview(string message)
        {
            if (testLog.Count == 60) testLog.RemoveAt(0);
            testLog.Add(ObjectReferenceText.PlainText(message));
        }

    }
}
