#if CODETECTIVE_VISUAL_CHECKS && !UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Codetective.Interaction;
using Codetective.Operations;
using Codetective.Terminal;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Codetective.Gameplay
{
    // Only compiled into the opt-in verification build. Survives the new-game scene reload.
    public sealed class VisualPlaythrough : MonoBehaviour
    {
        private const string Invitation = "government-intro", Onboarding = "kernel-onboarding";
        private string output, stage = "boot", failure;
        private float deadline;
        private bool quitting;
        private KernelGameController game;
        private TerminalController Terminal => game.Monitor.GetComponent<TerminalController>();
        private bool Stable => !game.IsViewTransitioning && !game.IsDateTransitioning && !game.IsVisitPresenting;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Launch()
        {
            string path = Environment.GetEnvironmentVariable("CODETECTIVE_VISUAL_OUT");
            if (string.IsNullOrEmpty(path)) return;
            var runner = new GameObject("VisualPlaythrough").AddComponent<VisualPlaythrough>();
            DontDestroyOnLoad(runner.gameObject);
            runner.output = path;
            runner.deadline = Time.realtimeSinceStartup + 90f;
            Application.logMessageReceived += runner.Observe;
        }

        private void Observe(string message, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                failure ??= message;
        }

        private void Update()
        {
            if (quitting || (failure == null && Time.realtimeSinceStartup < deadline)) return;
            quitting = true;
            StopAllCoroutines();
            Debug.LogError($"Visual check failed at {stage}. {failure ?? "Timed out"}");
            Application.Quit(1);
        }

        private void OnDestroy() => Application.logMessageReceived -= Observe;

        private WaitUntil Await(string name, Func<bool> ready)
        {
            stage = name;
            deadline = Time.realtimeSinceStartup + 60f;
            Debug.Log("Visual check waiting for " + name);
            return new WaitUntil(ready);
        }

        private IEnumerator Capture(string name)
        {
            stage = name;
            yield return new WaitForSecondsRealtime(.45f);
            yield return new WaitForEndOfFrame();
            Texture2D frame = ScreenCapture.CaptureScreenshotAsTexture();
            try { File.WriteAllBytes(Path.Combine(output, name + ".png"), frame.EncodeToPNG()); }
            finally { Destroy(frame); }
            Debug.Log("Visual check captured " + name);
        }

        private Button FindButton(string name) => game.Monitor.GetComponentsInChildren<Button>()
            .FirstOrDefault(b => b.name == name && b.isActiveAndEnabled && b.IsInteractable());

        private IEnumerator Click(string name)
        {
            yield return Await(name, () => Stable && Terminal.InteractionEnabled && FindButton(name) != null);
            FindButton(name).onClick.Invoke();
            yield return null;
        }

        private bool FindSession(bool playing)
        {
            if (game == null) game = FindFirstObjectByType<KernelGameController>();
            return game != null && game.IsSessionActive == playing && game.Monitor != null && Stable;
        }

        private IEnumerator Start()
        {
            string home = Environment.GetEnvironmentVariable("CODETECTIVE_VISUAL_HOME");
            if (string.IsNullOrEmpty(home) || !Path.GetFullPath(Application.persistentDataPath)
                    .StartsWith(Path.GetFullPath(home) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidOperationException("The check needs an isolated save directory.");
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new InvalidOperationException("The Player needs a graphics device.");
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            yield return Await("title", () => FindSession(false) && Terminal.InteractionEnabled && FindButton("처음부터") != null);
            var pipeline = GraphicsSettings.currentRenderPipeline;
            if (pipeline == null) throw new InvalidOperationException("No render pipeline asset is active.");
            string device = $"{Application.unityVersion} / {SystemInfo.graphicsDeviceType} / {SystemInfo.graphicsDeviceName} / {pipeline.name}";
            Debug.Log("Visual check " + device);
            foreach (string resource in new[] { "CrtDisplay", "RoomAtmosphere" })
            {
                var shader = Resources.Load<Shader>(resource);
                if (shader == null || !shader.isSupported)
                    throw new InvalidOperationException($"Missing or unsupported shader {resource}.");
            }
            yield return Capture("01-title");
            yield return Click("처음부터");
            yield return Await("slots", () => FindButton("Save_slot-1") != null);
            yield return Capture("02-slots");
            yield return Click("Save_slot-1");
            yield return Click("이 슬롯에서 시작");

            yield return Await("day one", () => FindSession(true) && game.Runtime.DayIntroSeen &&
                game.CurrentView == "overview" && game.Carry.CanManipulate);
            yield return Capture("03-room");
            if (!game.Carry.TryPickup(game.NewspaperDocument.Item))
                throw new InvalidOperationException("Could not pick up the newspaper.");
            yield return Capture("04-paper");
            game.Carry.RotateInspection(new Vector2(32, 7));
            yield return Capture("05-rotated");
            game.Carry.PutDown();

            KernelRuntime runtime = game.Runtime;
            yield return OpenEnvelope(Invitation, "06-notice");
            yield return Capture("07-mail");
            yield return Click("확인");
            yield return Await("incoming call", () => runtime.TerminalIncomingConnectionId == Onboarding);
            if (game.Monitor.CurrentPage?.Id != "kernel") game.Monitor.TryNavigate("kernel");
            yield return Await("kernel", () => game.Monitor.CurrentPage?.Id == "kernel" && FindButton("ContactAction") != null);
            yield return Capture("08-incoming");
            yield return Click("ContactAction");
            yield return Await("connected", () => runtime.TerminalConversationActive);
            yield return Briefing(runtime);

            yield return Capture("11-ended");
            yield return Click("ContactAction");
            yield return Await("leave connection", () => runtime.TerminalEndedConnectionId == null);
            var inspection = FindFirstObjectByType<InspectionController>();
            inspection.ReturnToOverview();
            yield return Await("visitor", () => Stable && game.CurrentView == "overview" &&
                runtime.CurrentAppointment?.phase == VisitPhase.Talking);
            yield return Capture("12-visitor");
            runtime.Reply();
            yield return Await("choices", () => runtime.CurrentConsultation?.ResponseCount > 0);
            yield return Capture("13-choices");
            if (!inspection.TryInspectView("counsel"))
                throw new InvalidOperationException("Could not enter consultation view.");
            yield return Await("consultation", () => Stable && game.CurrentView == "counsel");
            yield return Capture("14-consultation");
            runtime.ReplyToConsultationChoice(0);
            yield return Capture("15-reply");

            inspection.ReturnToOverview();
            yield return Await("return to desk", () => Stable && game.CurrentView == "overview");
            runtime.Reply();
            yield return OpenEnvelope("government-first-mission");
            yield return Capture("16-mission");
            yield return Click("확인");
            yield return Await("case intro", () => runtime.TerminalIntroductionTitle == "Case.1" &&
                FindFirstObjectByType<DayStartPresentation>()?.IsVisible == true);
            yield return new WaitForSecondsRealtime(.75f);
            yield return Capture("17-case");
            yield return Await("reporter", () => !runtime.TerminalInputLocked && runtime.TerminalLineInProgress);
            runtime.AdvanceTerminalConversation(1000);
            yield return Click("CommandAction");
            runtime.AdvanceTerminalConversation(1000);
            yield return Await("reporter links", () =>
            {
                if (!runtime.TerminalConversationActive || runtime.TerminalLineInProgress) return false;
                var spans = runtime.TerminalConsoleTranscript().Content.Spans;
                string caller = runtime.ContactForTerminalConversation(runtime.TerminalConversationId).ProfileId;
                return spans.Any(span => span.Id == caller && runtime.CanLinkObject(span.Id)) &&
                    spans.Any(span => span.Id != caller && runtime.Entity(span.Id)?.Kind == DataKind.Person &&
                        runtime.CanLinkObject(span.Id));
            });
            yield return Capture("18-reporter");

            if (failure != null || quitting) yield break;
            File.WriteAllText(Path.Combine(output, "complete.txt"), device);
            quitting = true;
            Application.Quit(0);
        }

        private IEnumerator OpenEnvelope(string id, string notice = null)
        {
            // The envelope is on the physical CRT before the console receives keyboard focus.
            yield return Await(id, () => Stable && FindButton("MailNotification") != null);
            if (notice != null) yield return Capture(notice);
            FindButton("MailNotification").onClick.Invoke();
            yield return Await("read " + id, () => Stable && game.CurrentView == "monitor" &&
                game.Monitor.CurrentPage?.Id == "mail" && game.Runtime.IsMailRead(id));
        }

        private IEnumerator Briefing(KernelRuntime runtime)
        {
            bool oath = false, command = false;
            for (int step = 0; step < 64 && runtime.TerminalConversationActive; step++)
            {
                yield return Await("briefing", () => Stable && !runtime.TerminalInputLocked);
                // Skip typewriter time, but let the actual Next/Send handlers advance the session.
                runtime.AdvanceTerminalConversation(1000);
                yield return null;
                if (!runtime.TerminalConversationActive) break;
                if (runtime.TerminalLineInProgress)
                {
                    yield return Click("CommandAction");
                    continue;
                }
                if (runtime.TerminalAwaitingAnswer && !oath)
                {
                    yield return Capture("09-oath");
                    oath = true;
                }
                var input = game.Monitor.GetComponentInChildren<TerminalInputField>();
                input.text = runtime.TerminalAwaitingAnswer ? "y" : runtime.TerminalExpectedCommand;
                if (!runtime.TerminalAwaitingAnswer && !command)
                {
                    yield return Capture("10-command");
                    command = true;
                }
                yield return Click("CommandAction");
            }
            if (!oath || !command || runtime.TerminalEndedConnectionId != Onboarding)
                throw new InvalidOperationException("The onboarding conversation did not finish as expected.");
        }
    }
}
#endif
