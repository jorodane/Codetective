using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    public sealed partial class FieldMapMonitorPage
    {
        private RecordingWaveform wave;
        private Text channelName, reception, range, pageNumber, pauseLabel;
        private Button priorChannel, nextChannel, older, newer, pause;
        private FieldRoomView[] channels = Array.Empty<FieldRoomView>();
        private string channel;
        private FieldSoundArchive archive;
        private RecordingPlayback soundPage;
        private int back, pin = -1;
        private readonly Dictionary<string, FieldSoundArchive> held = new Dictionary<string, FieldSoundArchive>();
        private bool Paused => held.Count > 0;
        private bool manualChannel;
        private double sampledAt = -1;
        private int sampledRevision = -1;

        private void BuildReceiver()
        {
            Button Control(string name, int x, int y, int width, string title, Action click)
            {
                var b = MonitorWidgets.Button(transform, font, new Vector2(x, -y), new Vector2(width, 38), title,
                    () => { if (Interactive) click(); });
                b.name = name;
                b.GetComponentInChildren<Text>(true).fontSize = 19;
                return b;
            }

            reception = Label(780, 442, 316, 30, 20);
            priorChannel = Control("PriorSoundRoom", 780, 476, 42, "<", () => ChangeChannel(-1));
            channelName = Label(825, 476, 226, 38, 21);
            channelName.alignment = TextAnchor.MiddleCenter;
            nextChannel = Control("NextSoundRoom", 1054, 476, 42, ">", () => ChangeChannel(1));
            var graph = MonitorWidgets.Rect("FieldWaveform", transform, new Vector2(780, -521), new Vector2(316, 85));
            wave = graph.gameObject.AddComponent<RecordingWaveform>();
            wave.HoverChanged = Describe;
            graph.gameObject.AddComponent<CrtMeshEffect>();
            range = Label(780, 610, 316, 30, 17);
            range.alignment = TextAnchor.MiddleCenter;
            range.color = hint.color;
            older = Control("OlderSounds", 780, 647, 46, "<", () => TurnPage(1));
            pageNumber = Label(828, 647, 80, 38, 17);
            pageNumber.alignment = TextAnchor.MiddleCenter;
            newer = Control("NewerSounds", 910, 647, 46, ">", () => TurnPage(-1));
            pause = Control("HoldSound", 964, 647, 132, "일시정지", ToggleHold);
            pauseLabel = pause.GetComponentInChildren<Text>(true);
        }

        private void ResetReceiver()
        {
            held.Clear();
            channels = Array.Empty<FieldRoomView>();
            Tune(null);
        }

        private void Tune(string id, bool manual = false)
        {
            manualChannel = manual;
            channel = id;
            archive = null; soundPage = null;
            pin = -1;
            sampledAt = -1; sampledRevision = -1;
            display.TraceSound(null);
            if (Paused && id != null) held.TryGetValue(id, out archive);
            back = Math.Min(back, archive?.MaxBack ?? 0);
            if (Paused) LoadPage();
        }

        private void SetChannels(FieldRoomView[] rooms)
        {
            channels = rooms.Where(r => Paused ? held.ContainsKey(r.Id) : r.Live || r.HasSoundHistory).ToArray();
            var current = channels.FirstOrDefault(r => r.Id == channel);
            if (current == null || !current.Live && !manualChannel && !Paused && channels.Any(r => r.Live))
                Tune((channels.FirstOrDefault(r => r.Live) ?? channels.FirstOrDefault())?.Id);
            RefreshWave(true);
        }

        private void ChangeChannel(int delta)
        {
            if (channels.Length < 2) return;
            int index = Array.FindIndex(channels, r => r.Id == channel);
            Tune(channels[(index + delta + channels.Length) % channels.Length].Id, true);
            RefreshWave(true);
            Describe();
        }

        private void Hold()
        {
            if (Paused) return;
            // Freeze all receivers together so the operator can compare two rooms
            // without shifting the time window or hearing a newly arriving signal.
            held[channel] = archive;
            var clock = channels.Any(r => r.Id == channel && r.Live) ? archive : null;
            foreach (var room in runtime.FieldMap())
                if (room.Id != channel && room.HasSoundHistory && runtime.FieldAudio(room.Id, clock) is FieldSoundArchive copy)
                    held[room.Id] = copy;
            channels = channels.Where(r => held.ContainsKey(r.Id)).ToArray();
        }

        private void ToggleHold()
        {
            if (Paused)
            {
                held.Clear();
                Tune(channel, manualChannel);
                Refresh();
                return;
            }
            if (archive == null) return;
            Hold();
            RefreshWave(true);
            Describe();
        }

        private void TurnPage(int delta)
        {
            if (archive == null || back + delta < 0 || back + delta > archive.MaxBack) return;
            Hold();
            back += delta;
            pin = -1;
            LoadPage();
            RefreshWave(true);
            Describe();
        }

        private void PinSound(int index)
        {
            if (!Interactive || soundPage == null || index < 0 || index >= soundPage.Lines.Count ||
                soundPage.Lines[index].Origin == null) return;
            Hold();
            pin = index == pin ? -1 : index;
            wave.Highlight(pin);
            if (pin >= 0)
            {
                soundPage.Select(pin);
                var origin = soundPage.Lines[pin].Origin;
                runtime.MarkFieldSound(origin);
                display.TraceSound(origin, true);
            }
            RefreshWave(true);
            Describe();
        }

        private void LoadPage()
        {
            soundPage = archive?.Page(back);
            wave.Bind(soundPage, PinSound);
        }

        private void RefreshWave(bool force = false)
        {
            var room = channels.FirstOrDefault(r => r.Id == channel);
            if (!force && (Paused || room == null || sampledRevision == runtime.Revision &&
                (!room.Live || sampledAt == runtime.Minute))) return;
            if (!Paused)
            {
                sampledRevision = runtime.Revision;
                sampledAt = runtime.Minute;
                archive = channel == null ? null : runtime.FieldAudio(channel);
                LoadPage();
            }

            bool live = room?.Live == true;
            channelName.text = room?.Label ?? "수신 가능한 현장 없음";
            priorChannel.interactable = nextChannel.interactable = channels.Length > 1;
            older.interactable = archive != null && back < archive.MaxBack;
            newer.interactable = back > 0;
            pause.interactable = Paused || archive != null && live;
            pauseLabel.text = Paused ? (live || room == null ? "실시간" : "최신 기록") :
                (live ? "일시정지" : "수신 종료");
            pageNumber.text = archive == null ? "-" : back == 0 ? "최근" : back + "쪽 전";
            bool marked = pin >= 0 && soundPage != null && pin < soundPage.Lines.Count &&
                          runtime.IsFieldSoundMarked(soundPage.Lines[pin].Origin);
            reception.text = "현장음   /   " + (marked ? "채록 완료" : Paused ? "일시정지" :
                live ? "LIVE" : archive != null ? "마지막 수신" : "대기");
            reception.color = Paused ? ConsoleSurface.Amber : live ? FieldMapDisplay.Signal : ConsoleSurface.Muted;
            if (archive == null) range.text = Paused ? "정지 시점에 수신 기록 없음" :
                live ? "현장음 수신 중" : "Thread를 현장에 보내세요.";
            else
            {
                double end = archive.PageEnd(back);
                range.text = FieldSoundArchive.Clock(end - FieldSoundArchive.PageSeconds) + "  -  " +
                    FieldSoundArchive.Time(end);
            }
        }

        private bool DescribeSound()
        {
            int index = wave.HoveredIndex >= 0 ? wave.HoveredIndex : pin;
            RecordingLine line = soundPage != null && index >= 0 && index < soundPage.Lines.Count &&
                                 moving == null ? soundPage.Lines[index] : null;
            display.TraceSound(line?.Origin);
            if (line == null) return false;
            FieldSoundOrigin point = line.Origin;
            double time = point?.Time ?? (archive.PageEnd(back) - FieldSoundArchive.PageSeconds + line.Start);
            detail.text = FieldSoundArchive.Clock(time) + "   /   " + channelName.text + "   /   " + line.Label;
            if (point != null) detail.text += "   X " + point.X.ToString("00") + "   Y " + point.Y.ToString("00");
            hint.text = line.SignalLost ? "이 구간에는 현장과 연결되지 않았습니다." :
                point == null ? "이 구간에는 소리가 없었습니다." : line.Text;
            if (point?.CanMark == true && index != pin)
                hint.text += runtime.IsFieldSoundMarked(point) ? "  [채록됨]" : "  [클릭해 채록]";
            return true;
        }
    }
}
