using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    [DisallowMultipleComponent, RequireComponent(typeof(MonitorPage))]
    public sealed class HomeMonitorPage : MonoBehaviour, IMonitorPageContent
    {
        private MonitorPageHost host;
        private KernelRuntime runtime;
        private Font font;
        private RectTransform menu;
        private Text date;
        private readonly Dictionary<string, Text> status = new Dictionary<string, Text>();
        private float nextRefresh;

        public void Initialize(KernelRuntime value, Font typeface)
        {
            host = GetComponentInParent<MonitorPageHost>(); font = typeface; runtime = value;
            if (menu == null)
            {
                MonitorWidgets.Caption(transform, font, new Vector2(28, -122), new Vector2(594, 68),
                    "업무를 선택하세요.", 38, ConsoleSurface.Paper);
                date = MonitorWidgets.Caption(transform, font, new Vector2(622, -122), new Vector2(470, 68),
                    "", 30, ConsoleSurface.Mint, TextAnchor.MiddleRight);
                menu = MonitorWidgets.Rect("HomeMenu", transform, new Vector2(28, -224), new Vector2(1064, 412));
            }
            RefreshMenu();
        }

        private void OnEnable() { if (menu != null) RefreshMenu(); }
        private void Update()
        {
            if (host == null || menu == null) return;
            if (status.Count != host.NavigationPages.Count) RefreshMenu();
            else if (Time.unscaledTime >= nextRefresh) RefreshStatus();
        }

        private void RefreshMenu()
        {
            IReadOnlyList<MonitorPage> pages = host.NavigationPages;
            if (pages.Count > 0 && status.Count != pages.Count)
            {
                MonitorWidgets.ClearRows(menu);
                status.Clear();
                int columns = Mathf.Min(3, pages.Count);
                int rows = (pages.Count + 2) / 3;
                float pitch = (menu.rect.width + 20) / columns;
                float height = (menu.rect.height + 16) / rows - 16;
                for (int i = 0; i < pages.Count; i++)
                {
                    MonitorPage page = pages[i]; string id = page.Id;
                    Button button = MonitorWidgets.Button(menu, font, new Vector2((i % columns) * pitch, -(i / columns) * (height + 16)),
                        new Vector2(pitch - 20, height), page.Title, () => host.ShowPage(id));
                    BuildCard(button, id, pitch - 20, height);
                }
            }
            RefreshStatus();
        }

        private void BuildCard(Button button, string id, float width, float height)
        {
            bool large = height >= 300;
            var title = button.GetComponentInChildren<Text>(true);
            title.rectTransform.anchoredPosition = large ? new Vector2(28, -154) : new Vector2(74, -14);
            title.rectTransform.sizeDelta = new Vector2(width - (large ? 56 : 98), large ? 56 : 44);
            title.fontSize = large ? 38 : 28;
            title.alignment = TextAnchor.MiddleLeft;
            ConsoleTypography.Fit(title, 20);
            ConsoleGlyph.Add(button.transform, MonitorWidgets.PageIcon(id), large ? new Vector2(28, -38) : new Vector2(22, -20),
                large ? 80 : 32, ConsoleSurface.Mint);
            if (height >= 180)
            {
                var info = MonitorWidgets.Caption(button.transform, font, new Vector2(large ? 28 : 22, large ? -218 : -59),
                    new Vector2(width - 48, large ? 78 : 66), Description(id), large ? 24 : 21, ConsoleSurface.Muted);
                info.lineSpacing = 1.22f;
            }
            int edge = large ? 28 : 22;
            MonitorWidgets.Rule(button.transform, edge, height - (large ? 88 : 60), width - edge * 2, 2);
            status[id] = MonitorWidgets.Caption(button.transform, font, new Vector2(edge, (large ? 70 : 52) - height),
                new Vector2(width - edge * 2, 44), "", 22, ConsoleSurface.Mint);
        }

        private void ShowStatus(string id, string text, bool attention = false)
        {
            if (!status.TryGetValue(id, out Text label)) return;
            label.text = text;
            label.color = attention ? ConsoleSurface.Amber : ConsoleSurface.Mint;
        }

        private void RefreshStatus()
        {
            nextRefresh = Time.unscaledTime + 0.5f;
            if (runtime == null)
            {
                date.text = "";
                foreach (var label in status.Values) label.text = "";
                return;
            }
            date.text = runtime.CurrentTime.Value.ToString("yyyy.MM.dd (ddd)   HH:mm", CultureInfo.GetCultureInfo("ko-KR"));
            int count = runtime.UnreadMailCount(Mailbox.Kernel) + runtime.UnreadMailCount(Mailbox.Clinic);
            ShowStatus("mail", count == 0 ? "새 메일 없음" : $"읽지 않은 메일 {count}통", count > 0);
            bool incoming = runtime.TerminalIncomingConnectionId != null;
            ShowStatus("kernel", incoming ? "연결 요청 수신" : runtime.ProgramRamKB > 0 ? $"분석 중  {runtime.ProgramPercent}%" :
                runtime.TerminalConversationActive ? "연결 중" : "명령 대기", incoming);
            if (runtime.CurrentAppointment != null) ShowStatus("clinic", "상담 중", true);
            else
            {
                // A booked consultation can be waiting for the briefing to end.
                // It still appears in the schedule before the visitor may enter.
                var next = runtime.DailyAppointments.FirstOrDefault(visit => visit.phase == VisitPhase.Waiting);
                ShowStatus("clinic", next == null ? "남은 예약 없음" : "다음 예약  " + KernelRuntime.TimeOfDay(next.startMinute));
            }
        }

        private static string Description(string id)
        {
            switch (id)
            {
                case "kernel": return "명령창 · 권한 목록\n자료실 · 지도";
                case "clinic": return "인물 목록 · 상담 일지\n스케쥴";
                case "mail": return "커널 메일 · 상담소 메일\n예약 문의";
                default: return "열기";
            }
        }
    }
}
