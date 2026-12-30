using Codetective.Presentation;
using System;
using Codetective.Operations;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    /// <summary>Silent tape review. No clip or audio output lives on the terminal.</summary>
    public sealed class TerminalRecordingView : MonoBehaviour
    {
        private KernelRuntime runtime;
        private RecordingPlayback track;
        private RecordingLine shown;
        private RecordingWaveform wave;
        private RectTransform cursor, trail;
        private Text title, muted, time, position, range, speaker, transcript, note, hint;
        private MonitorNoteInput alias;
        private Button first, previous, play, next, end, close, apply, reset;
        private int lastTick = -1;
        private bool ko, lastPlaying;

        internal static TerminalRecordingView Create(Transform parent, Font font, Action onClose)
        {
            var root = MonitorWidgets.Rect("RecordingReview", parent, new Vector2(18, -78), new Vector2(1084, 610));
            root.gameObject.AddComponent<Image>().color = ConsoleSurface.Panel;
            root.gameObject.AddComponent<CrtMeshEffect>();
            var panel = root.gameObject.AddComponent<TerminalRecordingView>();
            panel.Build(root, font, onClose);
            return panel;
        }

        private void Build(RectTransform root, Font font, Action onClose)
        {
            Text Label(float x, float y, float w, float h, int size, TextAnchor align = TextAnchor.MiddleLeft)
            {
                var text = MonitorWidgets.Label(root, font, new Vector2(x, -y), new Vector2(w, h), "", size);
                text.alignment = align;
                text.resizeTextForBestFit = true;
                text.resizeTextMinSize = 16;
                text.resizeTextMaxSize = size;
                return text;
            }
            Button ButtonAt(int x, int y, int width, string label, Action pressed) =>
                MonitorWidgets.Button(root, font, new Vector2(x, -y), new Vector2(width, 48), label, pressed);
            RectTransform Rule(Transform parent, int x, int y, int w, int h, Color tint)
            {
                var rect = MonitorWidgets.Rect("Rule", parent, new Vector2(x, -y), new Vector2(w, h));
                var image = rect.gameObject.AddComponent<Image>();
                image.color = tint; image.raycastTarget = false;
                rect.gameObject.AddComponent<CrtMeshEffect>();
                return rect;
            }
            title = Label(20, 12, 610, 46, 26);
            title.color = ConsoleSurface.Mint;
            muted = Label(642, 12, 300, 46, 20, TextAnchor.MiddleRight);
            close = ButtonAt(964, 12, 100, "닫기", onClose);
            Rule(root, 20, 70, 1044, 2, MonitorWidgets.SelectedButtonColor);
            time = Label(20, 76, 285, 34, 22);
            position = Label(310, 76, 464, 34, 21, TextAnchor.MiddleCenter);
            range = Label(780, 76, 284, 34, 21, TextAnchor.MiddleRight);
            var graph = MonitorWidgets.Rect("Waveform", root, new Vector2(20, -116), new Vector2(1044, 126));
            wave = graph.gameObject.AddComponent<RecordingWaveform>();
            graph.gameObject.AddComponent<CrtMeshEffect>();
            trail = Rule(graph, 0, 0, 0, 126, new Color(.95f, .71f, .35f, .13f));
            cursor = Rule(graph, 0, 0, 3, 126, ConsoleSurface.Amber);
            first = ButtonAt(20, 254, 156, "처음", () => Move(track.First));
            previous = ButtonAt(184, 254, 200, "이전 구간", () => Move(track.Previous));
            play = ButtonAt(392, 254, 300, "재생", () => Move(track.Toggle));
            next = ButtonAt(700, 254, 200, "다음 구간", () => Move(track.Next));
            end = ButtonAt(908, 254, 156, "끝", () => Move(track.End));
            Rule(root, 20, 325, 4, 154, MonitorWidgets.SelectedButtonColor);
            speaker = Label(44, 318, 1010, 44, 26);
            speaker.color = ConsoleSurface.Amber;
            transcript = MonitorWidgets.ScrollText(root, font, new Vector2(44, -366), new Vector2(1020, 118));
            transcript.supportRichText = false;
            Rule(root, 20, 502, 1044, 2, MonitorWidgets.SelectedButtonColor);
            note = Label(20, 506, 1044, 34, 19);
            muted.color = note.color = ConsoleSurface.Muted;
            alias = MonitorWidgets.Input(root, font, new Vector2(20, -544), new Vector2(692, 48));
            alias.gameObject.name = "VoiceAlias";
            alias.lineType = InputField.LineType.SingleLine;
            alias.characterLimit = KernelRuntime.VoiceAliasLimit;
            alias.CanSubmitEmptyLine = () => true;
            alias.LineSubmitted += Save;
            alias.onValueChanged.AddListener(_ => track?.Pause());
            hint = MonitorWidgets.Label(alias.transform, font, new Vector2(12, -8), new Vector2(668, 32), "", 22);
            hint.color = ConsoleSurface.Muted;
            alias.placeholder = hint;
            apply = ButtonAt(720, 544, 170, "이름 적용", () => Save(alias.text));
            reset = ButtonAt(898, 544, 166, "원래대로", () => Save(""));
        }

        private static void Caption(Button button, string label) => button.GetComponentInChildren<Text>(true).text = label;

        internal void Show(KernelRuntime owner, float elapsed)
        {
            if (track != owner.ActiveRecording || !gameObject.activeSelf)
            {
                runtime = owner;
                track = owner.ActiveRecording;
                ko = runtime.Language == CommandLocale.Korean;
                title.text = (ko ? "녹취  /  " : "RECORDING  /  ") + track.Title;
                muted.text = ko ? "음성 출력 차단  ·  자막 재생" : "AUDIO OFF  /  CAPTIONS";
                hint.text = ko ? "이 목소리에 붙일 이름" : "Your name for this voice";
                Caption(first, ko ? "처음" : "First"); Caption(previous, ko ? "이전 구간" : "Previous");
                Caption(next, ko ? "다음 구간" : "Next"); Caption(end, ko ? "끝" : "End");
                Caption(close, ko ? "닫기" : "Close"); Caption(apply, ko ? "이름 적용" : "Apply");
                Caption(reset, ko ? "원래대로" : "Reset");
                wave.Bind(track, index => Move(() => track.Select(index)));
                transform.SetAsLastSibling();
                gameObject.SetActive(true);
                shown = null;
                lastTick = -1;
            }
            else if (alias.isFocused) track.Pause();
            else track.Advance(elapsed);
            Refresh();
        }

        private void Move(Action move)
        {
            alias.ReleaseFocus();
            move();
            Refresh();
        }

        private void Save(string value)
        {
            if (shown != track.Current || !runtime.NameRecordingVoice(value)) return;
            alias.ReleaseFocus();
            shown = null;
            Refresh();
        }

        private void Refresh()
        {
            RecordingLine line = track.Current;
            if (shown != line)
            {
                shown = line;
                wave.Highlight(track.Index);
                position.text = (ko ? "구간 " : "Segment ") + (track.Index + 1) + " / " + track.Lines.Count +
                    (ko ? "    ·    파형을 눌러 선택" : "    ·    Click waveform");
                range.text = RecordingPlayback.Clock(line.Start) + "  -  " + RecordingPlayback.Clock(line.End);
                speaker.text = line.Label + (string.IsNullOrEmpty(line.Alias) ? "" : "   /   " + line.Feature);
                transcript.text = line.Text;
                SignalSweep.Run(speaker.transform, .17f, false, true);
                var scroll = transcript.GetComponentInParent<ScrollRect>();
                scroll.StopMovement();
                transcript.rectTransform.anchoredPosition = Vector2.zero;
                alias.SetTextWithoutNotify(line.Alias);
                alias.gameObject.SetActive(line.HasVoice);
                apply.gameObject.SetActive(line.HasVoice);
                reset.gameObject.SetActive(line.HasVoice);
                reset.interactable = !string.IsNullOrEmpty(line.Alias);
                if (!line.HasVoice)
                    note.text = ko ? "대사 구간을 선택하면 목소리에 이름을 붙일 수 있습니다." : "Select a speech segment to label its voice.";
                else if (string.IsNullOrEmpty(line.Alias))
                    note.text = ko ? "이름을 붙이면 같은 목소리의 모든 구간에 표시됩니다." : "Your label follows this voice across recordings.";
                else
                    note.text = ko ? "파형 위의 밝은 선은 같은 이름을 붙인 구간입니다." : "The bright line marks segments with the same label.";
                previous.interactable = track.Index > 0;
                next.interactable = track.Index + 1 < track.Lines.Count;
            }
            bool playing = track.Playing;
            if (lastPlaying != playing || lastTick < 0)
            {
                lastPlaying = playing;
                Caption(play, playing ? (ko ? "일시정지" : "Pause") : (ko ? "재생" : "Play"));
                play.image.color = playing ? MonitorWidgets.SelectedButtonColor : MonitorWidgets.ButtonColor;
            }
            int tick = RecordingPlayback.Tenths(track.Position);
            if (tick != lastTick)
            {
                lastTick = tick;
                time.text = RecordingPlayback.Clock(track.Position) + "  /  " + RecordingPlayback.Clock(track.Duration);
            }
            first.interactable = track.Position > 0;
            end.interactable = track.Position < track.Duration;
            cursor.anchoredPosition = new Vector2((float)(track.Position / track.Duration) *
                (wave.rectTransform.rect.width - cursor.rect.width), 0);
            float x = cursor.anchoredPosition.x;
            float width = track.Playing ? Mathf.Min(x, 15 * PresentationMotion.Strength) : 0;
            trail.sizeDelta = new Vector2(width, 126);
            trail.anchoredPosition = new Vector2(x - width, 0);
        }

    }
}
