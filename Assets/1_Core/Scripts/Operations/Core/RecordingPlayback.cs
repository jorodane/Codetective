using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    public enum RecordingPart { Speech, Sound, Silence }

    // Authored data. Speaker references stay out of observations and the player-facing transcript.
    [Serializable]
    public sealed class RecordingSegment
    {
        public RecordingPart kind;
        public double seconds = 3;
        public string speakerId = "", voiceTag = "";
        public string text = "", textKey = "";
        // Peak envelope, sampled uniformly within this segment (0 = quiet, 9 = full scale).
        public string peaks = "";

        internal RecordingSegment Copy() => (RecordingSegment)MemberwiseClone();

        public string Envelope() => Envelope(text);

        internal string Envelope(string transcript)
        {
            if (kind == RecordingPart.Silence) return "0";
            if (!string.IsNullOrEmpty(peaks)) return peaks;
            // A schematic waveform for scripts without a source clip. Never synthesize sound.
            if (kind == RecordingPart.Sound) return "06354124210";
            string[] pulses = { "14532", "2541", "36853", "25742", "1431" };
            return string.Concat((transcript ?? "").Select(c => char.IsWhiteSpace(c) || char.IsPunctuation(c)
                ? "00" : pulses[c % pulses.Length]));
        }
    }

    [Serializable]
    public sealed class VoiceAlias
    {
        public string key, name;
    }

    public sealed class RecordingLine
    {
        public double Start { get; }
        public double End { get; }
        public string Text { get; }
        public string Feature { get; }
        public string Alias { get; internal set; }
        public string Label => string.IsNullOrEmpty(Alias) ? Feature : Alias;
        public bool HasVoice => VoiceKey != null;
        internal string VoiceKey { get; }
        public string Peaks { get; }
        public FieldSoundOrigin Origin { get; internal set; }
        public bool SignalLost { get; internal set; }

        internal RecordingLine(RecordingSegment source, double start, string text, string feature, string key, string alias)
        {
            Start = start; End = start + source.seconds;
            Text = text; Feature = feature; VoiceKey = key; Alias = alias;
            Peaks = source.Envelope(text);
        }

        public float Peak(double seconds)
        {
            if (Peaks.Length == 0) return 0;
            int index = (int)((seconds - Start) / (End - Start) * Peaks.Length);
            return (Peaks[Math.Max(0, Math.Min(Peaks.Length - 1, index))] - '0') / 9f;
        }
    }

    // This is a silent clock. Playback is advanced by the visible terminal (or editor preview), never by world time.
    public sealed class RecordingPlayback
    {
        public string Id { get; }
        public string Title { get; }
        public IReadOnlyList<RecordingLine> Lines { get; }
        public int Index { get; private set; }
        public RecordingLine Current => Lines[Index];
        public double Position { get; private set; }
        public double Duration => Lines[Lines.Count - 1].End;
        public bool Playing { get; private set; }

        internal RecordingPlayback(string id, string title, RecordingLine[] lines)
        {
            Id = id; Title = title; Lines = lines;
        }

        public static int Tenths(double seconds) => (int)(seconds * 10 + 1e-7);
        public static string Clock(double seconds)
        {
            int tenths = Tenths(seconds);
            return $"{tenths / 600:00}:{tenths / 10 % 60:00}.{tenths % 10}";
        }

        public int IndexAt(double seconds)
        {
            int left = 0, right = Lines.Count - 1;
            while (left < right)
            {
                int mid = (left + right) / 2;
                if (seconds + 1e-9 < Lines[mid].End) right = mid;
                else left = mid + 1;
            }
            return left;
        }

        public void Select(int index)
        {
            Playing = false;
            Index = Math.Max(0, Math.Min(index, Lines.Count - 1));
            Position = Current.Start;
        }

        public void First() => Select(0);
        public void Previous() => Select(Index - 1);
        public void Next() => Select(Index + 1);
        public void End() { Select(Lines.Count - 1); Position = Duration; }
        public void Pause() => Playing = false;
        public void Toggle()
        {
            if (Position >= Duration) First();
            Playing = !Playing;
        }

        public void Advance(double seconds)
        {
            if (!Playing || !(seconds > 0) || double.IsInfinity(seconds)) return;
            Position += seconds;
            if (Position + 1e-9 >= Duration) Position = Duration;
            Index = IndexAt(Position);
            if (Position >= Duration) Pause();
        }
    }

    public sealed partial class KernelRuntime
    {
        public const int VoiceAliasLimit = 24;
        private readonly Dictionary<string, RecordingSegment[]> recordings = new Dictionary<string, RecordingSegment[]>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> voiceAliases = new Dictionary<string, string>(StringComparer.Ordinal);
        public RecordingPlayback ActiveRecording { get; private set; }

        public void RegisterRecording(string id, RecordingSegment[] segments)
        {
            if (Entity(id)?.Schema.IsA(Schemas.Require("Recording")) != true)
                throw new CommandException("녹취 자료를 선택하세요. " + id);
            if (segments == null || segments.Length == 0)
                throw new CommandException("녹취 자료에 구간을 추가하세요. " + id);
            double total = 0;
            for (int i = 0; i < segments.Length; i++)
            {
                RecordingSegment s = segments[i];
                ValidateRecordingSegment(s, id + " / " + (i + 1) + "구간");
                total += s.seconds;
                if (total > TimeSpan.FromDays(1).TotalSeconds)
                    throw new CommandException("녹취 길이를 확인하세요. " + id);
            }
            recordings.Add(id, segments.Select(s => s.Copy()).ToArray());
        }

        private void ValidateRecordingSegment(RecordingSegment s, string where)
        {
            if (s == null || !Enum.IsDefined(typeof(RecordingPart), s.kind) || !(s.seconds >= 0.1) ||
                s.seconds > TimeSpan.FromDays(1).TotalSeconds)
                throw new CommandException("녹취 구간과 길이를 확인하세요. " + where);
            if (s.kind != RecordingPart.Silence && string.IsNullOrWhiteSpace(s.text) && string.IsNullOrWhiteSpace(s.textKey))
                throw new CommandException("대사 또는 소리 설명을 입력하세요. " + where);
            if (s.kind == RecordingPart.Speech && !string.IsNullOrEmpty(s.speakerId) && Entity(s.speakerId)?.Schema.IsA(Schemas.Require("Person")) != true)
                throw new CommandException("녹취 화자로 인물을 선택하세요. " + where);
            if (s.peaks?.Any(c => c < '0' || c > '9') == true)
                throw new CommandException("파형은 0~9의 높이로 입력하세요. " + where);
        }

        private RecordingLine ReadRecordingLine(RecordingSegment s, string trackId, int i, double start)
        {
            bool ko = Language == CommandLocale.Korean;
            string text = ObjectReferenceText.PlainText(Text(s.textKey, s.text));
            string key = null, alias = "", feature;
            if (s.kind == RecordingPart.Speech)
            {
                // A local tag can group unknown voices or keep a disguised voice separate.
                Entity speaker = string.IsNullOrEmpty(s.speakerId) ? null : Entity(s.speakerId);
                key = !string.IsNullOrWhiteSpace(s.voiceTag) ? "group:" + trackId + ":" + s.voiceTag.Trim() :
                    speaker == null ? "line:" + trackId + ":" + i : "person:" + speaker.Id;
                if (voiceAliases.TryGetValue(key, out string note)) alias = note;
                Datum voice = speaker?.GetValue("voice");
                feature = voice?.kind == DataKind.Text ? ObjectReferenceText.PlainText(Text(voice.textKey, voice.text)) : "";
                if (string.IsNullOrWhiteSpace(feature)) feature = ko ? "알 수 없는 목소리" : "Unknown voice";
            }
            else if (s.kind == RecordingPart.Sound) feature = ko ? "주변음" : "Ambient sound";
            else { feature = ko ? "무음" : "Silence"; text = "…"; }
            return new RecordingLine(s, start, text, feature, key, alias);
        }

        public bool CanReviewRecording(string id) => id != null && recordings.ContainsKey(id) && !IsIdentityOnly(id) && CanLinkObject(id);
        public void CloseRecording()
        {
            ActiveRecording?.Pause();
            ActiveRecording = null;
        }

        internal Datum OpenRecording(Entity target)
        {
            CheckEntityAccess(target);
            if (!CanReviewRecording(target.Id)) throw new CommandException("녹취 원본을 아직 입수하지 못했습니다.");
            bool ko = Language == CommandLocale.Korean;
            var playback = CreateRecordingPlayback(target.Id, KnownName(target.Id), recordings[target.Id]);
            ClosePhoto();
            CloseInspection();
            CloseRecording();
            ActiveRecording = playback;
            ActiveRecording.Toggle();
            return Datum.Text((ko ? "녹취 열람 · " : "Recording · ") + ActiveRecording.Title);
        }

        // Build a detached, paused timeline for both the game and a draft supplied by the case editor.
        public RecordingPlayback CreateRecordingPlayback(string id, string title, RecordingSegment[] track)
        {
            if (track == null || track.Length == 0) throw new CommandException("녹취 자료에 구간을 추가하세요.");
            var lines = new RecordingLine[track.Length];
            double start = 0;
            for (int i = 0; i < track.Length; i++)
            {
                if (track[i] == null || !(track[i].seconds >= 0.1 && start + track[i].seconds <= 86400))
                    throw new CommandException("녹취 구간과 길이를 확인하세요.");
                lines[i] = ReadRecordingLine(track[i], id, i, start);
                start = lines[i].End;
            }
            return new RecordingPlayback(id, title, lines);
        }

        public bool NameRecordingVoice(string name)
        {
            RecordingPlayback view = ActiveRecording;
            if (view == null || !view.Current.HasVoice || !CanReviewRecording(view.Id)) return false;
            name = (name ?? "").Trim();
            if (name.Length > VoiceAliasLimit || name.Any(char.IsControl)) return false;
            string key = view.Current.VoiceKey;
            if (name == view.Current.Alias) return true;
            if (name.Length == 0) voiceAliases.Remove(key);
            else voiceAliases[key] = name;
            foreach (RecordingLine line in view.Lines)
                if (line.VoiceKey == key) line.Alias = name;
            Revision++;
            NarrativeUpdated();
            return true;
        }
    }
}
