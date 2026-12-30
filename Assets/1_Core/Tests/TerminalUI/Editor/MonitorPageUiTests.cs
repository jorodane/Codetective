#if UNITY_EDITOR
using Codetective.Presentation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Codetective.Operations;
using Codetective.Gameplay;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Codetective.Terminal.Tests.UI
{
    public sealed class MonitorPageUiTests
    {
        private GameObject canvas;
        private GameObject root;
        private MonitorPageHost host;
        private TerminalController terminal;
        private TerminalInputField input;
        private KernelRuntime runtime;

        [SetUp]
        public void SetUp()
        {
            canvas = new GameObject("Monitor regression", typeof(RectTransform), typeof(Canvas));
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/1_Core/Prefabs/TerminalPanel.prefab");
            Assert.That(prefab, Is.Not.Null);
            root = Object.Instantiate(prefab, canvas.transform);
            host = root.GetComponent<MonitorPageHost>(); terminal = root.GetComponent<TerminalController>();
            input = root.GetComponentInChildren<TerminalInputField>(true);
            runtime = ClinicScenario.Create(); terminal.AttachRuntime(runtime);
            terminal.SetInteractionEnabled(false); host.Initialize();
        }
        [TearDown] public void Cleanup() { if (canvas != null) Object.DestroyImmediate(canvas); }
        [Test]
        public void SilentRecordingUsesTheKernelAndReleasesInputAfterCloseOrPageChange()
        {
            runtime.Register(new Entity("tape", "시험 녹취", runtime.Schemas.Require("Recording")));
            runtime.RegisterRecording("tape", new[]
            {
                new RecordingSegment { text = "여보세요?", voiceTag = "line" },
                new RecordingSegment { kind = RecordingPart.Silence, seconds = 1 },
                new RecordingSegment { text = "들리세요?", voiceTag = "line" }
            });
            terminal.SetInteractionEnabled(true);
            host.ShowPage("kernel");
            Assert.That(runtime.Execute("tape.재생하기()").Success, Is.True);
            Invoke(terminal, "LateUpdate");
            Transform panel = host.CurrentPage.transform.Find("RecordingReview");
            Assert.That(panel.gameObject.activeSelf, Is.True);
            Assert.That(input.interactable, Is.False);
            Assert.That(panel.GetComponentInChildren<AudioSource>(true), Is.Null);
            Assert.That(panel.Find("Waveform").GetComponent<CanvasRenderer>(), Is.Not.Null);
            var alias = panel.Find("VoiceAlias").GetComponent<MonitorNoteInput>();
            Button Control(string name) => panel.GetComponentsInChildren<Button>(true).Single(b => b.name == name);
            Control("재생").onClick.Invoke();
            Assert.That(runtime.ActiveRecording.Playing, Is.False);
            alias.text = "교환원?";
            Control("이름 적용").onClick.Invoke();
            Control("다음 구간").onClick.Invoke();
            Assert.That(alias.gameObject.activeSelf, Is.False);
            Control("끝").onClick.Invoke();
            Assert.That(alias.text, Is.EqualTo("교환원?"));
            Control("원래대로").onClick.Invoke();
            Control("이전 구간").onClick.Invoke();
            Control("처음").onClick.Invoke();
            Assert.That(alias.text, Is.Empty);
            Assert.That(terminal.TryCloseRecording(), Is.True);
            Assert.That(input.interactable, Is.True);
            Assert.That(panel.gameObject.activeSelf, Is.False);
            Assert.That(terminal.TryCloseRecording(), Is.False);
            Assert.That(runtime.Execute("tape.play()").Success, Is.True);
            Invoke(terminal, "LateUpdate");
            host.ShowPage("mail");
            Assert.That(runtime.ActiveRecording, Is.Null);
            Assert.That(panel.gameObject.activeSelf, Is.False);
        }

        [Test]
        public void KernelOpensThePhotoOnItsOwnScreenAndRestoresInputWhenClosed()
        {
            var photo = new Entity("booth", "Booth", runtime.Schemas.Require("Photo")) { PhotoMirrored = true };
            photo.SetValue("image", Datum.Text("CasePhotos/FairNoon"));
            runtime.Register(photo);
            terminal.SetInteractionEnabled(true);
            host.ShowPage("kernel");
            Assert.That(runtime.Execute("booth.view()").Success, Is.True);
            Invoke(terminal, "LateUpdate");
            Transform panel = host.CurrentPage.transform.Find("PhotoInspection");
            Assert.That(panel.gameObject.activeSelf, Is.True);
            Assert.That(input.interactable, Is.False);
            RawImage screen = panel.GetComponentInChildren<RawImage>();
            Assert.That(screen.texture, Is.Not.Null);
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Assert.That(screen.enabled, Is.True);
                Assert.That(screen.material.GetVector("_PhotoGrid").x, Is.GreaterThan(0));
                Assert.That(screen.uvRect.width, Is.LessThan(0));
                panel.GetComponentsInChildren<Button>().Single(b => b.name == "좌우 반전").onClick.Invoke();
                Assert.That(screen.uvRect.width, Is.GreaterThan(0));
                panel.GetComponentsInChildren<Button>().Single(b => b.name == "+").onClick.Invoke();
                Assert.That(screen.uvRect.width, Is.LessThan(1));
            }
            Assert.That(terminal.TryClosePhoto(), Is.True);
            Assert.That(runtime.ActivePhoto, Is.Null);
            Assert.That(input.interactable, Is.True);
            Assert.That(panel.gameObject.activeSelf, Is.False);
            Assert.That(terminal.TryClosePhoto(), Is.False);
        }

        [Test]
        public void CompletedCallKeepsTheFarewellAndLeaveButtonAcrossTabChanges()
        {
            runtime.RegisterTerminalConversation(new TerminalConversationDefinition
            {
                id = "farewell", speaker = "현장지원과", keepEndScreen = true,
                steps = new[] { new TerminalConversationStep { id = "end",
                    lines = new[] { new TerminalDialogueLine { text = "그럼 행운을 빕니다." } } } }
            });
            terminal.SetInteractionEnabled(true);
            host.ShowPage("kernel");
            runtime.AdvanceTerminalConversation(1000);
            Invoke(terminal, "LateUpdate");
            host.ShowPage("mail");
            host.ShowPage("kernel");
            Invoke(terminal, "LateUpdate");
            Transform panel = host.CurrentPage.transform.Find("TerminalContact");
            Assert.That(panel.gameObject.activeSelf, Is.True);
            Assert.That(panel.Find("ContactStatus").GetComponent<Text>().text, Is.EqualTo("연결 종료됨"));
            Assert.That(Field<Text>(terminal, "transcript").text, Does.Contain("그럼 행운을 빕니다.").And.Contain("← 연결 종료"));
            Assert.That(input.interactable, Is.False);
            Assert.That(((Text)input.placeholder).text, Is.Empty);
            Button leave = panel.Find("ContactAction").GetComponent<Button>();
            Assert.That(leave.GetComponentInChildren<Text>().text, Is.EqualTo("나가기"));
            Assert.That(leave.interactable, Is.True);
            leave.onClick.Invoke();
            Invoke(terminal, "LateUpdate");
            Assert.That(panel.gameObject.activeSelf, Is.False);
            Assert.That(input.interactable, Is.True);
            Assert.That(Field<Text>(terminal, "transcript").text, Does.Not.Contain("행운").And.Contain("← 연결 종료"));
        }

        [Test]
        public void TheOpeningRequestAndConnectedCallShareTheSameContactPanel()
        {
            var scenario = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/ClinicScenario.asset");
            Assert.That(scenario, Is.Not.Null); KernelRuntime r = scenario.CreateRuntime(); terminal.AttachRuntime(r); terminal.SetInteractionEnabled(true);
            var tab = Field<Dictionary<string, Button>>(host, "tabs")["kernel"];
            Assert.That(tab.GetComponentInChildren<Text>().text, Does.Not.EndWith(" (1)"));
            host.ShowPage("kernel");
            Assert.That(r.IsMailRead("government-intro"), Is.False);
            Assert.That(host.CurrentPage.transform.Find("TerminalContact"), Is.Null);
            host.ShowPage("mail");
            var mail = host.CurrentPage.GetComponent<MailMonitorPage>();
            Assert.That(r.IsMailRead("government-intro"), Is.True);
            Assert.That(r.TerminalIncomingConnectionId, Is.Null);
            var confirm = Field<Button>(mail, "accept");
            Assert.That(confirm.GetComponentInChildren<Text>().text, Is.EqualTo("확인"));
            confirm.onClick.Invoke();
            Assert.That(host.CurrentPage.Id, Is.EqualTo("mail"));
            Assert.That(confirm.interactable, Is.False);
            Assert.That(Field<Text>(mail, "feedback").text, Is.EqualTo("커널에 연결 요청이 도착했습니다."));
            Invoke(host, "RefreshHeader");
            Assert.That(tab.GetComponentInChildren<Text>().text, Does.EndWith(" (1)"));
            host.ShowPage("kernel");
            Assert.That(r.TerminalLineInProgress, Is.False); Assert.That(input.interactable, Is.False);
            Transform page = host.CurrentPage.transform;
            var commandField = (RectTransform)input.transform;
            var contact = (RectTransform)page.Find("TerminalContact");
            var status = contact.Find("ContactStatus").GetComponent<Text>();
            var action = contact.Find("ContactAction").GetComponent<Button>();
            var actionLabel = action.GetComponentInChildren<Text>();
            var frame = (RectTransform)contact.Find("PortraitFrame");
            var divider = (RectTransform)contact.Find("ContactDivider");
            var name = (RectTransform)contact.Find("ContactName");
            var ringingIcon = contact.Find("IncomingCallIcon").GetComponent<Text>();
            var ringingBackground = contact.Find("IncomingCallHighlight").GetComponent<Image>();
            float splitWidth = commandField.rect.width;
            Assert.That(contact.gameObject.activeSelf, Is.True);
            Assert.That(contact.GetComponent<Image>(), Is.Null);
            Assert.That(status.text, Is.EqualTo("연결 요청"));
            Assert.That(actionLabel.text, Is.EqualTo("수락"));
            Assert.That(name.GetComponent<Text>().text, Is.EqualTo("현장지원과"));
            Assert.That(frame.rect.width / frame.rect.height, Is.EqualTo(4f / 3f).Within(0.001f));
            Assert.That(frame.anchoredPosition.y, Is.LessThan(((RectTransform)contact.Find("ContactRule")).anchoredPosition.y));
            Assert.That(name.anchoredPosition.y, Is.LessThan(frame.anchoredPosition.y - frame.rect.height));
            Assert.That(divider.anchoredPosition.x, Is.GreaterThan(contact.rect.width));
            Assert.That(contact.anchoredPosition.x + divider.anchoredPosition.x + divider.rect.width, Is.LessThan(commandField.anchoredPosition.x));
            Assert.That(frame.gameObject.activeSelf, Is.False);
            Assert.That(ringingIcon.gameObject.activeSelf, Is.True);
            Assert.That(ringingIcon.text, Is.EqualTo("☎"));
            Assert.That(ringingIcon.font.HasCharacter('☎'), Is.True);
            Assert.That(ringingIcon.fontSize, Is.GreaterThan(name.GetComponent<Text>().fontSize * 3));
            float iconCenterY = ringingIcon.rectTransform.anchoredPosition.y - ringingIcon.rectTransform.rect.height * 0.5f;
            Assert.That(iconCenterY, Is.EqualTo(-contact.rect.height * 0.5f).Within(0.1f));
            Assert.That(ringingBackground.gameObject.activeSelf, Is.True);
            SetField(host, "connectionBlinkStarted", Time.unscaledTime - 0.25f);
            Invoke(terminal, "LateUpdate");
            float bright = ringingBackground.color.grayscale;
            SetField(host, "connectionBlinkStarted", Time.unscaledTime - 0.75f);
            Invoke(terminal, "LateUpdate");
            Assert.That(ringingBackground.color.grayscale, Is.LessThan(bright));
            Assert.That(page.Find("LogHeading"), Is.Null); Assert.That(page.Find("Help"), Is.Null);

            action.onClick.Invoke();
            Assert.That(r.TerminalLineInProgress, Is.True); Assert.That(input.interactable, Is.True); Assert.That(input.readOnly, Is.False);
            Assert.That(input.isFocused, Is.False);
            Assert.That(status.text, Is.EqualTo("연결됨")); Assert.That(actionLabel.text, Is.EqualTo("연결 끊기"));
            Assert.That(ringingIcon.gameObject.activeSelf, Is.False);
            Assert.That(ringingBackground.gameObject.activeSelf, Is.False);
            Assert.That(frame.gameObject.activeSelf, Is.True);
            Assert.That(frame.Find("PortraitBacking/UnknownPortrait").gameObject.activeInHierarchy, Is.True);
            Assert.That(commandField.rect.width, Is.EqualTo(splitWidth).Within(0.1f));
            var send = (RectTransform)input.transform.Find("CommandAction");
            Assert.That(send.anchorMax.x, Is.EqualTo(1f));
            Assert.That(input.textComponent.rectTransform.offsetMax.x, Is.LessThan(send.offsetMin.x));
            Invoke(host, "RefreshHeader"); Assert.That(tab.GetComponentInChildren<Text>().text, Does.Not.EndWith(" (1)"));
            Assert.That(terminal.InteractionEnabled, Is.True); Assert.That(host.TryNavigate("mail"), Is.True);
            host.ShowPage("kernel"); r.AdvanceTerminalConversation(1000);
            Invoke(terminal, "LateUpdate");
            Assert.That(Field<Text>(terminal, "transcript").text, Does.Contain("→ 연결 시작 (현장지원과)")
                .And.Contain("Kernel을 찾으셨군요.").And.Not.Contain("[현장지원과]"));
            Assert.That(input.interactable, Is.True); Assert.That(input.isFocused, Is.False);
            action.onClick.Invoke();
            Assert.That(contact.gameObject.activeSelf, Is.False);
            Assert.That(commandField.rect.width, Is.GreaterThan(splitWidth));
            Assert.That(contact.rect.width, Is.EqualTo(commandField.rect.width * 0.25f).Within(1f));
            r.AdvanceTerminalRedial(3); Invoke(terminal, "LateUpdate"); Invoke(host, "RefreshHeader");
            Assert.That(tab.GetComponentInChildren<Text>().text, Does.EndWith(" (1)"));
            Assert.That(contact.gameObject.activeSelf, Is.True);
            Assert.That(status.text, Is.EqualTo("연결 요청"));
            Assert.That(ringingIcon.gameObject.activeSelf, Is.True);
            action.onClick.Invoke();
            Assert.That(status.text, Is.EqualTo("연결됨"));
            Assert.That(r.ConversationProgress("kernel-onboarding").deviations, Is.Zero);
        }
        [Test]
        public void SerializedCase01SampleRetainsContradictoryReportsThroughUnityJsonSaving()
        {
            var sample = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Story/InformationSample/Case01InformationSample.asset");
            Assert.That(sample, Is.Not.Null); KernelRuntime world = sample.CreateRuntime();
            Assert.That(world.IsDiscovered("VictorHale"), Is.False);
            Assert.That(world.Execute("매기.대화하기()").Success, Is.True); world.Tick(2);
            Assert.That(world.Execute("피해자 = VictorHale").Success, Is.True);
            Assert.That(world.Execute("참석기록.read()").Success, Is.True); world.Tick(2);
            Assert.That(world.Execute("피해자.attended").Value.number, Is.Zero);
            Assert.That(world.Entity("VictorHale").GetValue("attended").number, Is.EqualTo(1));
            Assert.That(world.Execute("참석여부 = 행사참석").Success, Is.True);
            Assert.That(world.Execute("레이첼.질문하기(참석여부)").Success, Is.True); world.Tick(2);
            Assert.That(world.Execute("에블린.질문하기(참석여부)").Success, Is.True); world.Tick(2);
            KernelRuntime loaded = sample.CreateRuntime(); loaded.Restore(JsonUtility.FromJson<KernelSnapshot>(JsonUtility.ToJson(world.Capture())));
            Assert.That(loaded.Observations.Count(o => o.subjectId == "VictorHale" && o.field == "attended"), Is.EqualTo(3));
            Assert.That(loaded.Observations.Any(o => o.source == "Evelyn" && o.statement.Contains("공식 참석자")), Is.True);
            Assert.That(loaded.LastKnownValue("VictorHale", "attended").number, Is.EqualTo(1));
            Assert.That(loaded.Data.Keys, Is.EquivalentTo(new[] { "피해자", "참석여부" }));
        }
        [Test]
        public void ClosingASystemMenuKeepsTheDayScreenAndItsSuspendedDraft()
        {
            host.ShowPage("kernel"); input.SetTextWithoutNotify("save draft");
            var dayRoot = new GameObject("Day", typeof(RectTransform)); dayRoot.transform.SetParent(root.transform, false);
            var day = dayRoot.AddComponent<TerminalDayView>(); day.Initialize(host, () => { }, () => { }); day.ShowIntro("DAY 1", "업무 시작");
            var menu = SystemMenu(new SystemMenuActions()); menu.Show(false); menu.Hide();
            Assert.That(host.SystemMenuVisible, Is.True); Assert.That(host.CurrentPage.gameObject.activeSelf, Is.False); Assert.That(terminal.PageVisible, Is.False);
            Assert.That(day.gameObject.activeSelf, Is.True); day.Hide();
            Assert.That(host.CurrentPage.Id, Is.EqualTo("kernel")); Assert.That(terminal.PageVisible, Is.True); Assert.That(input.text, Is.EqualTo("save draft"));
        }
        [TestCase("menu")]
        [TestCase("day")]
        [TestCase("mail")]
        public void DestroyingTheMonitorWithAnOpenOverlayDoesNotShowTheUnderlyingPage(string kind)
        {
            host.ShowPage("kernel");
            int shows = 0;
            Field<UnityEngine.Events.UnityEvent>(host.CurrentPage, "shown").AddListener(() => shows++);
            ShowOverlay(kind);

            Object.DestroyImmediate(canvas);

            Assert.That(canvas == null, Is.True);
            Assert.That(shows, Is.Zero, "Destroying an overlay must not reactivate another object in its dying hierarchy.");
        }
        [TestCase("menu")]
        [TestCase("day")]
        [TestCase("mail")]
        public void DestroyingOnlyAnOverlayRestoresThePageOnTheSurvivingHostsNextUpdate(string kind)
        {
            host.ShowPage("kernel"); input.SetTextWithoutNotify("save draft");
            MonitorPage page = host.CurrentPage;
            int shows = 0;
            Field<UnityEngine.Events.UnityEvent>(page, "shown").AddListener(() => shows++);
            MonoBehaviour overlay = ShowOverlay(kind);
            DestroyOverlay(overlay);

            Assert.That(host.HasOtherOverlay(new object()), Is.False);
            Assert.That(host.SystemMenuVisible, Is.True);
            Assert.That(page.gameObject.activeSelf, Is.False);
            Assert.That(terminal.PageVisible, Is.False);
            Assert.That(shows, Is.Zero);
            if (kind == "mail") Assert.That(Field<RectTransform>(host, "navigationRoot").gameObject.activeSelf, Is.False);

            Invoke(host, "LateUpdate");

            Assert.That(host.SystemMenuVisible, Is.False);
            Assert.That(page.gameObject.activeSelf, Is.True);
            Assert.That(terminal.PageVisible, Is.True);
            Assert.That(shows, Is.EqualTo(1));
            Assert.That(input.text, Is.EqualTo("save draft"));
            Assert.That(Field<RectTransform>(host, "navigationRoot").gameObject.activeSelf, Is.True);
            Assert.That(Field<Text>(host, "heading").enabled, Is.True);
            Assert.That(Field<Graphic>(host, "headerRule").enabled, Is.True);
        }
        [Test]
        public void DeferredOverlayCleanupDoesNotUncoverAnotherOpenOverlay()
        {
            host.ShowPage("kernel");
            MonitorPage page = host.CurrentPage;
            int shows = 0;
            Field<UnityEngine.Events.UnityEvent>(page, "shown").AddListener(() => shows++);
            MonoBehaviour notice = ShowOverlay("mail");
            var menu = (SystemMenuMonitorView)ShowOverlay("menu");
            DestroyOverlay(notice);
            Invoke(host, "LateUpdate");
            Assert.That(host.SystemMenuVisible, Is.True);
            Assert.That(page.gameObject.activeSelf, Is.False);
            Assert.That(Field<RectTransform>(host, "navigationRoot").gameObject.activeSelf, Is.True);

            DestroyOverlay(menu);
            var replacement = (SystemMenuMonitorView)ShowOverlay("menu");
            Invoke(host, "LateUpdate");
            Assert.That(host.SystemMenuVisible, Is.True);
            Assert.That(page.gameObject.activeSelf, Is.False);
            Assert.That(shows, Is.Zero);

            replacement.Hide();
            Assert.That(host.SystemMenuVisible, Is.False);
            Assert.That(page.gameObject.activeSelf, Is.True);
            Assert.That(terminal.PageVisible, Is.True);
            Assert.That(shows, Is.EqualTo(1));
        }
        [TestCase("menu")]
        [TestCase("mail")]
        public void LifecycleHideDefersRestoringThePageInsteadOfReactivatingItDuringDisable(string kind)
        {
            host.ShowPage("kernel");
            MonoBehaviour overlay = ShowOverlay(kind);
            if (overlay is SystemMenuMonitorView menu) menu.HideDeferred();
            else ((TerminalMailNotice)overlay).HideDeferred();

            Assert.That(overlay.gameObject.activeSelf, Is.False);
            Assert.That(host.CurrentPage.gameObject.activeSelf, Is.False);
            Assert.That(host.SystemMenuVisible, Is.True);
            Invoke(host, "LateUpdate");
            Assert.That(host.SystemMenuVisible, Is.False);
            Assert.That(host.CurrentPage.gameObject.activeSelf, Is.True);
        }
        private MonoBehaviour ShowOverlay(string kind)
        {
            if (kind == "menu")
            {
                var menu = SystemMenu(new SystemMenuActions());
                menu.Show(false);
                return menu;
            }
            var overlay = new GameObject("TestOverlay", typeof(RectTransform));
            overlay.transform.SetParent(root.transform, false);
            if (kind == "day")
            {
                var day = overlay.AddComponent<TerminalDayView>();
                day.Initialize(host, () => { }, () => { });
                day.ShowIntro("DAY 1", "업무 시작");
                return day;
            }
            var notice = overlay.AddComponent<TerminalMailNotice>();
            notice.Initialize(host, 0.55f);
            Assert.That(notice.Show(1), Is.True);
            return notice;
        }
        private static void DestroyOverlay(MonoBehaviour overlay)
        {
            // Invoke the lifecycle message explicitly so this also covers edit-mode
            // destruction without relying on play-mode MonoBehaviour callbacks.
            Invoke(overlay, "OnDestroy");
            Object.DestroyImmediate(overlay.gameObject);
        }
        [Test]
        public void ProfileAndEvidencePhotosRespectKnowledgeAndDynamicAccess()
        {
            var catalog = ScriptableObject.CreateInstance<ProfileCatalog>(); var person = ScriptableObject.CreateInstance<CharacterProfileAsset>();
            var tool = ScriptableObject.CreateInstance<ToolProfileAsset>(); var texture = new Texture2D(4, 4); Sprite sprite = Sprite.Create(texture, new Rect(0, 0, 4, 4), Vector2.zero);
            try
            {
                person.worldId = "client"; person.photo = sprite; person.availability.triggersOn = new[] { "photo.known" };
                tool.worldId = "toolkit"; tool.photo = sprite; catalog.characters = new[] { person }; catalog.tools = new[] { tool }; host.AttachProfiles(catalog);
                Assert.That(host.PortraitFor("client"), Is.Null); runtime.SetTrigger("photo.known", true); Assert.That(host.PortraitFor("client"), Is.SameAs(sprite));
                Assert.That(host.EvidencePhotoFor("toolkit"), Is.Null); runtime.Facts.Add("coffee_received"); runtime.CollectEvidence(runtime.Reference(runtime.Entity("toolkit")));
                terminal.SetInteractionEnabled(true); host.ShowPage("evidence"); EvidenceMonitorPage page = host.CurrentPage.GetComponent<EvidenceMonitorPage>(); page.SelectEvidence("toolkit");
                Assert.That(Field<Image>(page, "photo").sprite, Is.SameAs(sprite)); runtime.Entity("toolkit").SetEntityAccess(PlayerAccess.Internal); Invoke(page, "Refresh");
                Assert.That(host.EvidencePhotoFor("toolkit"), Is.Null); Assert.That(Field<Image>(page, "photo").enabled, Is.False); Assert.That(Field<Image>(page, "photo").sprite, Is.Null);
            }
            finally { Object.DestroyImmediate(catalog); Object.DestroyImmediate(person); Object.DestroyImmediate(tool); Object.DestroyImmediate(sprite); Object.DestroyImmediate(texture); }
        }

        private SystemMenuMonitorView SystemMenu(SystemMenuActions actions)
        {
            var menu = new GameObject("SystemMenu", typeof(RectTransform)); menu.transform.SetParent(root.transform, false);
            var view = menu.AddComponent<SystemMenuMonitorView>(); view.Initialize(host, actions); terminal.SetInteractionEnabled(true); return view;
        }
        private static Button MenuButton(SystemMenuMonitorView view, string label) => view.GetComponentsInChildren<Button>().Single(b => b.GetComponentInChildren<Text>().text == label);
        [Test]
        public void TitleLocksNavigationAndKeepsTheCommandDraftOutsidePageHistory()
        {
            host.ShowPage("kernel"); input.SetTextWithoutNotify("save 작성중"); bool back = host.CanGoBack; int starts = 0;
            var menu = SystemMenu(new SystemMenuActions { NewGame = _ => starts++, ReadSaves = () => Array.Empty<SystemSaveInfo>() });
            menu.Show(true);
            Assert.That(menu.GetComponentsInChildren<Button>().Select(b => b.GetComponentInChildren<Text>().text), Is.EqualTo(new[] { "이어하기", "불러오기", "처음부터", "설정", "끝내기" }));
            Assert.That(menu.GetComponentInParent<Canvas>(), Is.SameAs(canvas.GetComponent<Canvas>()));
            Assert.That(terminal.PageVisible, Is.False); Assert.That(host.TryNavigate("mail"), Is.False); Assert.That(host.TryCycleTab(1), Is.False);
            host.GoBack(); Assert.That(host.CurrentPage.Id, Is.EqualTo("kernel")); Assert.That(host.CanGoBack, Is.EqualTo(back));
            Assert.That(MenuButton(menu, "불러오기").interactable, Is.False);
            Assert.That(MenuButton(menu, "이어하기").interactable, Is.False); MenuButton(menu, "이어하기").onClick.Invoke(); Assert.That(MenuButton(menu, "처음부터"), Is.Not.Null);
            MenuButton(menu, "처음부터").onClick.Invoke(); Assert.That(starts, Is.Zero);
            Assert.That(menu.GetComponentsInChildren<SystemSaveRow>().Length, Is.EqualTo(3));
            MenuButton(menu, "이 슬롯에서 시작").onClick.Invoke(); Assert.That(starts, Is.EqualTo(1));
            MenuButton(menu, "설정").onClick.Invoke(); Assert.That(menu.HandleEscape(), Is.True); Assert.That(menu.HandleEscape(), Is.True);
            menu.Hide(); Assert.That(host.CurrentPage.Id, Is.EqualTo("kernel")); Assert.That(terminal.PageVisible, Is.True);
            Assert.That(input.text, Is.EqualTo("save 작성중")); Assert.That(input.isFocused, Is.False);
        }
        [Test]
        public void PauseProvidesTheSaveSlotGuideAndSettingsWithoutExposingOtherPages()
        {
            string loaded = null; int saves = 0, resumes = 0, titles = 0;
            var menu = SystemMenu(new SystemMenuActions { Load = id => loaded = id, Save = () => saves++, Resume = () => resumes++, Title = () => titles++,
                ReadSaves = () => new[] { new SystemSaveInfo { Id = "slot-1", Available = true, Occupied = true, Day = 3, GameTime = "10:00", Kind = "Auto", Situation = "상담 중", SavedAt = "2026-11-18 10:00:00" },
                    new SystemSaveInfo { Id = "slot-2", Available = true, Occupied = true, Day = 2, GameTime = "09:00", Kind = "수동 저장", Situation = "상담 대기", SavedAt = "2026-11-17 09:00:00" } } });
            menu.Show(false);
            Assert.That(menu.GetComponentsInChildren<Button>().Select(b => b.GetComponentInChildren<Text>().text),
                Is.EqualTo(new[] { "계속하기", "저장하기", "다른 슬롯에 저장", "불러오기", "가이드", "설정", "타이틀 화면" }));
            MenuButton(menu, "저장하기").onClick.Invoke(); Assert.That(saves, Is.EqualTo(1));
            MenuButton(menu, "불러오기").onClick.Invoke(); Assert.That(menu.GetComponentsInChildren<Text>().Any(t => t.text == "DAY 3\n10:00"), Is.True);
            menu.SelectSave("slot-2"); MenuButton(menu, "이 슬롯 불러오기").onClick.Invoke(); Assert.That(loaded, Is.EqualTo("slot-2")); Assert.That(menu.HandleEscape(), Is.True);
            MenuButton(menu, "가이드").onClick.Invoke(); Assert.That(menu.GetComponentsInChildren<Text>().Any(t => t.text.Contains("ESC 물건 내려놓기 → 전체 보기 → 메뉴")), Is.True);
            Assert.That(menu.HandleEscape(), Is.True); Assert.That(menu.HandleEscape(), Is.False);
            MenuButton(menu, "계속하기").onClick.Invoke(); Assert.That(resumes, Is.EqualTo(1));
            Button title = MenuButton(menu, "타이틀 화면"); menu.Hide(); title.onClick.Invoke(); Assert.That(titles, Is.Zero);
        }
        [Test]
        public void TitleContinueLoadsTheNewestAvailableSlotAndIgnoresTheSelectedSlot()
        {
            string loaded = null;
            var slots = new[] { new SystemSaveInfo { Id = "slot-1", Occupied = true, Order = 9 },
                new SystemSaveInfo { Id = "slot-2", Available = true, Occupied = true, Order = 8 },
                new SystemSaveInfo { Id = "slot-3", Available = true, Occupied = true, Order = 7 } };
            var menu = SystemMenu(new SystemMenuActions { Load = id => loaded = id, ReadSaves = () => slots });
            menu.Show(true);
            MenuButton(menu, "불러오기").onClick.Invoke();
            menu.SelectSave("slot-3");
            Assert.That(menu.HandleEscape(), Is.True); Assert.That(loaded, Is.Null);
            MenuButton(menu, "이어하기").onClick.Invoke();
            Assert.That(loaded, Is.EqualTo("slot-2"));
            Assert.That(menu.GetComponentInChildren<SystemSaveRow>(), Is.Null);

            slots[0] = new SystemSaveInfo { Id = "slot-1", Available = true, Occupied = true, Order = 10 };
            menu.RefreshSaveList(); MenuButton(menu, "이어하기").onClick.Invoke();
            Assert.That(loaded, Is.EqualTo("slot-1"));
        }
        [Test]
        public void TitleLoadShowsAllThreeFixedSlotsWithoutScrollingAndOnlyLoadsAvailableProgress()
        {
            string loaded = null;
            var slots = new[] { new SystemSaveInfo { Id = "slot-1", Available = true, Occupied = true, Day = 1, Order = 1 },
                new SystemSaveInfo { Id = "slot-2", Available = true, Occupied = true, Day = 2, Order = 2 },
                new SystemSaveInfo { Id = "slot-3", Situation = "비어 있음" } };
            var menu = SystemMenu(new SystemMenuActions { Load = id => loaded = id, ReadSaves = () => slots }); menu.Show(true);
            MenuButton(menu, "불러오기").onClick.Invoke(); Assert.That(loaded, Is.Null);
            Assert.That(menu.GetComponentInChildren<CrtScrollRect>(), Is.Null);
            var rows = menu.GetComponentsInChildren<SystemSaveRow>();
            Assert.That(rows.Length, Is.EqualTo(3)); Assert.That(rows[2].interactable, Is.False);
            slots[1].Kind = "빠른 저장"; menu.RefreshSaveList();
            Assert.That(menu.GetComponentsInChildren<Text>().Any(text => text.text == "빠른 저장"), Is.True);
            menu.SelectSave("slot-1"); menu.SelectSave("slot-3"); MenuButton(menu, "이 슬롯 불러오기").onClick.Invoke();
            Assert.That(loaded, Is.EqualTo("slot-1")); Assert.That(menu.HandleEscape(), Is.True); Assert.That(menu.IsTitle, Is.True);
        }
        [Test]
        public void NewAndSaveCopyChooseAFixedSlotAndRequireConfirmationForExistingProgress()
        {
            string started = null, copied = null;
            var slots = new[] { new SystemSaveInfo { Id = "slot-1", Available = true, Occupied = true },
                new SystemSaveInfo { Id = "slot-2", Available = true, Occupied = true },
                new SystemSaveInfo { Id = "slot-3" } };
            var menu = SystemMenu(new SystemMenuActions { NewGame = id => started = id, SaveAs = id => copied = id,
                CurrentSlot = () => "slot-1", ReadSaves = () => slots });
            menu.Show(true); MenuButton(menu, "처음부터").onClick.Invoke();
            menu.SelectSave("slot-2"); MenuButton(menu, "이 슬롯에서 시작").onClick.Invoke();
            Assert.That(started, Is.Null); MenuButton(menu, "취소").onClick.Invoke(); Assert.That(started, Is.Null);
            MenuButton(menu, "이 슬롯에서 시작").onClick.Invoke(); MenuButton(menu, "덮어쓰기").onClick.Invoke();
            Assert.That(started, Is.EqualTo("slot-2"));
            menu.Show(false); MenuButton(menu, "다른 슬롯에 저장").onClick.Invoke();
            Assert.That(menu.GetComponentsInChildren<SystemSaveRow>()[0].interactable, Is.False);
            MenuButton(menu, "이 슬롯에 저장").onClick.Invoke(); Assert.That(copied, Is.EqualTo("slot-3"));
            copied = null; MenuButton(menu, "다른 슬롯에 저장").onClick.Invoke(); menu.SelectSave("slot-2");
            MenuButton(menu, "이 슬롯에 저장").onClick.Invoke(); Assert.That(copied, Is.Null);
            MenuButton(menu, "덮어쓰기").onClick.Invoke(); Assert.That(copied, Is.EqualTo("slot-2"));
        }
        [Test]
        public void DeletingASaveRequiresConfirmationAndRefreshesTheContinueTarget()
        {
            string deleted = null, loaded = null;
            int calls = 0;
            var slots = new[] { new SystemSaveInfo { Id = "slot-1", Available = true, Occupied = true, Order = 1 },
                new SystemSaveInfo { Id = "slot-2", Available = true, Occupied = true, Order = 2 },
                new SystemSaveInfo { Id = "slot-3" } };
            var menu = SystemMenu(new SystemMenuActions
            {
                Load = id => loaded = id, ReadSaves = () => slots,
                DeleteSave = id =>
                {
                    calls++; deleted = id;
                    int index = Array.FindIndex(slots, slot => slot.Id == id);
                    slots[index] = new SystemSaveInfo { Id = id };
                    return "저장 슬롯을 삭제했습니다.";
                }
            });
            menu.Show(true); MenuButton(menu, "불러오기").onClick.Invoke(); menu.SelectSave("slot-2");
            MenuButton(menu, "슬롯 삭제").onClick.Invoke();
            Assert.That(calls, Is.Zero); Assert.That(menu.GetComponentsInChildren<Text>().Any(t => t.text.Contains("슬롯 2의 진행을 삭제")), Is.True);
            MenuButton(menu, "취소").onClick.Invoke(); Assert.That(calls, Is.Zero);
            MenuButton(menu, "슬롯 삭제").onClick.Invoke(); Assert.That(menu.HandleEscape(), Is.True); Assert.That(calls, Is.Zero);
            MenuButton(menu, "슬롯 삭제").onClick.Invoke(); MenuButton(menu, "삭제하기").onClick.Invoke();
            Assert.That(calls, Is.EqualTo(1)); Assert.That(deleted, Is.EqualTo("slot-2"));
            Assert.That(menu.GetComponentsInChildren<SystemSaveRow>().Length, Is.EqualTo(3));
            Assert.That(menu.GetComponentsInChildren<SystemSaveRow>()[1].interactable, Is.False);
            MenuButton(menu, "돌아가기").onClick.Invoke(); MenuButton(menu, "이어하기").onClick.Invoke();
            Assert.That(loaded, Is.EqualTo("slot-1"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void NewAndCopySlotPickersCanDeleteAndReuseAnInactiveSlotWithoutLeavingThePicker(bool title)
        {
            string picker = title ? "처음부터" : "다른 슬롯에 저장";
            string section = title ? "new-slot" : "save-slot";
            string primary = title ? "이 슬롯에서 시작" : "이 슬롯에 저장";
            string help = title ? "자동 저장과 빠른 저장은 선택한 진행 슬롯에 기록됩니다." : "복사해도 현재 자동 저장 슬롯은 변경되지 않습니다.";
            string used = null, deleted = null;
            int calls = 0;
            bool fail = true;
            var slots = new[] { new SystemSaveInfo { Id = "slot-1", Available = true, Occupied = true, Active = true },
                new SystemSaveInfo { Id = "slot-2", Available = true, Occupied = true },
                new SystemSaveInfo { Id = "slot-3" } };
            var menu = SystemMenu(new SystemMenuActions
            {
                NewGame = id => used = id, SaveAs = id => used = id, CurrentSlot = () => "slot-1", ReadSaves = () => slots,
                DeleteSave = id =>
                {
                    calls++;
                    if (fail) return "삭제 실패";
                    deleted = id;
                    slots[Array.FindIndex(slots, slot => slot.Id == id)] = new SystemSaveInfo { Id = id };
                    return "저장 슬롯을 삭제했습니다.";
                }
            });
            menu.Show(title); MenuButton(menu, picker).onClick.Invoke();
            Assert.That(Field<string>(menu, "selectedSaveId"), Is.EqualTo("slot-3"));
            Assert.That(MenuButton(menu, "슬롯 삭제").interactable, Is.False);
            Assert.That(Field<Text>(menu, "message").text, Is.EqualTo(help));
            menu.SelectSave("slot-1");
            Assert.That(MenuButton(menu, "슬롯 삭제").interactable, Is.EqualTo(title));
            if (!title)
            {
                Assert.That(menu.GetComponentsInChildren<SystemSaveRow>()[0].interactable, Is.False);
                MenuButton(menu, "슬롯 삭제").onClick.Invoke();
                Assert.That(calls, Is.Zero);
            }
            menu.SelectSave("slot-2");
            Assert.That(MenuButton(menu, "슬롯 삭제").interactable, Is.True);
            MenuButton(menu, "슬롯 삭제").onClick.Invoke();
            Assert.That(Field<Text>(menu, "message").text, Does.Contain("슬롯 2의 진행을 삭제"));
            MenuButton(menu, "취소").onClick.Invoke();
            Assert.That(Field<string>(menu, "section"), Is.EqualTo(section));
            Assert.That(Field<string>(menu, "selectedSaveId"), Is.EqualTo("slot-2"));
            MenuButton(menu, "슬롯 삭제").onClick.Invoke();
            Assert.That(menu.HandleEscape(), Is.True);
            Assert.That(Field<string>(menu, "section"), Is.EqualTo(section));
            Assert.That(Field<string>(menu, "selectedSaveId"), Is.EqualTo("slot-2"));
            Assert.That(calls, Is.Zero);

            MenuButton(menu, "슬롯 삭제").onClick.Invoke(); MenuButton(menu, "삭제하기").onClick.Invoke();
            Assert.That(Field<string>(menu, "section"), Is.EqualTo(section));
            Assert.That(Field<Text>(menu, "message").text, Is.EqualTo("삭제 실패"));
            Assert.That(MenuButton(menu, "슬롯 삭제").interactable, Is.True);
            Assert.That(slots[1].Occupied, Is.True);
            fail = false;
            MenuButton(menu, "슬롯 삭제").onClick.Invoke(); MenuButton(menu, "삭제하기").onClick.Invoke();
            Assert.That(calls, Is.EqualTo(2));
            Assert.That(deleted, Is.EqualTo("slot-2"));
            Assert.That(Field<string>(menu, "section"), Is.EqualTo(section));
            Assert.That(Field<string>(menu, "selectedSaveId"), Is.EqualTo("slot-2"));
            Assert.That(Field<Text>(menu, "message").text, Is.EqualTo("저장 슬롯을 삭제했습니다."));
            Assert.That(MenuButton(menu, "슬롯 삭제").interactable, Is.False);
            Assert.That(MenuButton(menu, primary).interactable, Is.True);
            Assert.That(slots[0].Occupied, Is.True);
            MenuButton(menu, primary).onClick.Invoke();
            Assert.That(used, Is.EqualTo("slot-2"), "A deleted slot can be reused immediately without a second overwrite confirmation.");
        }

        [Test]
        public void DamagedSlotsCanBeDeletedButTheActiveProgressCannotBeDeletedWhilePlaying()
        {
            string deleted = null, loaded = null;
            var slots = new[] { new SystemSaveInfo { Id = "slot-1", Available = true, Occupied = true, Active = true },
                new SystemSaveInfo { Id = "slot-2", Occupied = true, Situation = "읽기 실패" },
                new SystemSaveInfo { Id = "slot-3" } };
            var menu = SystemMenu(new SystemMenuActions
            {
                Load = id => loaded = id, CurrentSlot = () => "slot-1", ReadSaves = () => slots,
                DeleteSave = id =>
                {
                    deleted = id;
                    slots[Array.FindIndex(slots, slot => slot.Id == id)] = new SystemSaveInfo { Id = id };
                    return "삭제되었습니다.";
                }
            });
            menu.Show(false); MenuButton(menu, "불러오기").onClick.Invoke(); menu.SelectSave("slot-1");
            Button delete = MenuButton(menu, "슬롯 삭제");
            Assert.That(delete.interactable, Is.False);
            delete.onClick.Invoke(); Assert.That(deleted, Is.Null);
            menu.SelectSave("slot-2");
            Assert.That(delete.interactable, Is.True);
            Assert.That(MenuButton(menu, "이 슬롯 불러오기").interactable, Is.False);
            menu.GetComponentsInChildren<SystemSaveRow>()[1].OnSubmit(new BaseEventData(EventSystem.current));
            Assert.That(loaded, Is.Null);
            delete.onClick.Invoke(); MenuButton(menu, "삭제하기").onClick.Invoke();
            Assert.That(deleted, Is.EqualTo("slot-2"));

            menu.Show(true); MenuButton(menu, "불러오기").onClick.Invoke(); menu.SelectSave("slot-1");
            Assert.That(MenuButton(menu, "슬롯 삭제").interactable, Is.True);
        }

        [Test]
        public void QuitRequiresConfirmationAndEscapeOrNoReturnsToTheTitle()
        {
            int quits = 0; var menu = SystemMenu(new SystemMenuActions { Quit = () => quits++ }); menu.Show(true);
            MenuButton(menu, "끝내기").onClick.Invoke(); Assert.That(quits, Is.Zero);
            Assert.That(menu.GetComponentsInChildren<Text>().Any(t => t.text == "정말 끝내시겠습니까?"), Is.True);
            MenuButton(menu, "아니요").onClick.Invoke(); Assert.That(quits, Is.Zero);
            MenuButton(menu, "끝내기").onClick.Invoke(); Assert.That(menu.HandleEscape(), Is.True); Assert.That(quits, Is.Zero);
            MenuButton(menu, "끝내기").onClick.Invoke(); MenuButton(menu, "예, 끝내기").onClick.Invoke(); Assert.That(quits, Is.EqualTo(1));
        }
        [TestCase(true)]
        [TestCase(false)]
        public void VideoSlidersIndependentlyPreviewAndRestoreTheCrtSignal(bool title)
        {
            const string linesKey = "Codetective.CrtScanlines", noiseKey = "Codetective.CrtNoise", effectsKey = "Codetective.MotionStrength";
            float? Saved(string key) => PlayerPrefs.HasKey(key) ? PlayerPrefs.GetFloat(key) : (float?)null;
            void Restore(string key, float? value)
            {
                if (value.HasValue) PlayerPrefs.SetFloat(key, value.Value); else PlayerPrefs.DeleteKey(key);
            }
            float? oldLines = Saved(linesKey), oldNoise = Saved(noiseKey), oldEffects = Saved(effectsKey);
            float strength = PresentationMotion.Strength;
            float oldVolume = AudioListener.volume;
            var fresh = new GameObject("Next monitor", typeof(RectTransform), typeof(CrtScreen));
            try
            {
                PlayerPrefs.DeleteKey(linesKey); PlayerPrefs.DeleteKey(noiseKey);
                var display = root.GetComponent<CrtScreen>();
                SystemMenuMonitorView.ApplySavedSettings(display);
                WithEventSystem(events =>
                {
                    var menu = SystemMenu(new SystemMenuActions()); menu.Show(title);
                    MenuButton(menu, "설정").onClick.Invoke();
                    MenuButton(menu, "비디오").onClick.Invoke();
                    var sliders = menu.GetComponentsInChildren<CrtSlider>();
                    Assert.That(sliders.Length, Is.EqualTo(3));
                    var lines = sliders.Single(s => s.name == "CrtScanlines");
                    var noise = sliders.Single(s => s.name == "CrtNoise");
                    Assert.That(lines.navigation.selectOnUp, Is.SameAs(MenuButton(menu, "화면")));
                    Assert.That(lines.navigation.selectOnDown, Is.SameAs(noise));
                    var effects = sliders.Single(s => s.name == "MotionStrength");
                    Assert.That(noise.navigation.selectOnDown, Is.SameAs(effects));
                    Assert.That(effects.navigation.selectOnDown, Is.SameAs(MenuButton(menu, "돌아가기")));
                    effects.value = 1;
                    effects.value = 0;
                    Assert.That(PresentationMotion.Strength, Is.Zero);
                    Assert.That(lines.value, Is.EqualTo(0.35f).Within(0.001f));
                    Assert.That(noise.value, Is.EqualTo(0.20f).Within(0.001f));
                    Material material = menu.GetComponent<CrtMeshEffect>().GetModifiedMaterial(Graphic.defaultGraphicMaterial);
                    lines.value = 0;
                    Assert.That(Field<float>(display, "scanlineOpacity"), Is.Zero);
                    Assert.That(Field<float>(display, "grainOpacity"), Is.EqualTo(0.02f).Within(0.0001f));
                    noise.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Right });
                    Assert.That(noise.GetComponentsInChildren<Text>().Select(t => t.text), Does.Contain("30%"));
                    Assert.That(noise.fillRect.anchorMax.x, Is.EqualTo(0.3f).Within(0.001f));
                    if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                    {
                        Vector4 signal = material.GetVector("_CrtSignal");
                        Assert.That(signal.y, Is.Zero);
                        Assert.That(signal.w, Is.EqualTo(0.03f).Within(0.0001f));
                    }
                    noise.value = 0;
                    lines.value = 1;
                    Assert.That(Field<float>(display, "grainOpacity"), Is.Zero);
                    Assert.That(Field<float>(display, "scanlineOpacity"), Is.EqualTo(0.2f).Within(0.0001f));
                    if (title) MenuButton(menu, "오디오").onClick.Invoke();
                    menu.Hide();
                });
                var restored = fresh.GetComponent<CrtScreen>();
                PresentationMotion.Strength = 1;
                SystemMenuMonitorView.ApplySavedSettings(restored);
                Assert.That(PresentationMotion.Strength, Is.Zero);
                Assert.That(Field<float>(restored, "scanlineOpacity"), Is.EqualTo(0.2f).Within(0.0001f));
                Assert.That(Field<float>(restored, "grainOpacity"), Is.Zero);
            }
            finally
            {
                Object.DestroyImmediate(fresh);
                AudioListener.volume = oldVolume;
                Restore(linesKey, oldLines); Restore(noiseKey, oldNoise); Restore(effectsKey, oldEffects); PresentationMotion.Strength = strength; PlayerPrefs.Save();
            }
        }

        [Test]
        public void SettingsUseFourTabsAndVolumeIsOneHorizontalSettingWithAVisibleGauge()
        {
            const string volumeKey = "Codetective.MasterVolume";
            bool hadPreference = PlayerPrefs.HasKey(volumeKey); float oldPreference = PlayerPrefs.GetFloat(volumeKey), oldVolume = AudioListener.volume;
            EventSystem previous = EventSystem.current; var events = new GameObject("Settings navigation", typeof(EventSystem));
            try
            {
                EventSystem.current = events.GetComponent<EventSystem>(); AudioListener.volume = 0.5f;
                CommandLocale language = CommandLocale.Korean;
                bool actionsFirst = true;
                var menu = SystemMenu(new SystemMenuActions { GetLanguage = () => language, SetLanguage = value => language = value,
                    GetActionsFirst = () => actionsFirst, SetActionsFirst = value => actionsFirst = value }); menu.Show(true);
                MenuButton(menu, "설정").onClick.Invoke();
                foreach (string tab in new[] { "게임플레이", "비디오", "오디오", "입력" }) Assert.That(MenuButton(menu, tab), Is.Not.Null);
                SystemSettingChoice choice = menu.GetComponentsInChildren<SystemSettingChoice>().Single(c => c.name == "언어");
                choice.OnMove(new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Right }); Assert.That(language, Is.EqualTo(CommandLocale.English));
                var order = menu.GetComponentsInChildren<SystemSettingChoice>().Single(c => c.name == "권한 목록 순서");
                Assert.That(choice.navigation.selectOnDown, Is.SameAs(order));
                Assert.That(order.GetComponentsInChildren<Text>().Select(t => t.text), Does.Contain("행동 먼저"));
                order.onClick.Invoke();
                Assert.That(actionsFirst, Is.False);
                Assert.That(order.GetComponentsInChildren<Text>().Select(t => t.text), Does.Contain("속성 먼저"));
                order.OnMove(new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Left });
                Assert.That(actionsFirst, Is.True);
                MenuButton(menu, "오디오").onClick.Invoke(); CrtSlider slider = menu.GetComponentInChildren<CrtSlider>();
                Assert.That(slider, Is.Not.Null); Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(slider.gameObject));
                Assert.That(menu.GetComponentsInChildren<Text>().Any(t => t.text == "−" || t.text == "+"), Is.False);
                slider.OnMove(new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Left });
                Assert.That(AudioListener.volume, Is.EqualTo(0.4f).Within(0.001f)); Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(slider.gameObject));
                Assert.That(slider.fillRect.anchorMax.x, Is.EqualTo(0.4f).Within(0.001f));
                slider.OnMove(new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Right });
                Assert.That(AudioListener.volume, Is.EqualTo(0.5f).Within(0.001f)); Assert.That(PlayerPrefs.GetFloat(volumeKey), Is.EqualTo(0.5f).Within(0.001f));
                Assert.That(slider.Track, Is.Not.Null); Assert.That(slider.navigation.selectOnUp, Is.SameAs(MenuButton(menu, "오디오")));
                MenuButton(menu, "오디오").Select(); MenuButton(menu, "오디오").OnMove(new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Right });
                Assert.That(menu.GetComponentInChildren<CrtSlider>(), Is.Null); Assert.That(menu.GetComponentsInChildren<Text>().Any(t => t.text == "배치 취소"), Is.True);
            }
            finally
            {
                AudioListener.volume = oldVolume;
                if (hadPreference) PlayerPrefs.SetFloat(volumeKey, oldPreference); else PlayerPrefs.DeleteKey(volumeKey);
                PlayerPrefs.Save(); Object.DestroyImmediate(events); EventSystem.current = previous;
            }
        }
        [Test]
        public void BrowsingLoadAndReturningToTitleDoesNotReadSavesAgain()
        {
            int reads = 0;
            var menu = SystemMenu(new SystemMenuActions { ReadSaves = () =>
            { reads++; return new[] { new SystemSaveInfo { Id = "slot-1", Available = true, Occupied = true, Day = 1, GameTime = "09:00", Situation = "상담 중", SavedAt = "2026-11-20 10:00:00", Kind = "Auto" } }; } });
            menu.Show(true); Assert.That(reads, Is.EqualTo(1));
            for (int i = 0; i < 3; i++)
            { MenuButton(menu, "불러오기").onClick.Invoke(); MenuButton(menu, "돌아가기").onClick.Invoke(); }
            Assert.That(reads, Is.EqualTo(1));
            MenuButton(menu, "불러오기").onClick.Invoke(); menu.RefreshSaveList(); Assert.That(reads, Is.EqualTo(2));
        }
        [Test]
        public void SaveRowsHaveSeparateDateSituationAndTimestampCellsAndSupportDoubleClickAndSubmit()
        {
            string loaded = null;
            var menu = SystemMenu(new SystemMenuActions { Load = id => loaded = id, ReadSaves = () => new[] {
                new SystemSaveInfo { Id = "slot-1", Available = true, Occupied = true, Day = 1, GameTime = "09:00", Kind = "Auto", Situation = "상담 대기", SavedAt = "2026-11-20 10:00:00" },
                new SystemSaveInfo { Id = "slot-2", Available = true, Occupied = true, Day = 1, GameTime = "08:00", Kind = "수동 저장", Situation = "이전 상황", SavedAt = "2026-11-19 10:00:00" } } });
            menu.Show(true); MenuButton(menu, "불러오기").onClick.Invoke();
            SystemSaveRow[] rows = menu.GetComponentsInChildren<SystemSaveRow>(); SystemSaveRow row = rows[0];
            Assert.That(row.transform.Find("GameTime").GetComponentInChildren<Text>().text, Is.EqualTo("DAY 1\n09:00"));
            Assert.That(row.transform.Find("Situation").GetComponentInChildren<Text>().text, Is.EqualTo("상담 대기"));
            Assert.That(row.transform.Find("SavedAt").GetComponentInChildren<Text>().text, Is.EqualTo("2026-11-20 10:00:00"));
            Assert.That(row.transform.Find("SavedAt").GetComponent<RectTransform>().rect.height, Is.LessThan(row.transform.Find("Situation").GetComponent<RectTransform>().rect.height));
            row.OnPointerClick(new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left, clickCount = 1 }); Assert.That(loaded, Is.Null);
            row.OnPointerClick(new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left, clickCount = 2 }); Assert.That(loaded, Is.EqualTo("slot-1"));
            rows[1].OnSubmit(new BaseEventData(EventSystem.current)); Assert.That(loaded, Is.EqualTo("slot-2"));
        }
        [Test]
        public void MenuArrowNavigationIsScopedSkipsDisabledOptionsAndKeepsSaveRowsVisible()
        {
            EventSystem previous = EventSystem.current; var events = new GameObject("Menu navigation", typeof(EventSystem));
            try
            {
                EventSystem.current = events.GetComponent<EventSystem>();
                var slots = Enumerable.Range(1, 3).Select(i => new SystemSaveInfo { Id = SaveHistory.SlotId(i), Available = i != 2, Occupied = true, Day = 4 - i, Order = 4 - i, GameTime = "09:00" }).ToArray();
                var menu = SystemMenu(new SystemMenuActions { Load = _ => { }, ReadSaves = () => slots }); menu.Show(true);
                Button start = MenuButton(menu, "이어하기"); Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(start.gameObject));
                start.OnMove(new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Down });
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(MenuButton(menu, "불러오기").gameObject));
                MenuButton(menu, "불러오기").onClick.Invoke(); SystemSaveRow[] rows = menu.GetComponentsInChildren<SystemSaveRow>();
                Assert.That(rows[0].navigation.selectOnDown, Is.SameAs(rows[2]));
                rows[2].Select(); Assert.That(menu.GetComponentInChildren<ScrollRect>(), Is.Null);
                Assert.That(rows[2].navigation.mode, Is.EqualTo(Navigation.Mode.Explicit));
                EventSystem.current.SetSelectedGameObject(null);
                typeof(SystemMenuMonitorView).GetMethod("LateUpdate", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(menu, null);
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.Not.Null);
            }
            finally { Object.DestroyImmediate(events); EventSystem.current = previous; }
        }
        [Test]
        public void HistoryEnvelopesPreservePlayableSnapshotsThroughUnityJsonSerialization()
        {
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "codetective-unity-saves-" + Guid.NewGuid().ToString("N"));
            try
            {
                var history = new SaveHistory(directory, record => JsonUtility.ToJson(record), json => JsonUtility.FromJson<GameSaveRecord>(json));
                runtime.Store("record", Datum.Ref(DataKind.Document, "case_record", "사건 기록", "인용: \"단서\"\n두 번째 줄"));
                runtime.CollectEvidence(runtime.Data["record"].value, "현장 확보");
                int folder = runtime.CreateLibraryFolder("현장 자료");
                runtime.MoveLibraryVariable(runtime.Data["record"].id, folder);
                runtime.Execute("screen.fontSize(32)"); runtime.Execute("screen.textColor(amber)");
                string console = runtime.TerminalConsoleTranscript().Text;
                GameSaveSlot older = history.Save(SaveHistory.SlotId(1), JsonUtility.ToJson(runtime.Capture()), GameSaveKind.Manual, runtime.Day, runtime.Minute, "상담 중");
                runtime.Free("record"); history.Save(SaveHistory.SlotId(2), JsonUtility.ToJson(runtime.Capture()), GameSaveKind.Quick, runtime.Day, runtime.Minute, "정리 중");
                var restored = ClinicScenario.Create(); restored.Restore(JsonUtility.FromJson<KernelSnapshot>(history.Read(older.Id).snapshot));
                Assert.That(restored.LibraryFolders.Single().name, Is.EqualTo("현장 자료"));
                Assert.That(restored.LibraryVariables.Single().folderId, Is.EqualTo(folder));
                Assert.That(restored.Data["record"].value.id, Is.EqualTo("case_record")); Assert.That(restored.Evidence.Single().Description, Does.Contain("\"단서\"\n두 번째 줄"));
                Assert.That(history.Slots.Count(s => s.Available), Is.EqualTo(2)); Assert.That(history.Slots[1].Record.kind, Is.EqualTo(GameSaveKind.Quick));
                Assert.That(restored.TerminalConsoleTranscript().Text, Is.EqualTo(console));
                Assert.That(restored.ConsoleSettings.fontSize, Is.EqualTo(32)); Assert.That(restored.ConsoleSettings.textColor, Is.EqualTo("#FFB65A"));
            }
            finally { if (System.IO.Directory.Exists(directory)) System.IO.Directory.Delete(directory, true); }
        }
        [Test]
        public void ScheduleShowsAMergedAppointmentAndDateNavigationWithoutAdvancingTime()
        {
            runtime.RegisterClinicDay(new ClinicDayPlan { day = 1, appointments = new[] { new PatientAppointment { id = "visit", profileId = "client",
                patientName = "상담자", title = "예약 제목", startMinute = 540, endMinute = 660 } } });
            terminal.SetInteractionEnabled(true); host.ShowPage("schedule");
            ScheduleMonitorPage schedule = host.CurrentPage.GetComponent<ScheduleMonitorPage>();
            RectTransform table = Field<RectTransform>(schedule, "table");
            RectTransform visits = Field<RectTransform>(schedule, "appointmentCells");
            var appointment = (RectTransform)visits.Find("1:visit");
            RectTransform[] hours = table.GetComponentsInChildren<RectTransform>().Where(cell => cell.parent == table && cell.name == "Time").ToArray();
            RectTransform empty = Field<RectTransform>(schedule, "emptyCells");
            Assert.That(visits.childCount, Is.EqualTo(1));
            Assert.That(appointment.sizeDelta.y, Is.EqualTo(hours[0].sizeDelta.y - hours[1].anchoredPosition.y));
            Assert.That(appointment.GetComponentsInChildren<Text>().Select(label => label.text), Is.EquivalentTo(new[] { "상담자", "예약 제목" }));
            Assert.That(appointment.Find("Title").GetComponent<Text>().text, Is.EqualTo("예약 제목"));
            Assert.That(table.GetComponentsInChildren<Text>().Select(label => label.text), Does.Contain("이름").And.Contain("상담 제목"));
            Assert.That(empty.childCount, Is.EqualTo(hours.Length - 2));
            Assert.That(hours.Select(cell => cell.GetComponentInChildren<Text>().text), Is.EqualTo(Enumerable.Range(9, 9).Select(hour => $"{hour:00}:00")));
            RectTransform[] emptySlots = empty.GetComponentsInChildren<RectTransform>().Where(slot => slot.parent == empty).ToArray();
            Assert.That(emptySlots.Single(slot => slot.anchoredPosition.y == hours[2].anchoredPosition.y).GetComponentInChildren<Text>().text,
                Is.EqualTo("예약 가능"));
            Assert.That(emptySlots.Single(slot => slot.anchoredPosition.y == hours[3].anchoredPosition.y).GetComponentInChildren<Text>().text,
                Is.EqualTo("점심시간"));
            Assert.That(hours[1].GetComponent<Button>().interactable, Is.True);
            Assert.That(hours[3].GetComponent<Button>().interactable, Is.False);
            Button previous = Field<Button>(schedule, "previousDay"), next = Field<Button>(schedule, "nextDay");
            Text date = Field<Text>(schedule, "dateLabel");
            Assert.That(previous.GetComponentInChildren<Text>().text, Is.EqualTo("<"));
            Assert.That(next.GetComponentInChildren<Text>().text, Is.EqualTo(">"));
            Assert.That(previous.interactable, Is.False);
            Assert.That(date.text, Is.EqualTo("1994.01.01 (토)"));
            next.onClick.Invoke(); Assert.That(date.text, Is.EqualTo("1994.01.02 (일)"));
            date.GetComponentInParent<Button>().onClick.Invoke();
            RectTransform calendar = Field<RectTransform>(schedule, "calendar");
            Assert.That(calendar.gameObject.activeSelf, Is.True); Assert.That(table.gameObject.activeSelf, Is.False);
            Assert.That(Field<RectTransform>(schedule, "appointmentDetails").gameObject.activeSelf, Is.False);
            Button today = calendar.GetComponentsInChildren<Button>().Single(button => button.name == "1");
            Button selected = calendar.GetComponentsInChildren<Button>().Single(button => button.name == "2");
            Assert.That(today.GetComponentInChildren<Text>().text, Is.EqualTo("1"));
            Assert.That(selected.GetComponentInChildren<Text>().text, Is.EqualTo("2"));
            Assert.That(today.image.color.g, Is.GreaterThan(selected.image.color.g));
            Assert.That(today.GetComponent<Outline>(), Is.Null);
            Assert.That(selected.GetComponent<Outline>(), Is.Not.Null);
            Button previousMonth = Field<Button>(schedule, "previousMonth"), nextMonth = Field<Button>(schedule, "nextMonth");
            Assert.That(previousMonth.GetComponentInChildren<Text>().text, Is.EqualTo("<<"));
            Assert.That(nextMonth.GetComponentInChildren<Text>().text, Is.EqualTo(">>"));
            nextMonth.onClick.Invoke();
            calendar.GetComponentsInChildren<Button>().Single(button => button.name == "3").onClick.Invoke();
            Assert.That(date.text, Is.EqualTo("1994.02.03 (목)"));
            Assert.That(table.gameObject.activeSelf, Is.True); Assert.That(calendar.gameObject.activeSelf, Is.False);
            Assert.That(Field<Text>(schedule, "appointmentText").text, Is.EqualTo("예약이 없습니다."));
            Assert.That(runtime.Day, Is.EqualTo(1)); Assert.That(runtime.Minute, Is.EqualTo(540));
        }

        [Test]
        public void TimetableFitsOlderMinuteBasedAppointmentsToWholeCellsWithoutOverlap()
        {
            runtime.RegisterClinicDay(new ClinicDayPlan { appointments = new[] {
                new PatientAppointment { id = "first", startMinute = 540 },
                new PatientAppointment { id = "second", startMinute = 600, title = "상담 설명" },
                new PatientAppointment { id = "third", startMinute = 660 },
                new PatientAppointment { id = "fourth", startMinute = 780 }
            } });
            runtime.InitializeClinicDay();
            KernelSnapshot snapshot = runtime.Capture();
            AppointmentProgress[] oldVisits = snapshot.clinicDay.appointments;
            oldVisits[0].endMinute = 560;
            oldVisits[1].startMinute = 580; oldVisits[1].title = null;
            oldVisits[2].endMinute = 675;
            oldVisits[3].startMinute = 675; oldVisits[3].endMinute = 720;
            runtime.Restore(snapshot);
            terminal.SetInteractionEnabled(true); host.ShowPage("schedule");
            ScheduleMonitorPage schedule = host.CurrentPage.GetComponent<ScheduleMonitorPage>();
            RectTransform table = Field<RectTransform>(schedule, "table");
            RectTransform[] hours = table.GetComponentsInChildren<RectTransform>().Where(cell => cell.parent == table && cell.name == "Time").ToArray();
            RectTransform visits = Field<RectTransform>(schedule, "appointmentCells");
            var first = (RectTransform)visits.Find("1:first");
            var second = (RectTransform)visits.Find("1:second");
            var third = (RectTransform)visits.Find("1:third");
            var fourth = (RectTransform)visits.Find("1:fourth");
            Assert.That(new[] { first.anchoredPosition.y, second.anchoredPosition.y, third.anchoredPosition.y, fourth.anchoredPosition.y },
                Is.EqualTo(new[] { hours[0].anchoredPosition.y, hours[1].anchoredPosition.y, hours[2].anchoredPosition.y, hours[2].anchoredPosition.y }));
            Assert.That(visits.GetComponentsInChildren<RectTransform>().Where(cell => cell.parent == visits).Select(cell => cell.sizeDelta.y),
                Is.All.EqualTo(hours[0].sizeDelta.y));
            Assert.That(third.anchoredPosition.x + third.sizeDelta.x, Is.LessThan(fourth.anchoredPosition.x));
            Assert.That(second.Find("Title").GetComponent<Text>().text, Is.EqualTo("상담 설명"));
        }

        [Test]
        public void SelectingAReservationUpdatesTheRightHandDetailsAndLeavesTheTimetableVisible()
        {
            runtime.RegisterClinicDay(new ClinicDayPlan { appointments = new[] {
                new PatientAppointment { id = "morning", profileId = "client", title = "오전" },
                new PatientAppointment { id = "later", profileId = "client", title = "두 번째 상담", description = "예약할 때 전달한 자세한 이야기", startMinute = 600 } } });
            runtime.Tick(1);
            while (runtime.IsClinicTransitioning)
            {
                AppointmentProgress visit = runtime.CurrentAppointment;
                runtime.AdvanceVisitPresentation(visit.id, visit.phase);
            }
            runtime.AddConsultationNote("client", "오전에 남긴 기록");
            terminal.SetInteractionEnabled(true); host.ShowPage("schedule");
            ScheduleMonitorPage schedule = host.CurrentPage.GetComponent<ScheduleMonitorPage>();
            RectTransform visits = Field<RectTransform>(schedule, "appointmentCells");
            RectTransform table = Field<RectTransform>(schedule, "table");
            Button morning = visits.Find("1:morning").GetComponent<Button>();
            Button later = visits.Find("1:later").GetComponent<Button>();
            Text contents = Field<Text>(schedule, "appointmentText");
            RectTransform details = Field<RectTransform>(schedule, "appointmentDetails");
            Assert.That(details.anchoredPosition.x, Is.GreaterThan(table.anchoredPosition.x + table.sizeDelta.x));
            Assert.That(contents.text, Does.Contain("오전에 남긴 기록").And.Not.Contain("두 번째 상담"));
            Assert.That(later.GetComponentsInChildren<Text>().Select(label => label.text), Does.Not.Contain("예약할 때 전달한 자세한 이야기"));
            Color selectedColor = morning.image.color;
            contents.rectTransform.anchoredPosition = new Vector2(0, 48);
            later.onClick.Invoke();
            Assert.That(contents.text, Does.Contain("예약할 때 전달한 자세한 이야기").And.Not.Contain("오전에 남긴 기록"));
            Assert.That(contents.rectTransform.anchoredPosition, Is.EqualTo(Vector2.zero));
            Assert.That(later.image.color, Is.EqualTo(selectedColor));
            Assert.That(morning.image.color, Is.Not.EqualTo(selectedColor));
            Field<Button[]>(schedule, "timeCells")[0].onClick.Invoke();
            Assert.That(contents.text, Does.Contain("오전에 남긴 기록").And.Not.Contain("두 번째 상담"));
            Assert.That(table.gameObject.activeSelf, Is.True);
            Assert.That(details.gameObject.activeSelf, Is.True);
            Assert.That(Field<Text>(schedule, "dateLabel").text, Does.Contain("1994.01.01"));
        }

        [Test]
        public void MapSoundKeepsTheHeardPositionOnHoldAndReturnsToLiveWithoutOpeningATape()
        {
            WithEventSystem(events =>
            {
                runtime.CreateInstance("Place", "dock", "부두");
                runtime.CreateInstance("Person", "worker", "직원");
                runtime.RegisterFieldRoom("dock", "a", new FieldLayout { entryMeters = 60, sounds = new[]
                {
                    new FieldSoundCue { sourceId = "worker", segment = new RecordingSegment
                        { kind = RecordingPart.Sound, text = "속삭임", seconds = 60 } }
                } });
                runtime.RegisterFieldObject("worker", new FieldPlacement { placeId = "dock", x = 20, y = 30 });
                runtime.CreateInstance("Place", "gate", "정문");
                runtime.RegisterFieldRoom("gate", "a", new FieldLayout { entryMeters = 60, column = 1, sounds = new[]
                {
                    new FieldSoundCue { x = 46, y = 66, segment = new RecordingSegment
                        { kind = RecordingPart.Sound, text = "빗소리", seconds = 30 } }
                } });
                runtime.MoveThread("thread01", "dock");
                runtime.MoveThread("thread02", "gate");
                runtime.Tick(21);
                terminal.SetInteractionEnabled(true);
                host.ShowPage("map");
                var page = host.CurrentPage.GetComponent<FieldMapMonitorPage>();
                var wave = Field<RecordingWaveform>(page, "wave");
                var display = Field<FieldMapDisplay>(page, "display");
                FieldSoundOrigin Trace() => Field<FieldSoundOrigin>(display, "trace");
                Button Control(string name) => Field<Button>(page, name);
                var rect = wave.rectTransform.rect;
                var pointer = new PointerEventData(events) { button = PointerEventData.InputButton.Left,
                    position = RectTransformUtility.WorldToScreenPoint(null, wave.rectTransform.TransformPoint(
                        new Vector2(rect.xMin + rect.width * 0.9f, rect.center.y))) };
                wave.OnPointerMove(pointer);
                Assert.That(Field<Text>(page, "hint").text, Does.Contain("속삭임"));
                Assert.That(Trace().X, Is.EqualTo(20));
                wave.OnPointerClick(pointer);
                wave.OnPointerExit(pointer);
                Assert.That(Trace().Y, Is.EqualTo(30));
                runtime.SetFieldPosition("worker", "dock", 77, 81);
                runtime.Tick(25);
                Invoke(page, "Refresh");
                Assert.That(Field<Text>(page, "range").text, Does.EndWith("09:21:00"));
                Assert.That(Trace().X, Is.EqualTo(20));
                for (int i = 0; i < 3; i++) Control("older").onClick.Invoke();
                Assert.That(Control("older").interactable, Is.False);
                Assert.That(Field<Text>(page, "range").text, Does.EndWith("09:06:00"));
                Assert.That(Trace(), Is.Null);
                Control("nextChannel").onClick.Invoke();
                Assert.That(Field<Text>(page, "range").text, Does.EndWith("09:06:00"));
                wave.OnPointerMove(pointer);
                Assert.That(Field<Text>(page, "hint").text, Does.Contain("빗소리"));
                Assert.That(Trace().RoomId, Is.EqualTo("gate"));
                wave.OnPointerExit(pointer);
                Control("priorChannel").onClick.Invoke();
                Control("pause").onClick.Invoke();
                Assert.That(Field<Text>(page, "range").text, Does.EndWith("09:46:00"));
                Assert.That(Control("newer").interactable, Is.False);
                wave.OnPointerMove(pointer);
                Assert.That(Trace().X, Is.EqualTo(77));
                wave.OnPointerExit(pointer);
                Assert.That(Trace(), Is.Null);
                Assert.That(runtime.ActiveRecording, Is.Null);
            });
        }

        [Test]
        public void MapKeepsRoomNamesAtLowZoomAndInsertsTheDotIntoTheCurrentDraft()
        {
            WithEventSystem(events =>
            {
                runtime.CreateInstance("Place", "dock", "부두");
                runtime.RegisterFieldRoom("dock", "a", new FieldLayout { entryMeters = 60 });
                runtime.CreateInstance("Person", "worker", "직원");
                runtime.RegisterFieldObject("worker", new FieldPlacement { placeId = "dock", x = 50, y = 50 });
                terminal.SetInteractionEnabled(true);
                host.ShowPage("kernel");
                input.SetTextWithoutNotify("목격자 =");
                host.ShowPage("map");
                var page = host.CurrentPage.GetComponent<FieldMapMonitorPage>();
                var chart = page.GetComponentInChildren<FieldMapDisplay>();
                Assert.That(chart.GetComponent<CanvasRenderer>(), Is.Not.Null);
                Text[] Visible() => chart.GetComponentsInChildren<Text>().Where(t => t.enabled).ToArray();
                Assert.That(Visible().Any(t => t.text == "직원"), Is.False);
                PointerEventData Center() => new PointerEventData(events) { button = PointerEventData.InputButton.Left,
                    position = RectTransformUtility.WorldToScreenPoint(null, chart.rectTransform.TransformPoint(chart.rectTransform.rect.center)) };
                page.GetComponentsInChildren<Button>().First(b => b.name == "이동").onClick.Invoke();
                chart.OnPointerClick(Center());
                Assert.That(runtime.Agent("thread01").Travelling, Is.True);
                Assert.That(host.CurrentPage.Id, Is.EqualTo("map"));
                runtime.Tick(1);
                Invoke(page, "Refresh");
                var name = Visible().Single(t => t.text == "직원");
                var room = Visible().Single(t => t.text == "부두");
                Assert.That(name.rectTransform.anchoredPosition.y, Is.LessThan(chart.rectTransform.rect.center.y));
                Assert.That(room.color.a, Is.LessThan(name.color.a));
                var wheel = Center();
                wheel.scrollDelta = Vector2.down;
                chart.OnScroll(wheel);
                Assert.That(Visible().Any(t => t.text == "직원"), Is.False);
                Assert.That(Visible().Any(t => t.text == "부두"), Is.True);
                chart.OnPointerMove(Center());
                Invoke(page, "Describe");
                Assert.That(Field<Text>(page, "detail").text, Does.Contain("직원").And.Contain("LIVE"));
                chart.OnPointerClick(Center());
                Assert.That(host.CurrentPage.Id, Is.EqualTo("kernel"));
                Assert.That(input.text, Is.EqualTo("목격자 = 직원"));
                Assert.That(input.EncodeReferences(input.text), Does.Contain(CommandObjectReference.Write("worker")));
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LibraryImportsProgramAndFilesAndReadsTheResultWithoutUsingAThread(bool paired)
        {
            WithEventSystem(events =>
            {
                runtime.Language = CommandLocale.Korean;
                var tool = runtime.CreateInstance("Program", "reader", "복원기");
                runtime.CreateInstance("DigitalFile", "queue", "출력 사본");
                runtime.CreateInstance("Document", "output", "대조표", false);
                runtime.RegisterLibraryFile("reader", 320, 384);
                runtime.RegisterLibraryFile("queue", 640);
                if (paired)
                {
                    runtime.CreateInstance("DigitalFile", "original", "보관 원본");
                    runtime.RegisterLibraryFile("original", 96);
                }
                var ids = paired ? new[] { "queue", "original" } : new[] { "queue" };
                tool.AddCaseFunction(new OperationDefinition { Code = "run", Overrides = true,
                    CaseArgumentsOnly = true, CaseNodeId = "demo.reader", ReturnKind = DataKind.Any,
                    Parameters = ids.Select(id => new OperationInput { Name = id, SchemaId = "DigitalFile" }).ToArray(),
                    Responses = new[] { new ActionResponseDefinition { argumentIds = ids, variantId = "restore",
                        workMinutes = 2, workRamKB = paired ? 576 : 0, discoveries = new[] { "output" }, result = Datum.Text("047  [[output|대조표]]") } }
                }, paired ? "run(Any:DigitalFile,Any:DigitalFile)" : "run(Any:DigitalFile)");
                terminal.SetInteractionEnabled(true);
                host.ShowPage("library");
                var page = host.CurrentPage.GetComponent<LibraryMonitorPage>();
                var name = Field<MonitorNoteInput>(page, "nameInput");
                var choices = Field<RectTransform>(page, "destinations");
                void Click(string control) => Field<Button>(page, control).onClick.Invoke();
                void Import(string title, string alias)
                {
                    Click("import");
                    choices.GetComponentsInChildren<Button>().Single(b => b.GetComponentInChildren<Text>().text.Contains(title)).onClick.Invoke();
                    name.text = alias;
                    Click("confirm");
                }
                Click("driveB");
                choices.GetComponentsInChildren<Button>().Single().onClick.Invoke();
                Assert.That(runtime.MountedDisk(true).Code, Is.EqualTo("B01"));
                Import("출력 사본", "인쇄");
                if (paired) Import("보관 원본", "보관");
                Import("복원기", "복구");
                int storedKB = paired ? 736 : 640;
                Assert.That(Field<Text>(page, "programLabel").text, Does.Contain("320 / 1440"));
                Assert.That(Field<Button>(page, "inspect").GetComponentInChildren<Text>().text, Is.EqualTo("프로그램 실행"));
                Click("inspect");
                name.text = "보고";
                var run = choices.GetComponentsInChildren<Button>().Single();
                if (paired) Assert.That(run.GetComponentInChildren<Text>().text, Does.Contain("인쇄").And.Contain("보관"));
                Assert.That(run.GetComponentInChildren<Text>().text, Does.Contain(paired ? "명령 입력 일시 중지" : "명령 입력 가능"));
                run.onClick.Invoke();
                Assert.That(runtime.ConsoleOccupied, Is.EqualTo(paired));
                Assert.That(runtime.Threads.All(t => t.State == AgentState.Ready), Is.True);
                Assert.That(runtime.DiskUsedKB, Is.EqualTo(storedKB));
                Assert.That(runtime.ProgramUsedKB, Is.EqualTo(704));
                Assert.That(Field<RectTransform>(page, "scratchBar").sizeDelta.x, Is.GreaterThan(0));
                runtime.Tick(1);
                Invoke(page, "Refresh");
                Assert.That(Field<Text>(page, "processLabel").text, Does.Contain("50%").And.Contain(paired ? "896 / 1024" : "576 / 1024"));
                host.ShowPage("clinic");
                var kernelTitle = Field<Dictionary<string, Button>>(host, "tabs")["kernel"].GetComponentInChildren<Text>();
                Assert.That(kernelTitle.text, Is.EqualTo("커널 50%"));
                host.ShowPage("kernel");
                Assert.That(input.interactable, Is.EqualTo(!paired));
                if (paired) Assert.That(((Text)input.placeholder).text, Does.Contain("남은 시간"));
                host.ShowPage("library");
                Assert.That(runtime.IsDiscovered("output"), Is.False);
                runtime.Tick(1.1);
                Invoke(page, "Refresh");
                Invoke(host, "RefreshHeader");
                Assert.That(kernelTitle.text, Is.EqualTo("커널"));
                Assert.That(runtime.Data["보고"].value.id, Is.EqualTo("output"));
                Assert.That(runtime.DiskUsedKB, Is.EqualTo(storedKB));
                Click("process");
                Assert.That(choices.GetComponentInChildren<Text>().text, Does.Contain("047").And.Contain("대조표"));
                Click("cancel");
                Assert.That(host.CurrentPage.Id, Is.EqualTo("library"));
            });
        }

        [Test]
        public void LibraryBrowsesAliasesEditsOneAndCancelsDeletionOnPageChange()
        {
            WithEventSystem(events =>
            {
                runtime.CollectEvidence(Datum.Ref(DataKind.Document, "case_record", "사건 기록", "조사 기록 내용"));
                runtime.ReferenceEvidence("case_record", "첫번째");
                runtime.ReferenceEvidence("case_record", "두번째");
                runtime.Store("가설", Datum.Text("<의문>"));
                int second = runtime.Data["두번째"].id;
                terminal.SetInteractionEnabled(true);
                host.ShowPage("kernel");
                input.SetTextWithoutNotify("사본 =");
                host.ShowPage("library");
                var page = host.CurrentPage.GetComponent<LibraryMonitorPage>();
                Button Control(string name) => Field<Button>(page, name);
                void Click(string field) => Control(field).onClick.Invoke();
                var rows = Field<Dictionary<int, Button>>(page, "variables");
                Assert.That(rows.Count, Is.EqualTo(3));
                rows[second].onClick.Invoke();
                Assert.That(Field<Text>(page, "detail").text, Does.Contain("조사 기록 내용").And.Contain("첫번째"));
                var name = Field<MonitorNoteInput>(page, "nameInput");
                Click("rename"); name.text = "첫번째"; Click("confirm");
                Assert.That(Field<Text>(page, "error").text, Is.Not.Empty);
                name.text = "보관본"; Click("confirm");
                Assert.That(runtime.Data["보관본"].id, Is.EqualTo(second));
                Click("remove"); Click("cancel");
                Assert.That(runtime.Data.ContainsKey("보관본"), Is.True);
                Click("remove"); host.ShowPage("mail"); Click("confirm");
                Assert.That(runtime.Data.ContainsKey("보관본"), Is.True);
                host.GoBack(); Click("insert");
                Assert.That(host.CurrentPage.Id, Is.EqualTo("kernel"));
                Assert.That(input.text, Is.EqualTo("사본 = 보관본"));
                Assert.That(input.EncodeReferences(input.text), Is.EqualTo(input.text));
                host.GoBack(); Click("remove"); Click("confirm");
                Assert.That(runtime.Evidence.Single().References, Is.EqualTo(new[] { "첫번째" }));
                Field<MonitorNoteInput>(page, "search").text = "가설";
                Assert.That(rows.Count, Is.EqualTo(1));
                Assert.That(Field<Text>(page, "detail").text, Does.Contain("‹의문›"));
                var query = Field<MonitorNoteInput>(page, "search");
                var clear = Field<Button>(page, "clearSearch");
                query.text = "없는 자료";
                Assert.That(rows, Is.Empty);
                Assert.That(Field<Text>(page, "detail").text, Does.Contain("검색 결과가 없습니다."));
                Assert.That(clear.gameObject.activeInHierarchy, Is.True);
                var queryRect = (RectTransform)query.transform;
                Assert.That(queryRect.anchoredPosition.x + queryRect.rect.width, Is.LessThan(clear.image.rectTransform.anchoredPosition.x));
                clear.onClick.Invoke();
                Assert.That(query.text, Is.Empty);
                Assert.That(clear.gameObject.activeSelf, Is.False);
                Assert.That(rows, Is.Not.Empty);
                query.text = "가설";
                terminal.AttachRuntime(ClinicScenario.Create());
                Assert.That(rows, Is.Empty);
                Assert.That(Field<MonitorNoteInput>(page, "search").text, Is.Empty);
                Assert.That(Field<Text>(page, "detail").text, Does.Not.Contain("의문"));
            });
        }

        [Test]
        public void LibraryCanFileByPickingAndDraggingAndLosesRestrictedDetailsOnRefresh()
        {
            WithEventSystem(events =>
            {
                runtime.CollectEvidence(Datum.Ref(DataKind.Document, "record1", "기록", "확인한 내용"));
                runtime.ReferenceEvidence("record1", "사본");
                int id = runtime.Data["사본"].id;
                terminal.SetInteractionEnabled(true); host.ShowPage("library");
                var page = host.CurrentPage.GetComponent<LibraryMonitorPage>();
                void Click(string field) => Field<Button>(page, field).onClick.Invoke();
                page.GetComponentsInChildren<Button>().Single(b => b.name == "+ 새 폴더").onClick.Invoke();
                Field<MonitorNoteInput>(page, "nameInput").text = "서류"; Click("confirm");
                int folder = runtime.LibraryFolders.Single().id;
                Click("move");
                Field<RectTransform>(page, "destinations").GetComponentsInChildren<Button>()
                    .Single(b => b.GetComponentInChildren<Text>().text == "서류").onClick.Invoke();
                Assert.That(runtime.Data["사본"].folderId, Is.EqualTo(folder));
                var folders = Field<Dictionary<int, Button>>(page, "folders");
                var rows = Field<Dictionary<int, Button>>(page, "variables");
                GameObject row = rows[id].gameObject;
                var drag = new PointerEventData(events) { button = PointerEventData.InputButton.Left, position = Vector2.left * 60,
                    pointerCurrentRaycast = new RaycastResult { gameObject = folders[0].gameObject } };
                ExecuteEvents.Execute(row, drag, ExecuteEvents.initializePotentialDrag);
                ExecuteEvents.Execute(row, drag, ExecuteEvents.beginDragHandler);
                ExecuteEvents.Execute(row, drag, ExecuteEvents.dragHandler);
                ExecuteEvents.Execute(row, drag, ExecuteEvents.endDragHandler);
                Assert.That(runtime.Data["사본"].folderId, Is.Zero);
                folders[folder].onClick.Invoke();
                Assert.That(rows, Is.Empty);
                folders[0].onClick.Invoke();
                Assert.That(Field<Text>(page, "detail").text, Does.Contain("확인한 내용"));
                runtime.Entity("record1").SetEntityAccess(PlayerAccess.Internal);
                Invoke(page, "Refresh");
                Assert.That(rows, Is.Empty);
                Assert.That(Field<Text>(page, "detail").text, Does.Not.Contain("확인한 내용"));
                Assert.That(Field<Button>(page, "remove").interactable, Is.False);
            });
        }

        [Test]
        public void ToolChoiceUsesTheExistingInputAndRestoresLinkedDraftOnCancelAndSend()
        {
            WithEventSystem(events =>
            {
                runtime.Language = CommandLocale.Korean;
                var device = runtime.CreateInstance("Item", "testMachine", "기록계");
                var driver = runtime.CreateInstance("Tool", "testDriver", "드라이버");
                runtime.Store("공구", runtime.Reference(driver));
                runtime.RegisterInspection(device.Id, new EvidenceLayout { faces = new[] {
                    new InspectionFace { parts = new[] { new InspectionPart { id = "screw", label = "나사",
                        x = 300, y = 180, w = 120, h = 90 } } },
                    new InspectionFace { after = "opened", blank = true, parts = new[] {
                        new InspectionPart { id = "strip", x = 300, y = 180, w = 120, h = 90, note = "종이" } } }
                } });
                var response = new ActionResponseDefinition { argumentIds = new[] { driver.Id }, variantId = "open",
                    result = Datum.Text("덮개가 열렸습니다."),
                    onReport = new StoryEffects { triggers = new[] { new TriggerValue { id = "opened", value = true } } } };
                runtime.BindInspectionTool(device.Id, "screw", response);
                device.AddCaseFunction(new OperationDefinition { Code = "disassemble", CaseNodeId = "open",
                    Overrides = true, CaseArgumentsOnly = true, DispatchToThread = true, Minutes = 1,
                    Parameters = new[] { new OperationInput { Name = "tool", SchemaId = "Tool" } },
                    ReturnKind = DataKind.Any, Responses = new[] { response } }, "disassemble(Any:Tool)");
                terminal.SetInteractionEnabled(true);
                host.ShowPage("kernel");
                input.SetTextWithoutNotify("보관 =");
                Assert.That(input.InsertObjectReference("hq", "지휘소"), Is.True);
                string saved = input.EncodeReferences(input.text);
                Assert.That(runtime.Execute("testMachine.조사하기()").Success, Is.True);
                Invoke(terminal, "LateUpdate");
                var panel = host.CurrentPage.transform.Find("EvidenceInspection");
                var diagram = panel.GetComponentInChildren<EvidenceDiagram>();
                void ClickCenter() => diagram.OnPointerClick(new PointerEventData(events) {
                    button = PointerEventData.InputButton.Left,
                    position = RectTransformUtility.WorldToScreenPoint(null, diagram.rectTransform.TransformPoint(diagram.rectTransform.rect.center)) });
                ClickCenter();
                Assert.That(input.interactable, Is.True);
                Assert.That(Field<Button>(terminal, "commandAction").interactable, Is.False);
                Assert.That(input.text, Does.Contain("나사").And.EndWith(".분해하기("));
                Assert.That(input.EncodeReferences(input.text), Is.EqualTo(CommandObjectReference.Write(device.Id) + ".분해하기("));
                Assert.That(Field<GameObject>(terminal, "completionPanel").activeSelf, Is.True);
                Assert.That(Field<Text[]>(terminal, "completionLabels")[0].text, Does.Contain("공구"));
                Assert.That(diagram.rectTransform.localScale.x, Is.LessThan(1));
                panel.Find("InsertOriginal").GetComponent<Button>().onClick.Invoke();
                Assert.That(input.EncodeReferences(input.text), Is.EqualTo(saved));
                Assert.That(input.interactable, Is.False);
                Assert.That(runtime.GetTrigger("opened"), Is.False);
                ClickCenter();
                Field<Button[]>(terminal, "completionButtons")[0].onClick.Invoke();
                typeof(CompletingInputField).GetMethod("ApplyPendingCompletion", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(input, null);
                Assert.That(input.text, Does.EndWith("분해하기(공구)"));
                var send = Field<Button>(terminal, "commandAction");
                Assert.That(send.interactable, Is.True);
                send.onClick.Invoke();
                Assert.That(input.EncodeReferences(input.text), Is.EqualTo(saved));
                Assert.That(input.interactable, Is.False);
                Assert.That(diagram.rectTransform.localScale, Is.EqualTo(Vector3.one));
                Assert.That(runtime.ActiveInspection.State, Is.Empty);
                runtime.Tick(1.1);
                Invoke(terminal, "LateUpdate");
                Assert.That(runtime.ActiveInspection.State, Is.EqualTo("opened"));
                ClickCenter();
                Assert.That(runtime.ActiveInspection.Feedback, Is.EqualTo("종이"));
                Assert.That(terminal.TryCloseInspection(), Is.True);
                Assert.That(input.EncodeReferences(input.text), Is.EqualTo(saved));
            });
        }

        [Test]
        public void LibraryTurnsTheDocumentOverAndInsertsTheSelectedPartIntoTheDraft()
        {
            WithEventSystem(events =>
            {
                var original = runtime.CreateInstance("Document", "testLedger", "대장");
                runtime.CreateInstance("Item", "testBit", "교체심");
                runtime.RegisterInspection(original.Id, new EvidenceLayout { faces = new[] { new InspectionFace
                {
                    side = EvidenceSide.Back, parts = new[] { new InspectionPart { id = "pocket", x = 300, y = 180,
                        w = 120, h = 90, referenceId = "testBit", label = "주머니", note = "안쪽에 심이 있다." } }
                } } });
                runtime.Store("사본", runtime.Reference(original));
                terminal.SetInteractionEnabled(true);
                host.ShowPage("kernel");
                input.SetTextWithoutNotify("부품 =");
                host.ShowPage("library");
                var page = host.CurrentPage.GetComponent<LibraryMonitorPage>();
                var inspect = Field<Button>(page, "inspect");
                Assert.That(inspect.GetComponentInChildren<Text>().text, Is.EqualTo("조사하기"));
                inspect.onClick.Invoke();
                Invoke(terminal, "LateUpdate");
                Assert.That(host.CurrentPage.Id, Is.EqualTo("kernel"));
                Assert.That(input.interactable, Is.False);
                var panel = host.CurrentPage.transform.Find("EvidenceInspection");
                var diagram = panel.GetComponentInChildren<EvidenceDiagram>();
                Assert.That(diagram.GetComponent<CanvasRenderer>(), Is.Not.Null);
                Assert.That(panel.Find("FaceRight").gameObject.activeSelf, Is.False);
                var insert = panel.Find("InsertPart").GetComponent<Button>();
                Assert.That(insert.gameObject.activeSelf, Is.False);
                panel.Find("FaceBack").GetComponent<Button>().onClick.Invoke();
                var center = new PointerEventData(events) { button = PointerEventData.InputButton.Left,
                    position = RectTransformUtility.WorldToScreenPoint(null,
                        diagram.rectTransform.TransformPoint(diagram.rectTransform.rect.center)) };
                center.scrollDelta = Vector2.down;
                diagram.OnScroll(center);
                Assert.That(runtime.ActiveInspection.Side, Is.EqualTo(EvidenceSide.Front));
                var swipe = new PointerEventData(events) { button = PointerEventData.InputButton.Left,
                    pressPosition = center.position, position = center.position + Vector2.left * 100 };
                diagram.OnBeginDrag(swipe);
                diagram.OnDrag(swipe);
                diagram.OnEndDrag(swipe);
                Assert.That(runtime.ActiveInspection.Side, Is.EqualTo(EvidenceSide.Back));
                Assert.That(runtime.ActiveInspection.Selected, Is.Empty);
                diagram.OnPointerMove(center);
                diagram.OnPointerClick(center);
                Assert.That(runtime.ActiveInspection.Feedback, Is.EqualTo("안쪽에 심이 있다."));
                Assert.That(insert.gameObject.activeSelf, Is.True);
                insert.onClick.Invoke();
                Assert.That(runtime.ActiveInspection, Is.Null);
                Assert.That(input.interactable, Is.True);
                Assert.That(input.text, Is.EqualTo("부품 = 교체심"));
                Assert.That(input.EncodeReferences(input.text), Does.Contain(CommandObjectReference.Write("testBit")));
                host.GoBack();
                inspect.onClick.Invoke();
                Invoke(terminal, "LateUpdate");
                Assert.That(terminal.TryCloseInspection(), Is.True);
                Assert.That(panel.gameObject.activeSelf, Is.False);
                Assert.That(input.text, Is.EqualTo("부품 = 교체심"));
                Assert.That(runtime.Execute("사본.조사하기()").Success, Is.True);
                Invoke(terminal, "LateUpdate");
                host.ShowPage("library");
                Assert.That(runtime.ActiveInspection, Is.Null);
            });
        }

        [Test]
        public void LibraryOpensBothMediaViewersUsingTheSelectedVariableAndPreservesTheDraft()
        {
            var photo = new Entity("shot", "행사장", runtime.Schemas.Require("Photo"));
            photo.SetValue("image", Datum.Text("CasePhotos/FairNoon"));
            runtime.Register(photo);
            runtime.Register(new Entity("tape", "시험 녹취", runtime.Schemas.Require("Recording")));
            runtime.RegisterRecording("tape", new[] { new RecordingSegment { text = "여보세요?", voiceTag = "line" } });
            runtime.Store("사진본", runtime.Reference(photo));
            runtime.Store("녹취본", runtime.Reference(runtime.Entity("tape")));
            terminal.SetInteractionEnabled(true); host.ShowPage("kernel"); input.SetTextWithoutNotify("확인 = ");
            host.ShowPage("library");
            var page = host.CurrentPage.GetComponent<LibraryMonitorPage>();
            Button inspect = Field<Button>(page, "inspect");
            Assert.That(inspect.gameObject.activeSelf, Is.True);
            inspect.onClick.Invoke();
            Assert.That(host.CurrentPage.Id, Is.EqualTo("kernel"));
            Assert.That(runtime.ActivePhoto?.Id, Is.EqualTo("shot"));
            host.GoBack();
            Assert.That(runtime.ActivePhoto, Is.Null);
            Field<Dictionary<int, Button>>(page, "variables")[runtime.Data["녹취본"].id].onClick.Invoke();
            Assert.That(inspect.GetComponentInChildren<Text>().text, Is.EqualTo("녹취 확인"));
            inspect.onClick.Invoke();
            Assert.That(runtime.ActiveRecording?.Id, Is.EqualTo("tape"));
            Assert.That(input.text, Is.EqualTo("확인 = "));
        }

        [Test]
        public void KernelEvidenceBrowserKeepsTheCommandDraftAndReconnectsFreedReferences()
        {
            terminal.SetInteractionEnabled(true); runtime.Store("record", Datum.Ref(DataKind.Document, "case_record", "사건 기록", "조사에서 얻은 상세 기록")); runtime.Free("record");
            runtime.CollectEvidence(runtime.Reference(runtime.Entity("case_record")), "현장 확보");
            host.ShowPage("kernel"); input.SetTextWithoutNotify("save 작성중");
            host.ShowPage("evidence");
            Assert.That(host.CurrentPage.Id, Is.EqualTo("evidence")); Assert.That(host.CurrentMenuId, Is.EqualTo("kernel"));
            Assert.That(host.CurrentPage.ShowInNavigation, Is.False); Assert.That(terminal.PageVisible, Is.False);
            EvidenceMonitorPage page = host.CurrentPage.GetComponent<EvidenceMonitorPage>(); page.SelectEvidence("case_record");
            Assert.That(Field<Text>(page, "detail").text, Does.Contain("사건 기록").And.Contain("조사에서 얻은 상세 기록"));
            Field<MonitorNoteInput>(page, "referenceName").text = "caseFile"; Invoke(page, "BindSelected");
            Assert.That(runtime.Data["caseFile"].value.id, Is.EqualTo("case_record"));
            Assert.That(runtime.Evidence.Count, Is.EqualTo(1)); host.ShowPage("kernel");
            Assert.That(input.text, Is.EqualTo("save 작성중")); Assert.That(input.isFocused, Is.False);
        }
        [Test]
        public void EvidenceFiltersSearchAndAccessChangesRemoveStaleDetails()
        {
            Entity key = runtime.CreateInstance("Item", "security_key", "보안 열쇠", false);
            key.SetValue("description", Datum.Text("문을 여는 도구")); runtime.CollectEvidence(runtime.Reference(key), "현장 확보");
            runtime.CollectEvidence(Datum.Ref(DataKind.Document, "security_record", "문서", "security 연구 기록"), "현장 확보");
            terminal.SetInteractionEnabled(true); host.ShowPage("evidence"); EvidenceMonitorPage page = host.CurrentPage.GetComponent<EvidenceMonitorPage>();
            Invoke(page, "ChangeFilter", 1);
            Assert.That(Field<RectTransform>(page, "rows").GetComponentsInChildren<Button>().Length, Is.EqualTo(1));
            Assert.That(Field<Text>(page, "detail").text, Does.Contain("보안 열쇠"));
            Invoke(page, "ChangeFilter", 0); Field<MonitorNoteInput>(page, "search").text = "security";
            Assert.That(Field<RectTransform>(page, "rows").GetComponentsInChildren<Button>().Length, Is.EqualTo(1));
            Assert.That(Field<Text>(page, "detail").text, Does.Contain("security 연구 기록"));
            runtime.Entity("security_record").SetEntityAccess(PlayerAccess.Internal); Invoke(page, "Refresh");
            Assert.That(Field<RectTransform>(page, "rows").GetComponentsInChildren<Button>(), Is.Empty);
            Assert.That(Field<Text>(page, "detail").text, Does.Not.Contain("security 연구 기록"));
            Assert.That(Field<Button>(page, "bind").interactable, Is.False);
            runtime.Entity("security_record").SetEntityAccess(PlayerAccess.Public); Invoke(page, "Refresh");
            Assert.That(Field<Text>(page, "detail").text, Does.Contain("security 연구 기록"));
        }
        [Test]
        public void HiddenOrInactiveEvidencePagesCannotCreateReferences()
        {
            runtime.CollectEvidence(Datum.Ref(DataKind.Document, "case_record", "사건 기록", "설명")); host.ShowPage("evidence");
            EvidenceMonitorPage page = host.CurrentPage.GetComponent<EvidenceMonitorPage>();
            Field<MonitorNoteInput>(page, "referenceName").text = "fromUi"; Invoke(page, "BindSelected"); Assert.That(runtime.Data, Is.Empty);
            terminal.SetInteractionEnabled(true); host.ShowPage("kernel"); Invoke(page, "BindSelected"); Assert.That(runtime.Data, Is.Empty);
            host.ShowPage("evidence"); Invoke(page, "BindSelected"); Assert.That(runtime.Data["fromUi"].value.id, Is.EqualTo("case_record"));
        }
        [Test]
        public void ClientAndKernelUseTheSamePortraitAndSixFieldForm()
        {
            host.ShowPage("clinic"); ClinicMonitorPage clinic = host.CurrentPage.GetComponent<ClinicMonitorPage>();
            ProfileFormView form = host.CurrentPage.GetComponentInChildren<ProfileFormView>();
            RectTransform portrait = (RectTransform)form.transform.Find("Portrait35x45");
            Assert.That(portrait.rect.width / portrait.rect.height, Is.EqualTo(3.5f / 4.5f).Within(0.001f));
            string[] labels = { "이름: ", "성별: ", "나이: ", "생일: ", "직업: ", "가족관계: " };
            foreach (string label in labels)
            {
                Text field = form.GetComponentsInChildren<Text>(true).Single(t => t.text.StartsWith(label, StringComparison.Ordinal));
                Assert.That(field.rectTransform.anchoredPosition.x, Is.GreaterThan(portrait.rect.width));
            }
            host.SelectedProfileId = "kernel"; Invoke(clinic, "Refresh");
            Assert.That(host.CurrentPage.GetComponentInChildren<ProfileFormView>(), Is.SameAs(form));
            string[] values = form.GetComponentsInChildren<Text>(true).Select(t => t.text).ToArray();
            Assert.That(values, Does.Contain("이름: [데이터 말소됨]")); Assert.That(values, Does.Contain("나이: [데이터 말소됨]"));
            Assert.That(values, Does.Contain("직업: 심리상담가"));
        }
        [Test]
        public void ClinicPersonRowsSwitchProfilesAndKeepEachPersonsDraft()
        {
            terminal.SetInteractionEnabled(true);
            runtime.CreateInstance("Person", "unseen", "미확인 인물", false);
            host.ShowPage("clinic");
            ClinicMonitorPage clinic = host.CurrentPage.GetComponent<ClinicMonitorPage>();
            var choices = Field<Dictionary<string, Button>>(clinic, "profileChoices");
            Assert.That(choices.Keys, Is.EquivalentTo(runtime.VisibleProfileIds));
            Assert.That(choices.ContainsKey("unseen"), Is.False);
            choices["kernel"].onClick.Invoke();
            Assert.That(host.SelectedProfileId, Is.EqualTo("kernel"));
            Assert.That(choices["client"].image.color, Is.Not.EqualTo(choices["kernel"].image.color));
            Assert.That(Field<Text>(clinic, "status").text, Does.Contain("Kernel"));

            host.ShowPage("clinic-records");
            ClinicMonitorPage editor = host.CurrentPage.GetComponent<ClinicMonitorPage>();
            var editorChoices = Field<Dictionary<string, Button>>(editor, "profileChoices");
            MonitorNoteInput journal = Field<MonitorNoteInput>(editor, "noteInput");
            journal.text = "작성 중인 Kernel 기록";
            editorChoices["client"].onClick.Invoke();
            Assert.That(journal.text, Is.Empty);
            editorChoices["kernel"].onClick.Invoke();
            Assert.That(journal.text, Is.EqualTo("작성 중인 Kernel 기록"));
        }
        [Test]
        public void PortraitsFollowStoryUnlocksAndHiddenPeopleDoNotExposePhotos()
        {
            var texture = new Texture2D(4, 4); Sprite photo = Sprite.Create(texture, new Rect(0, 0, 4, 4), Vector2.zero);
            try
            {
                SetField(host, "profilePortraits", new[] { new ProfilePortrait { profileId = "client", photo = photo,
                    availability = new StoryCondition { triggersOn = new[] { "portrait.known" } } }, new ProfilePortrait { profileId = "thread01", photo = photo } });
                Assert.That(host.PortraitFor("client"), Is.Null); Assert.That(host.PortraitFor("thread01"), Is.Null);
                runtime.SetTrigger("portrait.known", true); Assert.That(host.PortraitFor("client"), Is.SameAs(photo));
                host.ShowPage("clinic"); ClinicMonitorPage clinic = host.CurrentPage.GetComponent<ClinicMonitorPage>();
                Assert.That(host.CurrentPage.GetComponentInChildren<ProfileFormView>().GetComponentsInChildren<Image>(true).Any(i => i.sprite == photo), Is.True);
                runtime.Entity("client").SetEntityAccess(PlayerAccess.Internal); Assert.That(host.PortraitFor("client"), Is.Null);
                Invoke(clinic, "Refresh");
                Assert.That(host.CurrentPage.GetComponentInChildren<ProfileFormView>().GetComponentsInChildren<Image>(true).Any(i => i.sprite == photo), Is.False);
            }
            finally { Object.DestroyImmediate(photo); Object.DestroyImmediate(texture); }
        }
        [Test]
        public void JournalPagesRetainSeparateDraftsAndEditTheirOwnSessionTime()
        {
            host.ShowPage("clinic-records"); ClinicMonitorPage records = host.CurrentPage.GetComponent<ClinicMonitorPage>();
            MonitorNoteInput input = Field<MonitorNoteInput>(records, "noteInput");
            input.text = "첫 번째 상담 내용"; Field<MonitorNoteInput>(records, "startInput").text = "09:30";
            Field<MonitorNoteInput>(records, "endInput").text = "10:00"; Invoke(records, "SaveNote");
            Invoke(records, "NewPage"); input.text = "두 번째 상담 내용";
            Field<MonitorNoteInput>(records, "startInput").text = "10:30"; Field<MonitorNoteInput>(records, "endInput").text = "11:00"; Invoke(records, "SaveNote");
            Assert.That(runtime.NotesFor("client").Count(), Is.EqualTo(2));
            Invoke(records, "ChangePage", -1); Assert.That(input.text, Is.EqualTo("첫 번째 상담 내용")); input.text = "수정 중인 첫 페이지";
            runtime.SetTrigger("background.report", true); Invoke(records, "Refresh"); Assert.That(input.text, Is.EqualTo("수정 중인 첫 페이지"));
            Invoke(records, "ChangePage", 1); Assert.That(input.text, Is.EqualTo("두 번째 상담 내용"));
            Invoke(records, "ChangePage", -1); Assert.That(input.text, Is.EqualTo("수정 중인 첫 페이지")); Invoke(records, "SaveNote");
            Assert.That(runtime.NotesFor("client").Count(), Is.EqualTo(2)); Assert.That(runtime.NotesFor("client").First().startMinute, Is.EqualTo(570));
            host.SelectedProfileId = "kernel"; Invoke(records, "Refresh"); Assert.That(input.text, Is.Empty);
            input.text = "Kernel 자신의 기록"; Invoke(records, "SaveNote");
            host.SelectedProfileId = "client"; Invoke(records, "Refresh"); Assert.That(input.text, Is.EqualTo("수정 중인 첫 페이지"));
            Assert.That(runtime.NotesFor("kernel").Single().text, Is.EqualTo("Kernel 자신의 기록"));
        }
        [Test]
        public void UntouchedNewPagesUseTodaysDateWithoutOverwritingAnEditedDraft()
        {
            host.ShowPage("clinic-records"); ClinicMonitorPage records = host.CurrentPage.GetComponent<ClinicMonitorPage>();
            runtime.Tick(540); runtime.NextDay(); Invoke(records, "Refresh");
            Assert.That(Field<MonitorNoteInput>(records, "dayInput").text, Is.EqualTo("2"));
            Field<MonitorNoteInput>(records, "noteInput").text = "작성 중인 상담 내용";
            Field<MonitorNoteInput>(records, "startInput").text = "09:15"; runtime.Tick(15); Invoke(records, "Refresh");
            Assert.That(Field<MonitorNoteInput>(records, "noteInput").text, Is.EqualTo("작성 중인 상담 내용"));
            Assert.That(Field<MonitorNoteInput>(records, "startInput").text, Is.EqualTo("09:15"));
        }
        [Test]
        public void HomeAndHeaderShareOnlyTheThreeMainMenusAndEachCardOpensItsDestination()
        {
            Assert.That(host.CurrentPage.Id, Is.EqualTo("home")); Assert.That(terminal.PageVisible, Is.False);
            Assert.That(input.isFocused, Is.False);
            string[] names = { "커널", "상담소", "메일" };
            Assert.That(host.NavigationPages.Select(p => p.Title), Is.EqualTo(names));
            var tabs = Field<Dictionary<string, Button>>(host, "tabs");
            Assert.That(tabs.Values.Select(b => b.GetComponentInChildren<Text>().text), Is.EqualTo(names));
            var content = Field<RectTransform>(host, "tabContent");
            Assert.That(content.rect.width, Is.LessThanOrEqualTo(((RectTransform)content.parent).rect.width + 0.01f));
            MonitorPage home = host.CurrentPage; Button[] cards = home.GetComponentsInChildren<Button>(true);
            Assert.That(cards.Select(b => b.GetComponentInChildren<Text>().text), Is.EqualTo(names));
            for (int i = 0; i < cards.Length; i++)
            {
                cards[i].onClick.Invoke(); Assert.That(host.CurrentPage.Id, Is.EqualTo(host.NavigationPages[i].Id));
                Assert.That(terminal.PageVisible, Is.EqualTo(i == 0)); Assert.That(input.isFocused, Is.False);
                Field<Button>(host, "home").onClick.Invoke(); Assert.That(host.CurrentPage, Is.SameAs(home));
            }
        }
        [TestCase("kernel", "library", "kernel", "clinic")]
        [TestCase("kernel", "map", "kernel", "clinic")]
        [TestCase("clinic", "schedule", "clinic", "mail")]
        [TestCase("clinic-records", "schedule", "clinic", "mail")]
        public void PageShortcutsKeepTheOwningTabAndReturnToTheSameView(string source, string detail, string owner, string next)
        {
            WithEventSystem(events =>
            {
                terminal.SetInteractionEnabled(true);
                host.ShowPage(source);
                var origin = host.CurrentPage;
                if (source == "kernel") input.SetTextWithoutNotify("단서 = ");
                var journal = source == "clinic-records" ? Field<MonitorNoteInput>(origin.GetComponent<ClinicMonitorPage>(), "noteInput") : null;
                if (journal != null) journal.text = "작성 중인 상담 일지";
                var tabs = Field<Dictionary<string, Button>>(host, "tabs");
                Assert.That(tabs.ContainsKey(detail), Is.False);
                var shortcut = origin.transform.Find(host.FindPage(detail).Title).GetComponent<Button>();
                Assert.That(shortcut.gameObject.activeInHierarchy, Is.True);
                shortcut.onClick.Invoke();
                Assert.That(host.CurrentPage.Id, Is.EqualTo(detail));
                Assert.That(host.CurrentMenuId, Is.EqualTo(owner));
                Assert.That(tabs[owner].image.color, Is.Not.EqualTo(tabs[next].image.color));
                Assert.That(terminal.PageVisible, Is.False);
                host.GoBack();
                Assert.That(host.CurrentPage, Is.SameAs(origin));
                if (journal != null) Assert.That(journal.text, Is.EqualTo("작성 중인 상담 일지"));
                host.GoForward();
                Assert.That(host.CurrentPage.Id, Is.EqualTo(detail));
                Assert.That(host.TryCycleTab(1), Is.True);
                Assert.That(host.CurrentPage.Id, Is.EqualTo(next));
                host.GoBack();
                tabs[owner].onClick.Invoke();
                Assert.That(host.CurrentPage.Id, Is.EqualTo(owner));
                if (source == "kernel") Assert.That(input.text, Is.EqualTo("단서 = "));
            });
        }
        [Test]
        public void ClinicRecordsUseTheClinicMenuForHighlightAndKeyboardCycling()
        {
            WithEventSystem(events =>
            {
                terminal.SetInteractionEnabled(true); host.ShowPage("clinic-records");
                Assert.That(host.CurrentPage.ShowInNavigation, Is.False); Assert.That(host.CurrentMenuId, Is.EqualTo("clinic"));
                var tabs = Field<Dictionary<string, Button>>(host, "tabs");
                Assert.That(tabs["clinic"].image.color, Is.Not.EqualTo(tabs["kernel"].image.color));
                Assert.That(host.TryCycleTab(1), Is.True); Assert.That(host.CurrentPage.Id, Is.EqualTo("mail"));
                host.GoBack(); Assert.That(host.CurrentPage.Id, Is.EqualTo("clinic-records"));
                Assert.That(host.TryCycleTab(-1), Is.True); Assert.That(host.CurrentPage.Id, Is.EqualTo("kernel"));
                Assert.That(input.isFocused, Is.False);
            });
        }
        [Test]
        public void RegisteringOperationToolsDoesNotAddLegacyShortcutsToTheKernelOrHeader()
        {
            var gameRoot = new GameObject("Operation tools host"); gameRoot.SetActive(false);
            try
            {
                Type gameType = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Codetective.Gameplay.KernelGameController")).First(t => t != null);
                Component game = gameRoot.AddComponent(gameType); SetField(game, "<Runtime>k__BackingField", runtime); SetField(game, "terminalRoot", root.transform);
                Component ui = gameRoot.GetComponents<Component>().Single(c => c != null && c.GetType().FullName == "Codetective.Gameplay.KernelGameUI");
                SetField(ui, "game", game); SetField(ui, "font", Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")); Invoke(ui, "BuildOperationsPage");
                Assert.That(host.NavigationPages.Select(p => p.Id), Is.EqualTo(new[] { "kernel", "clinic", "mail" }));
                host.ShowPage("kernel"); input.SetTextWithoutNotify("save draft");
                var labels = host.CurrentPage.GetComponentsInChildren<Button>().Select(b => b.GetComponentInChildren<Text>()?.text);
                Assert.That(labels, Does.Not.Contain("작전 도구").And.Not.Contain("확보 자료"));
                host.ShowPage("operations");
                Assert.That(host.CurrentPage.Id, Is.EqualTo("operations")); Assert.That(host.CurrentMenuId, Is.EqualTo("kernel"));
                Assert.That(host.CurrentPage.ShowInNavigation, Is.False);
                host.CurrentPage.GetComponentsInChildren<Button>().Single(b => b.GetComponentInChildren<Text>()?.text == "명령창으로").onClick.Invoke();
                Assert.That(host.CurrentPage.Id, Is.EqualTo("kernel")); Assert.That(input.text, Is.EqualTo("save draft"));
            }
            finally { Object.DestroyImmediate(gameRoot); }
        }
        [Test]
        public void SwitchingPagesReusesTheirViewsAndKeepsTheCommandDraft()
        {
            Assert.That(host.CurrentPage.Id, Is.EqualTo("home"));
            Assert.That(terminal.PageVisible, Is.False);
            input.SetTextWithoutNotify("save 작성중인단서");
            host.ShowPage("kernel");
            MonitorPage kernel = host.CurrentPage;
            Assert.That(terminal.PageVisible, Is.True);
            host.ShowPage("clinic-records"); host.GoBack();
            Assert.That(host.CurrentPage, Is.SameAs(kernel));
            Assert.That(input.text, Is.EqualTo("save 작성중인단서"));
            Assert.That(root.GetComponentsInChildren<MonitorPage>(true).Count(p => p.gameObject.activeSelf), Is.EqualTo(1));
            Assert.That(terminal.isActiveAndEnabled, Is.True);
        }

        [Test]
        public void EnteringStartingAndReenablingTheConsoleNeverSelectsItsInput()
        {
            WithEventSystem(events =>
            {
                host.ShowPage("kernel"); terminal.SetInteractionEnabled(true);
                Assert.That(events.currentSelectedGameObject, Is.Not.SameAs(input.gameObject));
                Assert.That(input.isFocused, Is.False);
                input.SetTextWithoutNotify("save draft"); Invoke(terminal, "Start");
                Assert.That(events.currentSelectedGameObject, Is.Not.SameAs(input.gameObject));
                host.ShowPage("clinic"); host.ShowPage("kernel");
                Assert.That(events.currentSelectedGameObject, Is.Not.SameAs(input.gameObject));
                terminal.SetInteractionEnabled(false); terminal.SetInteractionEnabled(true);
                Assert.That(events.currentSelectedGameObject, Is.Not.SameAs(input.gameObject));
                Assert.That(input.text, Is.EqualTo("save draft"));
            });
        }
        [Test]
        public void KeyboardPageCyclingWrapsVisibleTabsWithoutFocusingTheConsole()
        {
            WithEventSystem(events =>
            {
                Assert.That(host.TryCycleTab(1), Is.False); // Disabled monitor.
                terminal.SetInteractionEnabled(true);
                string[] order = root.GetComponentsInChildren<MonitorPage>(true).Where(p => p.ShowInNavigation).Select(p => p.Id).ToArray();
                host.ShowPage(order.Last()); Assert.That(host.TryCycleTab(1), Is.True);
                Assert.That(host.CurrentPage.Id, Is.EqualTo(order.First()));
                Assert.That(host.TryCycleTab(-1), Is.True); Assert.That(host.CurrentPage.Id, Is.EqualTo(order.Last()));
                Assert.That(input.isFocused, Is.False);
                Assert.That(events.currentSelectedGameObject, Is.Not.SameAs(input.gameObject));
            });
        }
        [Test]
        public void SelectedCommandAndNoteInputsKeepTabForEditing()
        {
            WithEventSystem(events =>
            {
                terminal.SetInteractionEnabled(true); host.ShowPage("kernel");
                events.SetSelectedGameObject(input.gameObject);
                Assert.That(host.TryCycleTab(1), Is.False); Assert.That(host.CurrentPage.Id, Is.EqualTo("kernel"));
                Assert.That(events.currentSelectedGameObject, Is.SameAs(input.gameObject));
                host.ShowPage("clinic-records"); InputField note = host.CurrentPage.GetComponentInChildren<InputField>(true);
                events.SetSelectedGameObject(note.gameObject);
                Assert.That(host.TryCycleTab(-1), Is.False); Assert.That(host.CurrentPage.Id, Is.EqualTo("clinic-records"));
                Assert.That(events.currentSelectedGameObject, Is.SameAs(note.gameObject));
            });
        }
        [Test]
        public void HiddenConsoleKeepsReportsOutOfItsJournalAndRejectsPendingSubmissions()
        {
            Invoke(terminal, "Start");
            host.ShowPage("kernel"); input.SetTextWithoutNotify("save draft");
            host.ShowPage("clinic");
            terminal.SetInteractionEnabled(true);
            Assert.That(root.GetComponent<CanvasGroup>().interactable, Is.True);
            Invoke(terminal, "Submit", "must_not_run = 1");
            terminal.SetInteractionEnabled(false);
            runtime.Report("페이지 전환 중에도 수신되는 보고"); Invoke(terminal, "LateUpdate");
            Assert.That(runtime.Data.ContainsKey("must_not_run"), Is.False);
            host.ShowPage("kernel"); Invoke(terminal, "LateUpdate");
            Text transcript = Field<Text>(terminal, "transcript");
            Assert.That(transcript.text, Does.Not.Contain("페이지 전환 중에도 수신되는 보고"));
            Assert.That(input.text, Is.EqualTo("save draft"));
        }
        [Test]
        public void NewJournalEntriesPreserveAnOlderScrollPositionWhenReturningToTheConsole()
        {
            Invoke(terminal, "Start"); host.ShowPage("kernel");
            for (int i = 0; i < 45; i++) runtime.Execute("note = \"이전 명령 기록 " + i + "\"");
            Invoke(terminal, "LateUpdate"); Canvas.ForceUpdateCanvases();
            ScrollRect scroll = Field<ScrollRect>(terminal, "transcriptScroll");
            Assert.That(scroll.content.rect.height, Is.GreaterThan(scroll.viewport.rect.height));
            scroll.verticalNormalizedPosition = 1;
            Vector2 readingPosition = scroll.content.anchoredPosition;
            host.ShowPage("clinic");
            runtime.Execute("note = \"다른 페이지를 보는 중 추가된 기록\""); Invoke(terminal, "LateUpdate");
            host.ShowPage("kernel"); Invoke(terminal, "LateUpdate");
            Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(readingPosition.y).Within(1));
        }
        [Test]
        public void ClinicPagesUseTheSameKnowledgeAndMemoryAsTheKernelConsole()
        {
            host.ShowPage("clinic");
            ClinicMonitorPage clinic = host.CurrentPage.GetComponent<ClinicMonitorPage>();
            Assert.That(Field<Text>(clinic, "body").text, Does.Not.Contain(runtime.Consultation[0].sentence));
            runtime.RecordClue(0);
            Assert.That(runtime.Facts, Does.Contain("basement_noise"));
            host.ShowPage("kernel");
            Assert.That(terminal.Runtime, Is.SameAs(runtime));
            Assert.That(runtime.Execute("record = archive.inspect()").Success, Is.True);
            host.ShowPage("clinic-records");
            ClinicMonitorPage records = host.CurrentPage.GetComponent<ClinicMonitorPage>();
            Field<MonitorNoteInput>(records, "noteInput").text = "내가 직접 작성한 상담 기록";
            Invoke(records, "SaveNote");
            Assert.That(Field<Text>(records, "body").text, Does.Contain("내가 직접 작성한 상담 기록"));
        }
        [Test]
        public void AdditionalPageRootsAndLinksExtendTheMonitorWithoutReplacingItsCanvas()
        {
            var pageObject = new GameObject("Custom page", typeof(RectTransform)); pageObject.transform.SetParent(root.transform, false);
            MonitorPage page = pageObject.AddComponent<MonitorPage>(); SetField(page, "pageId", "custom"); SetField(page, "title", "추가 페이지");
            host.Register(page);
            var linkObject = new GameObject("Link", typeof(RectTransform), typeof(Image), typeof(Button)); linkObject.transform.SetParent(root.transform, false);
            MonitorPageLink link = linkObject.AddComponent<MonitorPageLink>(); SetField(link, "pageId", "custom");
            link.OpenPage();
            Assert.That(host.CurrentPage, Is.SameAs(page));
            host.GoBack(); Assert.That(host.CurrentPage.Id, Is.EqualTo("home"));
            Assert.That(canvas.GetComponentsInChildren<Canvas>(true).Length, Is.EqualTo(1));
        }
        [Test]
        public void ApprovedMailAppearsOnItsDateWithoutAddingMailControlsToTheTimetable()
        {
            runtime.RegisterMail(new StoryMail { id = "booking", mailbox = Mailbox.Clinic, subject = "예약 문의", body = "가족 돌봄에 대해 상담하고 싶습니다.", reservation = new ReservationRequest { day = 2,
                appointment = new PatientAppointment { id = "visit", patientName = "예약 손님", title = "후속 상담", startMinute = 660 } }, choices = new[] {
                new MailChoice { id = "yes", label = "예약 승인", result = MailChoiceResult.Approved, approvesReservation = true },
                new MailChoice { id = "no", label = "예약 거절", result = MailChoiceResult.Declined } } });
            terminal.SetInteractionEnabled(true); host.ShowPage("mail"); MailMonitorPage mail = host.CurrentPage.GetComponent<MailMonitorPage>();
            mail.ShowMessage("booking"); Invoke(mail, "Choose", "yes");
            Assert.That(Field<Text>(mail, "detail").text, Does.Contain("94.01.02 / 11:00 ~ 12:00"));
            Assert.That(Field<Text>(mail, "feedback").text, Does.Contain("상담소 → 스케쥴"));
            Assert.That(host.CurrentPage.Id, Is.EqualTo("mail"));
            Field<Dictionary<string, Button>>(host, "tabs")["clinic"].onClick.Invoke();
            host.CurrentPage.transform.Find(host.FindPage("schedule").Title).GetComponent<Button>().onClick.Invoke();
            Assert.That(host.CurrentPage.Id, Is.EqualTo("schedule")); Assert.That(host.SelectedScheduleDay, Is.EqualTo(2));
            ScheduleMonitorPage schedule = host.CurrentPage.GetComponent<ScheduleMonitorPage>();
            Transform appointment = Field<RectTransform>(schedule, "appointmentCells").Find("mail:booking");
            Assert.That(appointment.GetComponentsInChildren<Text>().Select(label => label.text), Does.Contain("예약 손님").And.Contain("후속 상담"));
            Assert.That(schedule.GetComponentsInChildren<Button>().Count(button => button.transform.parent == schedule.transform), Is.EqualTo(3));
            appointment.GetComponent<Button>().onClick.Invoke();
            Assert.That(Field<Text>(schedule, "appointmentText").text, Does.Contain("가족 돌봄에 대해 상담하고 싶습니다."));
            Assert.That(runtime.ScheduleForDay(2).Count, Is.EqualTo(1));
        }
        [Test]
        public void MailReferenceHighlightsOnHoverAndKeepsItsColorInTheKernelDraft()
        {
            runtime.RegisterMail(new StoryMail { id = "object-link", mailbox = Mailbox.Kernel, body = "[[hq|Operations HQ]] is ready." });
            terminal.SetInteractionEnabled(true);
            host.ShowPage("kernel"); input.SetTextWithoutNotify("office = ");
            host.ShowPage("mail");
            MailMonitorPage mail = host.CurrentPage.GetComponent<MailMonitorPage>();
            Text detail = Field<Text>(mail, "detail");
            Assert.That(detail.text, Is.EqualTo("\u00A0Operations HQ\u00A0 is ready."));
            Canvas.ForceUpdateCanvases();
            Graphic block = detail.transform.parent.Find("TextBlockBackground").GetComponent<Graphic>();
            Color32 restingColor = ReadTextBlock(block, out Vector2 point);
            var links = detail.GetComponent<ObjectReferenceTextView>();
            Assert.That(links.IsRaycastLocationValid(point, null), Is.True);
            var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left, position = point };
            links.OnPointerEnter(pointer);
            Assert.That(ReadTextBlock(block, out _).r, Is.GreaterThan(restingColor.r));
            links.OnPointerExit(pointer);
            Assert.That(ReadTextBlock(block, out _), Is.EqualTo(restingColor));
            links.OnPointerClick(pointer);

            Assert.That(host.CurrentPage.Id, Is.EqualTo("kernel"));
            Assert.That(input.text, Is.EqualTo("office = Operations HQ"));
            Invoke(input, "LateUpdate");
            Graphic draftBlock = input.textComponent.transform.parent.Find("TextBlockBackground").GetComponent<Graphic>();
            Assert.That(ReadTextBlock(draftBlock, out _), Is.EqualTo(restingColor));
            Assert.That(draftBlock.raycastTarget, Is.False);
            Assert.That(runtime.Data, Is.Empty);
            Invoke(terminal, "Submit", input.text);
            Assert.That(runtime.Data["office"].value.id, Is.EqualTo("hq"));
        }

        [Test]
        public void OpeningAMailExposesItsCaptionToTypedCommandsAndAnExplicitSuggestionKeepsItsIdentity()
        {
            runtime.RegisterMail(new StoryMail { id = "typed-caption", mailbox = Mailbox.Kernel, body = "[[hq|Operations HQ]]" });
            runtime.RegisterMail(new StoryMail { id = "not-opened", mailbox = Mailbox.Kernel, body = "[[archive|Unopened archive]]" });
            terminal.SetInteractionEnabled(true);
            var session = Field<TerminalSession>(terminal, "session");
            Assert.That(session.DisplayedReferences, Is.Empty);
            var mail = host.FindPage("mail").GetComponent<MailMonitorPage>(); mail.ShowMessage("typed-caption");
            host.ShowPage("mail");
            host.ShowPage("kernel");
            Assert.That(session.DisplayedReferences.Single().Label, Is.EqualTo("Operations HQ"));
            Assert.That(runtime.IsMailRead("not-opened"), Is.False);
            Assert.That(session.Complete("office = Unopened", linkObjects: true).Any(option => option.DisplayedReference.HasValue), Is.False);
            input.SetTextWithoutNotify("office = Operations HQ");
            Invoke(terminal, "Submit", input.text);
            Assert.That(runtime.Data["office"].value.id, Is.EqualTo("hq"));

            // An explicit candidate uses the exact mail caption (including
            // spaces), rather than the object's internal command spelling.
            TerminalCompletion option = session.Complete("other = Operations", linkObjects: true).Single(c => c.DisplayedReference.HasValue);
            input.SetTextWithoutNotify("other = Operations");
            var completion = (InlineCompletion)typeof(TerminalController).GetMethod("DisplayCompletion", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(terminal, new object[] { option });
            Assert.That(completion.Text, Is.EqualTo("other = Operations HQ"));
            Assert.That(completion.References.Spans.Single().Id, Is.EqualTo("hq"));
            input.AcceptCompletion(completion); Invoke(input, "LateUpdate");
            Invoke(terminal, "Submit", input.text);
            Assert.That(runtime.Data["other"].value.id, Is.EqualTo("hq"));
        }


        [Test]
        public void TheKernelSwitchesBetweenItsMainPageAndThePreviouslyConnectedPersonsJournal()
        {
            runtime.RegisterTerminalConversation(new TerminalConversationDefinition
            {
                id = "person-call", contactId = "client", speaker = "Witness", connectionMode = TerminalConnectionMode.Outgoing,
                steps = new[] { new TerminalConversationStep { id = "question", lines = new[] { new TerminalDialogueLine { text = "A private clue", charactersPerSecond = 1000 } },
                    goal = new TerminalCommandGoal { kind = TerminalGoalKind.Help } } }
            });
            terminal.SetInteractionEnabled(true); host.ShowPage("kernel"); Invoke(terminal, "Start");
            Assert.That(runtime.Execute("mainNote = 1").Success, Is.True);
            Invoke(terminal, "LateUpdate");
            Text transcript = Field<Text>(terminal, "transcript");
            Assert.That(transcript.text, Does.Contain("mainNote"));
            Assert.That(runtime.TryPlaceTerminalCall("person-call"), Is.True);
            runtime.AdvanceTerminalConversation(1000); Invoke(terminal, "LateUpdate");
            Assert.That(transcript.text, Does.Contain("A private clue").And.Not.Contain("mainNote"));
            Assert.That(runtime.DisconnectTerminalConversation("person-call"), Is.True); Invoke(terminal, "LateUpdate");
            Assert.That(transcript.text, Does.Contain("mainNote").And.Contain("연결 종료").And.Not.Contain("A private clue"));
            Assert.That(runtime.ResumeTerminalConnection("person-call"), Is.True); Invoke(terminal, "LateUpdate");
            Assert.That(transcript.text, Does.Contain("A private clue").And.Contain("연결 종료").And.Not.Contain("mainNote"));
        }

        [Test]
        public void ScreenSettingsApplyToTheConsoleAndClearDoesNotDeleteAStoredCipher()
        {
            terminal.SetInteractionEnabled(true); host.ShowPage("kernel"); Invoke(terminal, "Start");
            Text transcript = Field<Text>(terminal, "transcript");
            int originalSize = transcript.fontSize;
            void Send(string command) { input.SetTextWithoutNotify(command); Invoke(terminal, "Submit", command); }
            Send("note = 42"); Send("화면.글자크기(32)"); Send("화면.글자색상(흰색)"); Send("화면.배경색상(검정)");
            Assert.That(transcript.fontSize, Is.EqualTo(32)); Assert.That(input.textComponent.fontSize, Is.EqualTo(32));
            Assert.That(transcript.color, Is.EqualTo(Color.white));
            Image background = input.transform.parent.Find("ConsoleBackground").GetComponent<Image>();
            Assert.That(background.gameObject.activeSelf, Is.True); Assert.That(background.color, Is.EqualTo(Color.black));
            Send("화면.글자크기(26)"); Send("화면.글자색상(기본)"); Send("화면.배경색상(기본)");
            Assert.That(transcript.fontSize, Is.EqualTo(originalSize)); Assert.That(background.gameObject.activeSelf, Is.False);
            Send("화면.클리어()");
            Assert.That(transcript.text, Is.Empty); Assert.That(runtime.Data["note"].value.number, Is.EqualTo(42));
        }

        [Test]
        public void TwoCompletionRowsReserveSpaceAndKeepTheReferencesFromBeforeTheListOpened()
        {
            terminal.SetInteractionEnabled(true); host.ShowPage("kernel"); Invoke(terminal, "Start");
            ScrollRect scroll = Field<ScrollRect>(terminal, "transcriptScroll");
            Text transcript = Field<Text>(terminal, "transcript");
            string line = "[[hq|Office clue]]\n" + string.Join("\n", Enumerable.Repeat("A long readable console line", 40));
            Invoke(terminal, "DrawTranscript", new TerminalTranscript(ObjectReferenceText.Parse(line)));
            Canvas.ForceUpdateCanvases(); scroll.StopMovement(); scroll.verticalNormalizedPosition = 1;
            Invoke(terminal, "PublishVisibleTranscriptReferences");
            var session = Field<TerminalSession>(terminal, "session");
            Assert.That(session.DisplayedReferences.Any(reference => reference.Label == "Office clue"), Is.True);
            float originalHeight = scroll.viewport.rect.height;
            var options = new[] { "one", "two", "three", "four" }.Select(name => new TerminalCompletion(name, name)).ToArray();
            SetField(terminal, "completions", options);
            Invoke(terminal, "DrawCompletions"); Canvas.ForceUpdateCanvases();
            Button[] buttons = Field<Button[]>(terminal, "completionButtons");
            Assert.That(buttons.Count(button => button.gameObject.activeSelf), Is.EqualTo(2));
            Assert.That(scroll.viewport.rect.height, Is.LessThan(originalHeight));
            // Even if reserving list space or scrolling takes a clue out of view,
            // the same draft must still be allowed to reference it.
            scroll.verticalNormalizedPosition = 0; Canvas.ForceUpdateCanvases();
            ObjectReferenceTextView links = transcript.GetComponent<ObjectReferenceTextView>();
            Assert.That(links.VisibleDisplayedReferences.Any(reference => reference.Label == "Office clue"), Is.False);
            Invoke(terminal, "PublishVisibleTranscriptReferences");
            Assert.That(session.DisplayedReferences.Any(reference => reference.Label == "Office clue"), Is.True);
            Assert.That(session.ExecuteLinkedInput("office = Office clue", "office = Office clue").Success, Is.True);
            SetField(terminal, "selectedCompletion", 3); Invoke(terminal, "DrawCompletions");
            Assert.That(buttons.Count(button => button.gameObject.activeSelf), Is.EqualTo(2));
            Assert.That(Field<Text[]>(terminal, "completionLabels")[1].text, Is.EqualTo("four"));
            Invoke(terminal, "DismissCompletions"); Canvas.ForceUpdateCanvases();
            Assert.That(scroll.viewport.rect.height, Is.EqualTo(originalHeight).Within(0.1f));
        }

        [Test]
        public void TypewriterCaretIsASeparateGraphicAndNeverChangesTheWrappedLineHeight()
        {
            terminal.SetInteractionEnabled(true); host.ShowPage("kernel"); Invoke(terminal, "Start");
            Text transcript = Field<Text>(terminal, "transcript");
            const string words = "대상 뒤에 마침표를 입력하면 권한 목록이 나옵니다. 목록에서 작업을 선택한 뒤 Send를 눌러 명령을 보내십시오.";
            Invoke(terminal, "DrawTranscript", new TerminalTranscript(words).WithCursor(words.Length));
            Canvas.ForceUpdateCanvases();
            float height = transcript.rectTransform.rect.height;
            Assert.That(transcript.text, Is.EqualTo(words));
            Transform block = transcript.transform.parent.Find("TextBlockBackground");
            Assert.That(block, Is.Not.Null); Assert.That(block.gameObject.activeSelf, Is.True);
            Invoke(terminal, "DrawTranscript", new TerminalTranscript(words)); Canvas.ForceUpdateCanvases();
            Assert.That(transcript.text, Is.EqualTo(words));
            Assert.That(transcript.rectTransform.rect.height, Is.EqualTo(height).Within(0.01f));
            Assert.That(block.gameObject.activeSelf, Is.False);
        }

        private static Color32 ReadTextBlock(Graphic block, out Vector2 center)
        {
            using (var fill = new VertexHelper())
            {
                Invoke(block, "OnPopulateMesh", fill);
                Assert.That(fill.currentVertCount, Is.EqualTo(4));
                UIVertex first = default, opposite = default;
                fill.PopulateUIVertex(ref first, 0);
                fill.PopulateUIVertex(ref opposite, 2);
                center = RectTransformUtility.WorldToScreenPoint(null, block.transform.TransformPoint((first.position + opposite.position) * 0.5f));
                return first.color;
            }
        }

        [Test]
        public void MailFieldsStayAboveTheScrollableBodyAndUseTheDestinationMailboxByDefault()
        {
            runtime.ConfigureInitialClock(new GameDateTime(1994, 1, 31, 9));
            string longBody = string.Join("\n", Enumerable.Repeat("본문 내용", 60));
            runtime.RegisterMail(new StoryMail { id = "long-mail", mailbox = Mailbox.Kernel,
                sender = "작전지원팀", recipient = "Kernel / 작전실", subject = "현장 보고", body = longBody });
            runtime.RegisterMail(new StoryMail { id = "latest-mail", mailbox = Mailbox.Kernel, day = 2, subject = "후속 보고" });
            runtime.RegisterMail(new StoryMail { id = "clinic-mail", mailbox = Mailbox.Clinic, day = 2, sender = "상담 예약자", subject = "예약 문의", body = "예약하고 싶습니다." });
            runtime.Tick(540); runtime.NextDay();
            terminal.SetInteractionEnabled(true); host.ShowPage("mail");
            MailMonitorPage mail = host.CurrentPage.GetComponent<MailMonitorPage>();
            RectTransform inbox = Field<RectTransform>(mail, "list");
            Transform olderMail = inbox.Find("Mail_long-mail");
            Assert.That(olderMail.Find("ReadCheck"), Is.Null);
            Assert.That(olderMail.Find("Date").GetComponent<Text>().text, Is.EqualTo("94.01.31"));
            Assert.That(inbox.Find("Mail_latest-mail").Find("Date").GetComponent<Text>().text, Is.EqualTo("94.02.01"));
            olderMail.GetComponent<Button>().onClick.Invoke();
            Assert.That(inbox.Find("Mail_long-mail").Find("ReadCheck"), Is.Not.Null);
            Text sender = Field<Text>(mail, "sender"), recipient = Field<Text>(mail, "recipient"),
                title = Field<Text>(mail, "title"), date = Field<Text>(mail, "date");
            Text detail = Field<Text>(mail, "detail"); ScrollRect bodyScroll = Field<ScrollRect>(mail, "bodyScroll");
            Assert.That(mail.GetComponentsInChildren<Button>().Select(b => b.GetComponentInChildren<Text>().text),
                Does.Not.Contain("스케줄"));
            Assert.That(new[] { sender.text, recipient.text, title.text, date.text }, Is.EqualTo(new[] { "작전지원팀", "Kernel / 작전실", "현장 보고", "94.01.31 (월)" }));
            Assert.That(new[] { sender, recipient, title, date }.All(field => !field.transform.IsChildOf(bodyScroll.transform)), Is.True);
            Assert.That(detail.text, Does.Contain("본문 내용").And.Not.Contain("작전지원팀").And.Not.Contain("DAY 1"));
            Canvas.ForceUpdateCanvases();
            bodyScroll.verticalNormalizedPosition = 0;
            Assert.That(detail.rectTransform.anchoredPosition.y, Is.GreaterThan(0));
            Assert.That(sender.text, Is.EqualTo("작전지원팀"));
            mail.ShowMessage("clinic-mail");
            Assert.That(recipient.text, Is.EqualTo("상담소"));
            Assert.That(title.text, Is.EqualTo("예약 문의"));
            Assert.That(date.text, Is.EqualTo("94.02.01 (화)"));
            Assert.That(detail.rectTransform.anchoredPosition.y, Is.Zero.Within(0.01f));
        }
        [Test]
        public void AHiddenOrInactiveMonitorCannotSubmitAMailChoice()
        {
            runtime.RegisterMail(new StoryMail { id = "choice", choices = new[] { new MailChoice { id = "answer", label = "답변" } } });
            MailMonitorPage mail = root.GetComponentInChildren<MailMonitorPage>(true); mail.ShowMessage("choice");
            Assert.That(runtime.IsMailRead("choice"), Is.False); runtime.ReadMail("choice"); Invoke(mail, "Choose", "answer");
            Assert.That(runtime.SelectedMailChoice("choice"), Is.Null.Or.Empty);
            host.ShowPage("kernel"); terminal.SetInteractionEnabled(true); Invoke(mail, "Choose", "answer");
            Assert.That(runtime.SelectedMailChoice("choice"), Is.Null.Or.Empty);
            host.ShowPage("mail"); Invoke(mail, "Choose", "answer"); Assert.That(runtime.SelectedMailChoice("choice"), Is.EqualTo("answer"));
        }
        [TestCase(false)]
        [TestCase(true)]
        public void ReportSubmissionAppearsAfterAnInvestigationStartsAndOnlyShowsTheCurrentPage(bool waitForCheckpoint)
        {
            const string messageId = "ui-report-mail";
            const string caseId = "uiReport";
            Entity evidence = runtime.CreateInstance("Document", "reportWitnessRecord", "Report witness record", false);
            evidence.SetValue("description", Datum.Text("Confirmed"));
            runtime.RegisterMail(new StoryMail
            {
                id = messageId, mailbox = Mailbox.Kernel, subject = "Report test", body = "An investigation request",
                readDiscoveries = new[] { evidence.Id }, choices = new[] { new MailChoice { id = "begin", label = "착수" } }
            });
            CaseReportPage nextPage = Page("second", "Hidden follow-up question", "secondSlot");
            CaseReportPage firstPage = Page("first", "First public question", "firstSlot");
            firstPage.lead = "Visit the witness again";
            if (waitForCheckpoint)
                nextPage.start = new StoryCondition { triggersOn = new[] { "ui-report.next-checkpoint" } };
            runtime.RegisterCaseReport(new CaseReportDefinition
            {
                caseId = caseId, mailId = messageId, title = "Case report",
                start = new StoryCondition { checks = new[] { new CaseCheck { kind = CaseCheckKind.MailChoice, subject = messageId, field = "begin" } } },
                objectIds = new[] { evidence.Id },
                pages = new[] { firstPage, nextPage }
            });
            terminal.SetInteractionEnabled(true);
            host.ShowPage("mail");
            MailMonitorPage mail = host.CurrentPage.GetComponent<MailMonitorPage>();
            mail.ShowMessage(messageId);
            Button report = Field<Button>(mail, "reportButton");
            Assert.That(report.gameObject.activeSelf, Is.False);
            Invoke(mail, "Choose", "begin");
            Assert.That(report.gameObject.activeSelf, Is.True);
            report.onClick.Invoke();
            Transform overlay = mail.transform.Find("InvestigationReport");
            Assert.That(overlay.gameObject.activeSelf, Is.True);
            Assert.That(overlay.GetComponentsInChildren<Text>().Any(text => text.text.Contains("최종")), Is.False);
            Assert.That(overlay.GetComponentsInChildren<Text>().Any(text => text.text.Contains("First public question")), Is.True);
            Assert.That(overlay.GetComponentsInChildren<Text>().Any(text => text.text.Contains("Hidden follow-up question")), Is.False);
            Assert.That(overlay.GetComponentsInChildren<Text>().Any(text => text.text.Contains(firstPage.lead)), Is.False);
            Text preview = overlay.Find("ReportMaterialDetail").GetComponentInChildren<Text>();
            ExecuteEvents.Execute(MaterialButton().gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerEnterHandler);
            Assert.That(preview.text, Does.Contain("Report witness record").And.Not.Contain("Confirmed"));
            MaterialButton().onClick.Invoke();
            SubmitButton("이 페이지 제출").onClick.Invoke();
            Assert.That(runtime.GetCaseReport(caseId).pageNumber, Is.EqualTo(1));

            runtime.Observe(new ObservationDefinition { subjectId = evidence.Id, field = "description", useCurrentField = true });
            Invoke(mail, "Refresh", false);
            Assert.That(preview.text, Does.Contain("Confirmed"));
            SubmitButton("이 페이지 제출").onClick.Invoke();
            Assert.That(runtime.GetCaseReport(caseId).pageNumber, Is.EqualTo(2));
            if (waitForCheckpoint)
            {
                Assert.That(runtime.GetCaseReport(caseId).waiting, Is.True);
                Assert.That(overlay.GetComponentsInChildren<Text>().Any(text => text.text.Contains("Hidden follow-up question")), Is.False);
                Assert.That(overlay.GetComponentsInChildren<Text>().Any(text => text.text == "제출 완료"), Is.True);
                Assert.That(overlay.GetComponentsInChildren<Text>().Any(text => text.text.Contains(firstPage.lead)), Is.True);
                Assert.That(overlay.GetComponentsInChildren<Text>().Any(text => text.text.Contains("다음 답안")), Is.False);
                Assert.That(overlay.GetComponentsInChildren<Button>().Any(button => button.GetComponentInChildren<Text>().text == "최종 제출"), Is.False);
                runtime.SetTrigger("ui-report.next-checkpoint", true);
                Invoke(mail, "Refresh", false);
            }
            Assert.That(overlay.GetComponentsInChildren<Text>().Any(text => text.text.Contains("Hidden follow-up question")), Is.True);
            Assert.That(overlay.GetComponentsInChildren<Text>().Any(text => text.text.Contains(firstPage.lead)), Is.False);
            Assert.That(overlay.GetComponentsInChildren<Text>().Any(text => text.text.Contains("First public question")), Is.False);
            Assert.That(overlay.GetComponentsInChildren<Text>().Any(text => text.text.StartsWith("최종 보고서")), Is.True);
            MaterialButton().onClick.Invoke();
            SubmitButton("최종 제출").onClick.Invoke();
            Assert.That(runtime.GetCaseReport(caseId).completed, Is.True);
            Assert.That(runtime.GetTrigger("case." + caseId + ".resolved"), Is.True);
            AssertReview(overlay, "조사 완료");
            Canvas.ForceUpdateCanvases();
            SubmitButton("닫기").onClick.Invoke();
            Assert.That(overlay.gameObject.activeSelf, Is.False);
            Assert.That(report.GetComponentInChildren<Text>().text, Does.Contain("조사 완료"));

            // The bureau's decision is on its own letter. Neither the original
            // receipt nor its verdict is replaced by the mandatory second form.
            const string noticeId = "ui-return-notice";
            runtime.RegisterMail(new StoryMail { id = noticeId, mailbox = Mailbox.Kernel, subject = "수사 결과 검토 통보", body = "추가 조사 지시" });
            runtime.RegisterCaseReport(new CaseReportDefinition
            {
                caseId = "uiReturn", mailId = noticeId, title = "Case report", returnedCaseId = caseId,
                pages = new[] { Page("third", "New administrative question", "thirdSlot") }
            });
            mail.ShowMessage(noticeId);
            AssertReview(mail.transform, "보고서 반려");
            Assert.That(report.GetComponentInChildren<Text>().text, Is.EqualTo("최종 보고서 · 추가 제출 (필수)"));
            RectTransform viewport = Field<ScrollRect>(mail, "bodyScroll").viewport;
            RectTransform strip = (RectTransform)mail.transform.Find("FinalReportReview");
            Assert.That(viewport.anchoredPosition.y, Is.LessThan(strip.anchoredPosition.y - strip.rect.height));
            report.onClick.Invoke();
            Assert.That(overlay.GetComponentsInChildren<Text>().Any(text => text.text.Contains("New administrative question")), Is.True);
            Assert.That(overlay.GetComponentsInChildren<Text>().Any(text => text.text.Contains("Hidden follow-up question")), Is.False);
            MaterialButton().onClick.Invoke();
            SubmitButton("최종 제출").onClick.Invoke();
            SubmitButton("닫기").onClick.Invoke();
            Assert.That(report.GetComponentInChildren<Text>().text, Does.Contain("추가 제출 완료"));
            mail.ShowMessage(messageId);
            Assert.That(strip.gameObject.activeSelf, Is.False);
            Assert.That(viewport.anchoredPosition.y, Is.EqualTo(strip.anchoredPosition.y));
            report.onClick.Invoke();
            AssertReview(overlay, "조사 완료");
            Assert.That(runtime.ReviewedAnswers(caseId).Count(), Is.EqualTo(2));

            void AssertReview(Transform parent, string decision)
            {
                string[] labels = parent.Find("FinalReportReview").GetComponentsInChildren<Text>().Select(text => text.text).ToArray();
                Assert.That(labels.Count(text => text == "충족"), Is.EqualTo(3));
                Assert.That(labels, Does.Contain(decision));
            }
            Button SubmitButton(string caption) => overlay.GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<Text>().text == caption);
            Button MaterialButton() => overlay.Find("ReportMaterials").GetComponentsInChildren<Button>()
                .Single(button => button.GetComponentInChildren<Text>().text.StartsWith("Report witness record", StringComparison.Ordinal));
            CaseReportPage Page(string id, string prompt, string slot) => new CaseReportPage
            {
                id = id, questions = new[] { new CaseReportQuestion
                {
                    id = id + "Question", prompt = prompt, slots = new[] { new CaseReportSlot
                    {
                        id = slot, alternatives = new[] { new CaseReportAnswer
                        {
                            entityId = evidence.Id, fields = new[] { new CaseReportField { code = "description" } }
                        } }
                    } }
                } }
            };
        }

        [Test]
        public void ApprovingADispatchNavigatesToKernelAndStartsTheTitleBeforeTheBriefingLine()
        {
            runtime.RegisterMail(new StoryMail { id = "dispatch", mailbox = Mailbox.Kernel, requiresAcceptance = true,
                acceptLabel = "승인", pageOnAccept = "kernel" });
            runtime.RegisterTerminalConversation(new TerminalConversationDefinition { id = "first-case", requiredMailAccepted = "dispatch",
                introductionTitle = "Case.1", introductionSubtitle = "Victor Hale 실종 사건", speaker = "Maggie", useSpeakerPrompt = true,
                contactId = "client", stayConnected = true,
                steps = new[] { new TerminalConversationStep { id = "report", lines = new[] { new TerminalDialogueLine { text = "실종 신고입니다." } } } } });
            terminal.SetInteractionEnabled(true);
            host.ShowPage("mail");
            var page = host.CurrentPage.GetComponent<MailMonitorPage>();
            Button approval = Field<Button>(page, "accept");
            Assert.That(approval.GetComponentInChildren<Text>().text, Is.EqualTo("승인"));
            approval.onClick.Invoke();
            Assert.That(runtime.IsMailAccepted("dispatch"), Is.True);
            Assert.That(host.CurrentPage.Id, Is.EqualTo("kernel"));
            Assert.That(input.interactable, Is.False);
            Assert.That(runtime.TerminalIntroductionTitle, Is.EqualTo("Case.1"));
            Assert.That(runtime.TerminalConversationTranscript(), Is.Empty);
            runtime.CompleteTerminalIntroduction("first-case");
            runtime.AdvanceTerminalConversation(1000);
            Assert.That(runtime.TerminalConversationTranscript(), Is.EqualTo("Maggie> 실종 신고입니다."));
            Invoke(terminal, "LateUpdate");
            Assert.That(input.interactable, Is.True);
            Transform panel = host.CurrentPage.transform.Find("TerminalContact");
            Assert.That(panel.Find("ContactStatus").GetComponent<Text>().text, Is.EqualTo("연결됨"));
            Button hangUp = panel.Find("ContactAction").GetComponent<Button>();
            Assert.That(hangUp.interactable, Is.True);
            hangUp.onClick.Invoke();
            Assert.That(runtime.TerminalConsolePageKey, Is.EqualTo(KernelRuntime.GeneralConsolePage));
            Assert.That(runtime.TerminalConsoleTranscript().Content.Spans.Select(s => s.Id), Does.Contain("client"));
        }
        [Test]
        public void TerminalIconsHaveNonInteractiveQuadMeshesAndFollowTheMonitorCurve()
        {
            MethodInfo populate = typeof(ConsoleGlyph).GetMethod("OnPopulateMesh", BindingFlags.NonPublic | BindingFlags.Instance,
                null, new[] { typeof(VertexHelper) }, null);
            Assert.That(populate, Is.Not.Null);
            foreach (ConsoleSymbol symbol in Enum.GetValues(typeof(ConsoleSymbol)))
            {
                var icon = ConsoleGlyph.Add(root.transform, symbol, Vector2.zero, 32, Color.white);
                Assert.That(icon.raycastTarget, Is.False);
                Assert.That(icon.GetComponent<CanvasRenderer>(), Is.Not.Null);
                Assert.That(icon.GetComponent<CrtMeshEffect>(), Is.Not.Null);
                using var mesh = new VertexHelper();
                populate.Invoke(icon, new object[] { mesh });
                Assert.That(mesh.currentVertCount, Is.GreaterThan(0), symbol.ToString());
                Assert.That(mesh.currentVertCount % 4, Is.Zero);
                Assert.That(mesh.currentIndexCount, Is.EqualTo(mesh.currentVertCount / 4 * 6));
                UIVertex vertex = default;
                for (int i = 0; i < mesh.currentVertCount; i++)
                {
                    mesh.PopulateUIVertex(ref vertex, i);
                    Assert.That(vertex.position.x, Is.InRange(0f, 32f));
                    Assert.That(vertex.position.y, Is.InRange(-32f, 0f));
                }
            }
        }

        [TestCase(true, 5)]
        [TestCase(false, 7)]
        public void SystemArtLeavesEveryMenuActionReachableAndClearsForSettings(bool title, int count)
        {
            var menu = SystemMenu(new SystemMenuActions
            {
                Load = _ => { },
                ReadSaves = () => new[] { new SystemSaveInfo { Id = "slot-2", Occupied = true, Available = true, Day = 3, GameTime = "12:45" } }
            });
            menu.Show(title);
            var content = Field<RectTransform>(menu, "content");
            var art = content.Find("NightOffice").GetComponent<RawImage>();
            Assert.That(art.texture, Is.Not.Null);
            Assert.That(art.raycastTarget, Is.False);
            Assert.That(art.GetComponent<CrtMeshEffect>(), Is.Not.Null);
            var buttons = content.GetComponentsInChildren<Button>();
            Assert.That(buttons.Length, Is.EqualTo(count));
            float bottom = 0;
            foreach (var button in buttons)
            {
                Assert.That(button.image, Is.InstanceOf<ConsoleSurface>());
                Assert.That(button.GetComponentInChildren<ConsoleGlyph>(), Is.Not.Null);
                var rect = (RectTransform)button.transform;
                Assert.That(rect.anchoredPosition.x + rect.rect.width, Is.LessThan(art.rectTransform.anchoredPosition.x));
                Assert.That(-rect.anchoredPosition.y, Is.GreaterThanOrEqualTo(bottom));
                bottom = -rect.anchoredPosition.y + rect.rect.height;
            }
            Assert.That(bottom, Is.LessThanOrEqualTo(content.rect.height));
            if (title) Assert.That(Field<Text>(menu, "message").text, Does.Contain("슬롯 2").And.Contain("12:45"));
            MenuButton(menu, "설정").onClick.Invoke();
            Assert.That(content.GetComponentsInChildren<RawImage>(), Is.Empty);
        }

        [Test]
        public void HomeCountsUnreadMailWithoutOpeningItAndKeepsNavigationTitlesIntact()
        {
            var home = host.CurrentPage.GetComponent<HomeMonitorPage>();
            runtime.RegisterMail(new StoryMail { id = "preview", mailbox = Mailbox.Kernel, subject = "비공개 제목" });
            Invoke(home, "RefreshStatus");
            var card = home.GetComponentsInChildren<Button>().Single(b => b.name == "메일");
            int count = runtime.UnreadMailCount(Mailbox.Clinic) + runtime.UnreadMailCount(Mailbox.Kernel);
            Assert.That(runtime.IsMailRead("preview"), Is.False);
            Assert.That(card.GetComponentInChildren<Text>().text, Is.EqualTo("메일"));
            Assert.That(card.GetComponentsInChildren<Text>().Select(t => t.text), Does.Contain($"읽지 않은 메일 {count}통"));
            Assert.That(card.GetComponentsInChildren<Text>().Select(t => t.text), Does.Not.Contain("비공개 제목"));
            Assert.That(Field<Button>(host, "back").image.rectTransform.rect.width, Is.GreaterThanOrEqualTo(44));
            Assert.That(Field<Button>(host, "forward").image.rectTransform.rect.width, Is.GreaterThanOrEqualTo(44));
        }

        [TestCase(1, 48)]
        [TestCase(2, 96)]
        [TestCase(5, 144)]
        public void MailReservesOnlyVisibleRepliesAndKeepsScrollPositionOutsideTheBody(int count, int visibleHeight)
        {
            runtime.RegisterMail(new StoryMail
            {
                id = "responses", mailbox = Mailbox.Kernel, subject = "응답 테스트",
                body = string.Join("\n", Enumerable.Repeat("긴 본문", 70)),
                choices = Enumerable.Range(0, count).Select(i => new MailChoice { id = "answer" + i, label = "답변 " + i }).ToArray()
            });
            terminal.SetInteractionEnabled(true);
            host.ShowPage("mail");
            var page = host.CurrentPage.GetComponent<MailMonitorPage>();
            Assert.That(page.ShowMessage("responses"), Is.True);
            var choices = Field<RectTransform>(page, "choiceList");
            var replies = (RectTransform)choices.parent;
            var scroll = Field<ScrollRect>(page, "bodyScroll");
            Assert.That(replies.rect.height, Is.EqualTo(visibleHeight));
            Assert.That(choices.rect.height, Is.EqualTo(count * 48));
            Assert.That(-scroll.viewport.anchoredPosition.y + scroll.viewport.rect.height, Is.LessThan(-replies.anchoredPosition.y));
            Canvas.ForceUpdateCanvases();
            var indicator = (RectTransform)scroll.viewport.Find("ScrollPosition");
            scroll.onValueChanged.Invoke(Vector2.one);
            Assert.That(indicator.gameObject.activeSelf, Is.True);
            Assert.That(indicator.GetComponent<Image>().raycastTarget, Is.False);
            Assert.That(indicator.anchoredPosition.y, Is.Zero.Within(0.01f));
            scroll.onValueChanged.Invoke(Vector2.zero);
            Assert.That(-indicator.anchoredPosition.y + indicator.rect.height, Is.EqualTo(scroll.viewport.rect.height).Within(0.01f));
            scroll.content.sizeDelta = new Vector2(scroll.content.sizeDelta.x, 12);
            scroll.onValueChanged.Invoke(Vector2.one);
            Assert.That(indicator.gameObject.activeSelf, Is.False);
        }

        private static void WithEventSystem(Action<EventSystem> check)
        {
            EventSystem previous = EventSystem.current; var root = new GameObject("Page navigation events", typeof(EventSystem));
            try { EventSystem.current = root.GetComponent<EventSystem>(); check(EventSystem.current); }
            finally { Object.DestroyImmediate(root); EventSystem.current = previous; }
        }
        private static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);
        private static void SetField(object owner, string name, object value) => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(owner, value);
        private static void Invoke(object owner, string name, params object[] arguments) => owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(owner, arguments);
    }
}
#endif
