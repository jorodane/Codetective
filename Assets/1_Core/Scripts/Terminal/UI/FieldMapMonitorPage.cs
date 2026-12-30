using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    [DisallowMultipleComponent, RequireComponent(typeof(MonitorPage))]
    public sealed partial class FieldMapMonitorPage : MonoBehaviour, IMonitorPageContent
    {
        private const int UnitHeight = 96;

        private sealed class Unit
        {
            public Button Name, Move;
            public Text Position, Status, NameLabel, MoveLabel, Count;
            public Text[] ItemLabels;
            public RectTransform Items;
            public string[] Inventory;
        }

        private KernelRuntime runtime;
        private MonitorPageHost host;
        private TerminalController terminal;
        private Font font;
        private FieldMapDisplay display;
        private Text heading, zoom, clock, detail, hint;
        private Button previous, next;
        private RectTransform roster;
        private readonly Dictionary<string, Unit> units = new Dictionary<string, Unit>();
        private string[] sectors = Array.Empty<string>();
        private string sector, moving, notice;
        private int revision = -1;
        private float nextRefresh;
        private bool dim;
        private bool Interactive => isActiveAndEnabled && host.CurrentPage == GetComponent<MonitorPage>() && terminal.InteractionEnabled;

        public void Initialize(KernelRuntime value, Font typeface)
        {
            runtime = value; font = typeface;
            host = GetComponentInParent<MonitorPageHost>();
            terminal = host.GetComponent<TerminalController>();
            if (display == null) Build();
            ResetReceiver();
            sector = moving = notice = null;
            sectors = Array.Empty<string>();
            display.RoomsOnly = false;
            display.ResetView();
            units.Clear();
            MonitorWidgets.ClearRows(roster);
            roster.anchoredPosition = Vector2.zero;
            foreach (var agent in runtime.Threads) AddUnit(agent.Id);
            roster.sizeDelta = new Vector2(316, units.Count * UnitHeight);
            Refresh();
        }

        private void OnEnable() { if (runtime != null && display != null) Refresh(); }

        private void OnDisable()
        {
            moving = notice = null;
            if (display == null) return;
            display.TraceSound(null);
            display.ClearHover();
            display.RoomsOnly = false;
        }

        private void Update()
        {
            if (runtime == null || display == null) return;
            // Sample on the dark edge of the pulse. A moving contact reappears at its
            // next reported position, never on a fabricated intermediate path.
            bool pulse = Time.unscaledTime % 0.9f < 0.16f;
            if (dim != pulse)
            {
                dim = pulse;
                if (dim && revision != runtime.Revision) Refresh();
                else display.SetBlink(dim);
            }
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.1f;
            RefreshWave();
            if (moving != null && runtime.Agent(moving)?.State != AgentState.Ready) SelectUnit(null);
            else { Status(); Describe(); }
        }

        private Text Label(float x, float y, float w, float h, int size)
        {
            Text t = MonitorWidgets.Label(transform, font, new Vector2(x, -y), new Vector2(w, h), "", size);
            t.alignment = TextAnchor.MiddleLeft;
            t.resizeTextForBestFit = true; t.resizeTextMinSize = 15; t.resizeTextMaxSize = size;
            return t;
        }

        private void Build()
        {
            previous = MonitorWidgets.Button(transform, font, new Vector2(22, -88), new Vector2(48, 44), "<", () => Switch(-1));
            heading = Label(76, 88, 195, 44, 25);
            heading.alignment = TextAnchor.MiddleCenter;
            heading.color = ConsoleSurface.Mint;
            MonitorWidgets.Rule(transform, 769, 88, 2, 597);
            next = MonitorWidgets.Button(transform, font, new Vector2(277, -88), new Vector2(48, 44), ">", () => Switch(1));
            MonitorWidgets.Caption(transform, font, new Vector2(342, -88), new Vector2(104, 44), "LIVE 실시간", 18, FieldMapDisplay.Signal);
            MonitorWidgets.Rule(transform, 447, 98, 2, 24);
            MonitorWidgets.Caption(transform, font, new Vector2(462, -88), new Vector2(84, 44), "D 기록", 18, FieldMapDisplay.Memory);
            MonitorWidgets.Button(transform, font, new Vector2(550, -88), new Vector2(54, 44), "-", () => display.Scale(0.8f));
            zoom = MonitorWidgets.Button(transform, font, new Vector2(610, -88), new Vector2(90, 44), "100%",
                () => display.ResetView()).GetComponentInChildren<Text>(true);
            MonitorWidgets.Button(transform, font, new Vector2(706, -88), new Vector2(54, 44), "+", () => display.Scale(1.25f));
            var scope = MonitorWidgets.Rect("FieldScope", transform, new Vector2(22, -146), new Vector2(738, 464));
            scope.gameObject.AddComponent<RectMask2D>();
            var surface = MonitorWidgets.Rect("FieldMap", scope, Vector2.zero, scope.sizeDelta);
            display = surface.gameObject.AddComponent<FieldMapDisplay>();
            surface.gameObject.AddComponent<CrtMeshEffect>();
            display.Bind(font);
            display.Click = SelectTarget;
            display.ThreadLabel = ThreadName;
            detail = Label(22, 618, 738, 34, 22);
            hint = Label(22, 656, 738, 31, 19);
            hint.color = new Color(0.48f, 0.74f, 0.59f);
            clock = Label(780, 88, 316, 44, 23);
            clock.color = ConsoleSurface.Mint;
            roster = MonitorWidgets.ScrollList("ThreadRoster", "Units", transform, new Vector2(780, -146), new Vector2(316, 3 * UnitHeight));
            BuildReceiver();
        }

        private string ThreadName(string id) => runtime.ObjectName(id);

        private void AddUnit(string id)
        {
            int y = units.Count * UnitHeight;
            var unit = new Unit();
            units.Add(id, unit);
            unit.Name = MonitorWidgets.Button(roster, font, new Vector2(0, -y), new Vector2(126, 34), ThreadName(id), () =>
            {
                if (Interactive) terminal.TryInsertObjectReference(id, ThreadName(id));
            });
            unit.Move = MonitorWidgets.Button(roster, font, new Vector2(242, -y), new Vector2(74, 34), "이동", () =>
            {
                if (Interactive) SelectUnit(moving == id ? null : id);
            });
            unit.NameLabel = unit.Name.GetComponentInChildren<Text>(true);
            unit.MoveLabel = unit.Move.GetComponentInChildren<Text>(true);
            unit.NameLabel.fontSize = unit.MoveLabel.fontSize = 19;
            ConsoleTypography.Fit(unit.NameLabel, 15);
            unit.Position = MonitorWidgets.Label(roster, font, new Vector2(6, -y - 36), new Vector2(305, 25), "", 20);
            unit.Position.resizeTextForBestFit = true;
            unit.Position.resizeTextMinSize = 14; unit.Position.resizeTextMaxSize = 20;
            unit.Status = MonitorWidgets.Label(roster, font, new Vector2(129, -y), new Vector2(110, 34), "", 17);
            unit.Status.alignment = TextAnchor.MiddleCenter;
            unit.Status.resizeTextForBestFit = true;
            unit.Status.resizeTextMinSize = 13; unit.Status.resizeTextMaxSize = 17;
            unit.Status.color = new Color(0.51f, 0.75f, 0.63f);
            unit.Count = MonitorWidgets.Label(roster, font, new Vector2(6, -y - 61), new Vector2(83, 30), "", 16);
            unit.Count.color = unit.Status.color;
            unit.Count.alignment = TextAnchor.MiddleLeft;
            unit.Items = MonitorWidgets.ScrollList("Inventory", "Items", roster, new Vector2(89, -y - 61), new Vector2(227, 31));
        }

        private void Status()
        {
            zoom.text = Mathf.RoundToInt(display.Zoom * 100) + "%";
            clock.text = "THREAD   /   " + runtime.ClockText;
            foreach (var agent in runtime.Threads)
            {
                Unit unit = units[agent.Id];
                bool ready = agent.State == AgentState.Ready;
                unit.Move.interactable = ready && sector != null;
                unit.Move.image.color = moving == agent.Id ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
                unit.MoveLabel.text = moving == agent.Id ? "취소" : "이동";
                unit.Position.text = runtime.ThreadPosition(agent);
                string state = ready ? "대기" : agent.IsTransferring ? "전달" : agent.State == AgentState.Waiting ? "중단" : agent.Travelling ? "이동" :
                    agent.State == AgentState.Executing ? "작업" : "통신 두절";
                string eta = agent.MinutesLeft > 0 ? "  " + agent.MinutesLeft.ToString("0.0") + "분" : "";
                unit.Status.text = state + eta;
                unit.Status.color = ready ? ConsoleSurface.Mint :
                    agent.State == AgentState.Executing ? ConsoleSurface.Paper : ConsoleSurface.Amber;
                unit.Count.text = "소지품 " + unit.Inventory.Length;
            }
        }

        private void Inventory(ThreadAgent agent)
        {
            Unit unit = units[agent.Id];
            unit.NameLabel.text = ThreadName(agent.Id);
            string[] items = runtime.ThreadInventory(agent.Id);
            if (unit.Inventory != null && items.SequenceEqual(unit.Inventory))
            {
                for (int i = 0; i < items.Length; i++)
                    unit.ItemLabels[i].text = runtime.FieldName(items[i]);
                return;
            }
            unit.Inventory = items;
            unit.ItemLabels = new Text[items.Length];
            MonitorWidgets.ClearRows(unit.Items);
            unit.Items.anchoredPosition = Vector2.zero;
            unit.Items.sizeDelta = new Vector2(227, Mathf.Max(31, items.Length * 33 - 2));
            for (int i = 0; i < items.Length; i++)
            {
                string id = items[i];
                var button = MonitorWidgets.Button(unit.Items, font, new Vector2(4, -i * 33), new Vector2(223, 31),
                    runtime.FieldName(id), () => { if (Interactive) terminal.TryInsertObjectReference(id, runtime.FieldName(id)); });
                Text title = unit.ItemLabels[i] = button.GetComponentInChildren<Text>(true);
                title.resizeTextForBestFit = true;
                title.resizeTextMinSize = 14; title.resizeTextMaxSize = 18;
                title.fontSize = 18; title.alignment = TextAnchor.MiddleLeft;
            }
        }

        private void Refresh()
        {
            var rooms = runtime.FieldMap();
            var available = rooms.Select(r => r.Sector).Distinct().ToArray();
            if (sector == null || !available.Contains(sector) || !Paused && available.Except(sectors).Any())
            {
                sector = available.LastOrDefault();
                display.ResetView();
            }
            sectors = available;
            revision = runtime.Revision;
            int index = Array.IndexOf(sectors, sector);
            heading.text = sector == null ? "현장 지도" : "현장  " + sector.ToUpperInvariant();
            previous.interactable = index > 0;
            next.interactable = index >= 0 && index < sectors.Length - 1;
            var visible = rooms.Where(r => r.Sector == sector).ToArray();
            display.Show(visible, dim);
            SetChannels(visible);
            foreach (var agent in runtime.Threads) Inventory(agent);
            Status();
            Describe();
        }

        private void Switch(int direction)
        {
            if (!Interactive) return;
            int target = Array.IndexOf(sectors, sector) + direction;
            if (target < 0 || target >= sectors.Length) return;
            sector = sectors[target]; notice = null;
            display.ResetView();
            Refresh();
        }

        public void FocusRoom(string id)
        {
            var room = runtime.FieldMap().FirstOrDefault(r => r.Id == id);
            if (room == null) return;
            sector = room.Sector; notice = room.Label;
            if (room.Live || room.HasSoundHistory) Tune(id, true);
            display.ResetView(id);
            Refresh();
        }

        private void SelectUnit(string id)
        {
            moving = id;
            display.RoomsOnly = id != null;
            notice = null;
            Status();
            Describe();
        }

        private void Describe()
        {
            if (DescribeSound()) return;
            var target = display.Hover;
            if (moving != null)
            {
                detail.text = ThreadName(moving) + "   /   이동할 장소를 선택하세요.";
                if (target.HasValue && target.Value.Kind == FieldMapDisplay.Symbol.Room)
                {
                    double cost = runtime.TravelMinutes(moving, target.Value.Id);
                    detail.text = ThreadName(moving) + "  >  " + target.Value.Label + "   /   " +
                        (cost < 0 ? "경로 미확인" : cost == 0 ? "현재 위치" : cost.ToString("0.0") + "분");
                }
                hint.text = "방 클릭으로 이동 지시   ·   취소로 명령 입력 모드 복귀";
                return;
            }
            detail.text = target.HasValue ? target.Value.Label + "   /   " + target.Value.Detail :
                notice ?? "점은 사람, 네모는 물건, T는 현장에 있는 Thread입니다.";
            hint.text = notice != null && target.HasValue ? notice :
                archive != null && !target.HasValue ? "파형에 마우스를 올려 소리 위치 확인    ·    클릭으로 고정" :
                "휠 확대 · 축소    드래그 이동    대상 클릭으로 명령창에 넣기";
        }

        private void SelectTarget(FieldMapDisplay.Target target)
        {
            if (!Interactive || string.IsNullOrEmpty(target.Id)) return;
            if (moving == null)
            {
                terminal.TryInsertObjectReference(target.Id, target.Label);
                return;
            }
            if (target.Kind != FieldMapDisplay.Symbol.Room) return;
            string source = CommandObjectReference.Write(moving) + ".move(" + CommandObjectReference.Write(target.Id) + ")";
            string shown = ThreadName(moving) + (runtime.Language == CommandLocale.Korean ? ".이동(" : ".move(") + target.Label + ")";
            var result = runtime.ExecuteLinkedInput(source, shown);
            SelectUnit(null);
            notice = result.Success ? shown : result.Message;
            Refresh();
        }
    }
}
