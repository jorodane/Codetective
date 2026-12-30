using System;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using UnityEditor;
using UnityEngine;

namespace Codetective.CaseEditor
{
    public sealed partial class CodeCaseWindow
    {
        private static readonly string[] RecordingParts = { "대사", "주변음", "무음" };
        private CaseObject editedRecording;
        private int segmentIndex;
        private double cutTime;

        private RecordingPlayback soundPreview;
        private double lastPlaybackTime;
        private Vector2 transcriptScroll;

        private void Update()
        {
            if (soundPreview?.Playing != true) return;
            double now = EditorApplication.timeSinceStartup;
            soundPreview.Advance(now - lastPlaybackTime);
            lastPlaybackTime = now;
            Repaint();
        }

        private void DrawRecordingWorkspace(CaseObject item, Rect area)
        {
            if (editedRecording != item) { editedRecording = item; segmentIndex = 0; cutTime = 0; transcriptScroll = Vector2.zero; }
            RecordingSegment[] segments = item.recording ?? Array.Empty<RecordingSegment>();
            if (segments.Length == 0)
            {
                EditorGUILayout.HelpBox("편집 화면 오른쪽의 녹취 구간 +로 첫 구간을 추가하거나 파형 추출에 음원을 놓으세요.", MessageType.Info);
                return;
            }
            if (soundPreview == null)
            {
                try { soundPreview = BranchPlan.PreviewRecording(item); }
                catch (CommandException error)
                {
                    EditorGUILayout.HelpBox(error.Message + " 오른쪽에서 구간을 편집하세요.", MessageType.Info);
                    return;
                }
                soundPreview.Select(segmentIndex);
            }
            var track = soundPreview;
            var lines = track.Lines;
            segmentIndex = Mathf.Clamp(segmentIndex, 0, lines.Count - 1);
            if (!materialPreview && segmentIndex != track.Index) track.Select(segmentIndex);
            var line = track.Current;
            float height = Mathf.Clamp(area.height * 0.42f, 62, 220);
            double cursor = materialPreview ? track.Position : cutTime;
            RecordingPreview.Draw(lines.Select(l => l.End).ToArray(), lines.Select(l => l.Peaks).ToArray(),
                track.Index, cursor, (index, time) =>
                {
                    track.Select(index);
                    SelectSegment(index);
                    if (!materialPreview) cutTime = time;
                    Repaint();
                }, height: height);
            if (materialPreview)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("처음")) track.First();
                    if (GUILayout.Button("이전")) track.Previous();
                    if (GUILayout.Button(track.Playing ? "일시정지" : "재생"))
                    {
                        lastPlaybackTime = EditorApplication.timeSinceStartup;
                        track.Toggle();
                    }
                    if (GUILayout.Button("다음")) track.Next();
                    if (GUILayout.Button("끝")) track.End();
                }
                EditorGUILayout.LabelField(RecordingPlayback.Clock(track.Position) + " / " + RecordingPlayback.Clock(track.Duration) +
                    "     " + track.Current.Label, EditorStyles.boldLabel);
                transcriptScroll = EditorGUILayout.BeginScrollView(transcriptScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);
                GUILayout.Label(track.Current.Text, EditorStyles.wordWrappedLabel, GUILayout.Width(Mathf.Max(80, area.width - 42)));
                EditorGUILayout.EndScrollView();
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(RecordingPlayback.Clock(line.Start) + " – " + RecordingPlayback.Clock(line.End), EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(cutTime - line.Start < 0.1 || line.End - cutTime < 0.1))
                    if (GUILayout.Button("여기서 나누기", EditorStyles.miniButton))
                    {
                        SplitRecording(item, segments[segmentIndex], cutTime - line.Start);
                        GUIUtility.ExitGUI();
                    }
            }
            transcriptScroll = EditorGUILayout.BeginScrollView(transcriptScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);
            using (new GUILayout.VerticalScope(GUILayout.Width(Mathf.Max(80, area.width - 42))))
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    string label = RecordingPlayback.Clock(lines[i].Start) + "    " + lines[i].Label + "    " + lines[i].Text;
                    if (GUILayout.Toggle(i == segmentIndex, label, WrappedButton, GUILayout.MinWidth(0)) && i != segmentIndex)
                        SelectSegment(i);
                }
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawRecording(CaseObject item)
        {
            RecordingSegment[] segments = item.recording ?? Array.Empty<RecordingSegment>();
            if (editedRecording != item) { editedRecording = item; segmentIndex = 0; cutTime = 0; }
            segmentIndex = Mathf.Clamp(segmentIndex, 0, Math.Max(0, segments.Length - 1));
            EditorGUILayout.Space(5);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("녹취 구간", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(segmentIndex == 0))
                    if (GUILayout.Button("<", EditorStyles.miniButton, GUILayout.Width(24))) SelectSegment(segmentIndex - 1);
                GUILayout.Label((segments.Length == 0 ? 0 : segmentIndex + 1) + " / " + segments.Length);
                using (new EditorGUI.DisabledScope(segmentIndex + 1 >= segments.Length))
                    if (GUILayout.Button(">", EditorStyles.miniButton, GUILayout.Width(24))) SelectSegment(segmentIndex + 1);
                if (GUILayout.Button("+", EditorStyles.miniButton, GUILayout.Width(24)))
                {
                    int after = Math.Min(segments.Length, segmentIndex + 1);
                    Change("Insert recording segment", () =>
                    {
                        var list = segments.ToList();
                        list.Insert(after, new RecordingSegment());
                        item.recording = list.ToArray();
                    });
                    SelectSegment(after);
                    return;
                }
                using (new EditorGUI.DisabledScope(segments.Length == 0))
                    if (GUILayout.Button("−", EditorStyles.miniButton, GUILayout.Width(24)))
                    {
                        Change("Remove recording segment", () => item.recording = segments.Where((_, i) => i != segmentIndex).ToArray());
                        SelectSegment(Math.Max(0, segmentIndex - 1));
                        return;
                    }
            }
            var clip = (AudioClip)EditorGUILayout.ObjectField(new GUIContent("파형 추출", "원본은 저장하지 않고 전체 구간의 파형만 가져옵니다."),
                null, typeof(AudioClip), false);
            if (clip != null) { Guard(() => ImportWaveform(item, segments, clip)); return; }
            if (segments.Length == 0)
            {
                EditorGUILayout.HelpBox("음원을 놓거나 +로 구간을 만드세요. 음원 없이도 대사에 맞춰 파형을 표시합니다.", MessageType.Info);
                return;
            }
            if (segments.Any(s => s == null || !(s.seconds >= 0.1 && s.seconds <= 86400)))
            {
                EditorGUILayout.HelpBox("구간 길이는 0.1초 이상, 전체 길이는 24시간 이내여야 합니다.", MessageType.Warning);
                if (GUILayout.Button("잘못된 구간을 3초로 복구"))
                    Change("Repair recording durations", () =>
                    {
                        for (int i = 0; i < segments.Length; i++)
                        {
                            segments[i] ??= new RecordingSegment();
                            if (!(segments[i].seconds >= 0.1 && segments[i].seconds <= 86400)) segments[i].seconds = 3;
                        }
                    });
                return;
            }
            if (materialView == MaterialView.Recording)
            {
                DrawSegmentFields(segments[segmentIndex]);
                return;
            }
            double end = 0;
            double[] ends = segments.Select(s => end += s.seconds).ToArray();
            RecordingPreview.Draw(ends, segments.Select(s => s.Envelope()).ToArray(), segmentIndex, cutTime,
                (index, time) => { SelectSegment(index); cutTime = time; Repaint(); });

            RecordingSegment segment = segments[segmentIndex];
            double start = segmentIndex == 0 ? 0 : ends[segmentIndex - 1];
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(RecordingPlayback.Clock(start) + " – " + RecordingPlayback.Clock(ends[segmentIndex]), EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(cutTime - start < 0.1 || ends[segmentIndex] - cutTime < 0.1))
                    if (GUILayout.Button("여기서 나누기", EditorStyles.miniButton))
                    {
                        SplitRecording(item, segment, cutTime - start);
                        return;
                    }
            }
            DrawSegmentFields(segment);
        }

        private void DrawSegmentFields(RecordingSegment segment, bool field = false)
        {
            double duration = EditorGUILayout.DelayedDoubleField(field ? "길이 (게임 내 초)" : "길이 (초)", segment.seconds);
            if (duration != segment.seconds && duration >= (field ? 1 : 0.1) && duration <= 86400)
                Change("Edit recording duration", () => segment.seconds = duration);
            int kind = EditorGUILayout.Popup("종류", (int)segment.kind, RecordingParts);
            if (kind != (int)segment.kind)
                Change("Set recording segment type", () =>
                {
                    segment.kind = (RecordingPart)kind;
                    if (segment.kind != RecordingPart.Speech) segment.speakerId = segment.voiceTag = "";
                });
            if (segment.kind == RecordingPart.Silence) return;
            if (segment.kind == RecordingPart.Speech)
            {
                DrawObjectPicker(segment.speakerId, "알 수 없는 목소리", new Parameter("", DataKind.Person),
                    actor => Change("Choose recording speaker", () => segment.speakerId = actor?.id ?? ""), fieldLabel: "화자");
                string tag = EditorGUILayout.TextField(new GUIContent("별도 목소리 그룹",
                    "비워 두면 같은 인물의 녹취에 이름을 공유합니다. 화자 미상 또는 변조된 목소리는 이 녹취 안에서만 같은 그룹끼리 공유합니다."), segment.voiceTag ?? "");
                if (tag != (segment.voiceTag ?? "")) Change("Edit voice group", () => segment.voiceTag = tag);
            }
            EditorGUILayout.LabelField(segment.kind == RecordingPart.Speech ? "대사" : "소리 설명");
            string text = EditorGUILayout.TextArea(segment.text ?? "", WrappedTextArea, GUILayout.MinHeight(42), GUILayout.MinWidth(0));
            if (text != (segment.text ?? "")) Change("Edit transcript", () => segment.text = text);
            string key = EditorGUILayout.TextField("번역 키", segment.textKey ?? "");
            if (key != (segment.textKey ?? "")) Change("Edit transcript key", () => segment.textKey = key);
            if ((segment.peaks?.Length ?? 0) > 256)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label("추출한 파형 · " + segment.peaks.Length + "점", EditorStyles.miniLabel);
                    if (GUILayout.Button("초기화", EditorStyles.miniButton, GUILayout.Width(60)))
                        Change("Clear waveform", () => segment.peaks = "");
                }
                return;
            }
            string levels = EditorGUILayout.DelayedTextField(new GUIContent("파형 (0~9)", "왼쪽부터 시간순으로 높이를 적습니다. 비워 두면 자동으로 만듭니다."), segment.peaks ?? "");
            if (levels != (segment.peaks ?? ""))
            {
                if (levels.All(c => c >= '0' && c <= '9')) Change("Set waveform envelope", () => segment.peaks = levels);
                else SetStatus("파형 높이는 0~9로 입력하세요.", MessageType.Warning);
            }
        }

        private void SelectSegment(int index)
        {
            GUI.FocusControl(null);
            segmentIndex = index;
            cutTime = 0;
        }

        private void SplitRecording(CaseObject item, RecordingSegment left, double offset)
        {
            Change("Split recording segment", () =>
            {
                string peaks = left.peaks ?? "";
                int cut = (int)Math.Round(peaks.Length * offset / left.seconds);
                var right = new RecordingSegment { kind = left.kind, seconds = left.seconds - offset, speakerId = left.speakerId,
                    voiceTag = left.voiceTag, peaks = peaks.Substring(cut) };
                left.seconds = offset;
                left.peaks = peaks.Substring(0, cut);
                var list = item.recording.ToList();
                list.Insert(segmentIndex + 1, right);
                item.recording = list.ToArray();
            });
            SelectSegment(segmentIndex + 1);
        }

        private void ImportWaveform(CaseObject item, RecordingSegment[] segments, AudioClip clip)
        {
            if (clip.samples <= 0 || clip.channels <= 0 || clip.frequency <= 0 || clip.loadType != AudioClipLoadType.DecompressOnLoad)
                throw new CommandException("Decompress On Load로 가져온 음원을 선택하세요.");
            double duration = (double)clip.samples / clip.frequency;
            if (duration < 0.1 || duration > 86400 || segments.Any(s => s == null || !(s.seconds >= 0.1 && s.seconds <= 86400)))
                throw new CommandException("음원과 구간 길이를 확인하세요.");
            if (segments.Length == 0) segments = new[] { new RecordingSegment { seconds = duration } };
            if (Math.Abs(segments.Sum(s => s.seconds) - duration) > 0.05)
                throw new CommandException($"음원은 {duration:0.00}초입니다. 전체 구간 길이를 맞춰 주세요.");

            // Read PCM in bounded chunks. Only the peak envelope enters the case file.
            int bins = Math.Min(100000, (int)Math.Ceiling(duration * 50));
            char[] peaks = new string('0', bins).ToCharArray();
            const int block = 8192;
            float[] frames = new float[block * clip.channels];
            for (int offset = 0; offset < clip.samples; offset += block)
            {
                int count = Math.Min(block, clip.samples - offset);
                if (count < block) frames = new float[count * clip.channels];
                if (!clip.GetData(frames, offset)) throw new CommandException("음원에서 파형을 읽을 수 없습니다.");
                for (int f = 0; f < count; f++)
                {
                    int bin = (int)((long)(offset + f) * bins / clip.samples);
                    for (int c = 0; c < clip.channels; c++)
                    {
                        float value = Mathf.Clamp01(Mathf.Abs(frames[f * clip.channels + c]));
                        char peak = (char)('0' + Mathf.RoundToInt(value * 9));
                        if (peak > peaks[bin]) peaks[bin] = peak;
                    }
                }
            }
            Change("Import waveform", () =>
            {
                double seconds = 0;
                int from = 0;
                foreach (RecordingSegment s in segments)
                {
                    seconds += s.seconds;
                    int to = Math.Min(bins, (int)Math.Round(seconds / duration * bins));
                    s.peaks = new string(peaks, from, to - from);
                    from = to;
                }
                item.recording = segments;
            });
            SelectSegment(0);
        }
    }

    internal static class RecordingPreview
    {
        public static void Draw(double[] ends, string[] peaks, int selected, double cursor, Action<int, double> click, Action<int> context = null, float height = 72)
        {
            Rect area = EditorGUILayout.GetControlRect(false, height, GUILayout.MinWidth(0));
            double total = ends[ends.Length - 1];
            float X(double time) => area.x + area.width * (float)(time / total);
            Event e = Event.current;
            if ((e.type == EventType.MouseDown && e.button == 0 || context != null && e.type == EventType.ContextClick) && area.Contains(e.mousePosition))
            {
                double time = total * (e.mousePosition.x - area.x) / area.width;
                int index = 0;
                while (index + 1 < ends.Length && time >= ends[index]) index++;
                if (e.type == EventType.ContextClick) context(index);
                else click(index, time);
                e.Use();
            }
            if (e.type != EventType.Repaint) return;
            EditorGUI.DrawRect(area, new Color(0.04f, 0.08f, 0.05f));
            float left = area.x;
            for (int i = 0; i < ends.Length; i++)
            {
                float right = X(ends[i]);
                if (selected == i) EditorGUI.DrawRect(new Rect(left, area.y, right - left, area.height), new Color(0.13f, 0.29f, 0.17f));
                EditorGUI.DrawRect(new Rect(left, area.y, 1, area.height), new Color(0.32f, 0.52f, 0.38f));
                string levels = peaks[i];
                for (float x = left + 2; x < right && levels.Length > 0; x += 3)
                {
                    int sample = Math.Min(levels.Length - 1, (int)((x - left) / (right - left) * levels.Length));
                    float h = Mathf.Clamp(levels[sample] - '0', 0, 9) * area.height / 24;
                    EditorGUI.DrawRect(new Rect(x, area.center.y - h, 2, h * 2 + 1), new Color(0.54f, 0.86f, 0.62f));
                }
                left = right;
            }
            if (cursor > 0 && cursor <= total)
                EditorGUI.DrawRect(new Rect(X(cursor) - 1, area.y, 2, area.height), Color.white);
        }
    }
}
