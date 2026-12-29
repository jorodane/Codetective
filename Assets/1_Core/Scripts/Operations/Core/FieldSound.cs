using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    // Room tracks start at 09:00. A segment's seconds are seconds on the case clock.
    [Serializable]
    public sealed class FieldSoundCue
    {
        public RecordingSegment segment = new RecordingSegment { kind = RecordingPart.Sound, seconds = 30 };
        public int x = 50, y = 50;
        public string sourceId = "", startTrigger = "", stopTrigger = "", pinTrigger = "";

        internal FieldSoundCue Copy()
        {
            var copy = (FieldSoundCue)MemberwiseClone();
            copy.segment = segment.Copy();
            return copy;
        }
    }

    // Stored separately from the current map. A historical point never resolves a
    // speaker or object back to a live entity, even when that entity is known.
    [Serializable]
    public sealed class FieldSoundSample
    {
        public string roomId, text, feature, peaks, voiceKey, pinTrigger;
        public RecordingPart kind;
        public double start, end, clipStart, duration;
        public int x, y;
        public bool person;
        internal FieldSoundSample Copy() => (FieldSoundSample)MemberwiseClone();
    }

    public sealed class FieldSoundOrigin
    {
        public string RoomId { get; }
        public double Time { get; }
        public int X { get; }
        public int Y { get; }
        public bool Person { get; }

        internal string PinTrigger { get; }
        public bool CanMark => !string.IsNullOrWhiteSpace(PinTrigger);

        internal FieldSoundOrigin(FieldSoundSample sample, double oldest)
        {
            // Page boundaries may split an intact recording. A late arrival, an early
            // departure or a frozen partial utterance must never count as the full cue.
            if (Math.Max(oldest, sample.start) <= sample.clipStart + FieldSoundArchive.Epsilon &&
                sample.end + FieldSoundArchive.Epsilon >= sample.clipStart + sample.duration)
                PinTrigger = sample.pinTrigger;
            RoomId = sample.roomId; Time = sample.start;
            X = sample.x; Y = sample.y; Person = sample.person;
        }
    }

    // A detached view. Pausing holds the same four windows even if the simulation
    // continues, the listener leaves, or the rolling buffer evicts an old sound.
    public sealed class FieldSoundArchive
    {
        public const int PageSeconds = 300;
        public const int PreviousPages = 3;
        internal const int RetainedSeconds = PageSeconds * (PreviousPages + 1);
        internal const double Epsilon = 0.000001;
        private readonly FieldSoundSample[] samples;
        private readonly Dictionary<string, string> labels;
        public string RoomId { get; }
        public double Head { get; }
        public int MaxBack { get; }

        internal FieldSoundArchive(string id, List<FieldSoundSample> history, Dictionary<string, string> aliases, double through)
        {
            RoomId = id;
            samples = history.TakeWhile(s => s.start < through).Select(s => s.Copy()).ToArray();
            var last = samples[samples.Length - 1];
            last.end = Math.Min(last.end, through);
            labels = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var s in samples)
                if (!string.IsNullOrEmpty(s.voiceKey) && aliases.TryGetValue(s.voiceKey, out var label)) labels[s.voiceKey] = label;
            Head = last.end;
            MaxBack = Math.Min(PreviousPages, (int)((Head - samples[0].start - Epsilon) / PageSeconds));
        }

        public static string Clock(double time) => $"D{(long)Math.Floor(time + Epsilon) / 86400 + 1:00}  {Time(time)}";

        public static string Time(double time)
        {
            long second = (long)Math.Floor(time + Epsilon);
            return $"{second / 3600 % 24:00}:{second / 60 % 60:00}:{second % 60:00}";
        }

        public double PageEnd(int back) => Head - Math.Max(0, Math.Min(MaxBack, back)) * PageSeconds;

        public RecordingPlayback Page(int back = 0)
        {
            double end = PageEnd(back), start = end - PageSeconds, cursor = start;
            var lines = new List<RecordingLine>();
            void Gap(double until)
            {
                if (until <= cursor + Epsilon) return;
                var empty = new RecordingSegment { kind = RecordingPart.Silence, seconds = until - cursor };
                lines.Add(new RecordingLine(empty, cursor - start, "", "수신 기록 없음", null, "") { SignalLost = true });
                cursor = until;
            }
            foreach (FieldSoundSample sample in samples)
            {
                if (sample.end <= start + Epsilon || sample.start >= end - Epsilon) continue;
                double from = Math.Max(start, sample.start), to = Math.Min(sample.end, end);
                Gap(from);
                if (sample.kind == RecordingPart.Silence)
                {
                    var silent = new RecordingSegment { kind = RecordingPart.Silence, seconds = to - from };
                    lines.Add(new RecordingLine(silent, from - start, "…", "무음", null, ""));
                }
                else
                {
                    // Joining partway through a sentence must not reveal the unheard
                    // beginning. Likewise the right edge contains no future words.
                    double Fraction(double t) => Math.Max(0, Math.Min(1, (t - sample.clipStart) / sample.duration));
                    double first = Fraction(from), last = Fraction(to);
                    string text = sample.text;
                    if (sample.kind == RecordingPart.Speech)
                    {
                        // A page break cuts the waveform, not the remembered sentence.
                        double heardFrom = Fraction(Math.Max(Head - RetainedSeconds, sample.start));
                        int a = (int)Math.Ceiling(heardFrom * text.Length - Epsilon);
                        int b = (int)Math.Floor(Fraction(sample.end) * text.Length + Epsilon);
                        if (a < text.Length && char.IsLowSurrogate(text[a])) a++;
                        if (b > 0 && char.IsHighSurrogate(text[b - 1])) b--;
                        text = b <= a ? "…" : (a > 0 ? "…" : "") + text.Substring(a, b - a) + (b < text.Length ? "…" : "");
                    }
                    int left = Math.Min(sample.peaks.Length - 1, (int)(first * sample.peaks.Length));
                    int right = Math.Max(left + 1, (int)Math.Ceiling(last * sample.peaks.Length - Epsilon));
                    var clip = new RecordingSegment { kind = sample.kind, seconds = to - from, peaks = sample.peaks.Substring(left, right - left) };
                    labels.TryGetValue(sample.voiceKey ?? "", out string alias);
                    string voice = sample.kind == RecordingPart.Speech ? sample.voiceKey : null;
                    lines.Add(new RecordingLine(clip, from - start, text, sample.feature, voice, alias ?? "")
                        { Origin = new FieldSoundOrigin(sample, Head - RetainedSeconds) });
                }
                cursor = to;
            }
            Gap(end);
            return new RecordingPlayback(RoomId, "현장음", lines.ToArray());
        }
    }

    public sealed partial class KernelRuntime
    {
        private readonly Dictionary<string, List<FieldSoundSample>> fieldSounds =
            new Dictionary<string, List<FieldSoundSample>>(StringComparer.Ordinal);
        private double WorldSeconds => (Day - 1) * 86400d + Minute * 60d;

        // A pause between two UI refreshes must not add a few seconds of newer
        // dialogue to the other live channels when the player switches rooms.
        public FieldSoundArchive FieldAudio(string roomId, FieldSoundArchive synchronizeWith = null)
        {
            double through = synchronizeWith?.Head ?? double.PositiveInfinity;
            if (!IsMapped(roomId) || !FieldKnown(roomId) || !fieldSounds.TryGetValue(roomId, out var samples) ||
                samples.Count == 0 || samples[0].start >= through) return null;
            return new FieldSoundArchive(roomId, samples, voiceAliases, through);
        }

        public bool IsFieldSoundMarked(FieldSoundOrigin origin) =>
            origin?.CanMark == true && GetTrigger(origin.PinTrigger);

        // Pinning records an observation. The case graph decides what it enables.
        public bool MarkFieldSound(FieldSoundOrigin origin)
        {
            if (origin?.CanMark != true || IsFieldSoundMarked(origin) || !FieldKnown(origin.RoomId) ||
                !fieldRooms.TryGetValue(origin.RoomId, out var room) ||
                !room.Sounds.Any(cue => cue.pinTrigger == origin.PinTrigger)) return false;
            SetTrigger(origin.PinTrigger, true);
            CheckCaseOutcomes();
            return true;
        }

        private FieldSoundCue[] PrepareFieldSounds(string id, FieldSoundCue[] sounds)
        {
            if (sounds == null) return Array.Empty<FieldSoundCue>();
            for (int i = 0; i < sounds.Length; i++)
            {
                var cue = sounds[i];
                string where = id + " / 현장음 " + (i + 1);
                ValidateRecordingSegment(cue?.segment, where);
                if (cue.segment.seconds < 1 || !ValidPoint(cue.x, cue.y))
                    throw new CommandException("현장음의 길이(1초 이상)와 위치를 확인하세요. " + where);
            }
            return sounds.Select(cue => cue.Copy()).ToArray();
        }

        // Collect only the elapsed interval. WorldState splits at every arrival,
        // departure and scheduled world change before the following interval starts.
        private void RecordFieldSounds(double minutes)
        {
            if (fieldRooms.Count == 0 || minutes <= MinuteEpsilon) return;
            double start = WorldSeconds, end = start + minutes * 60;
            for (int i = 0; i < Threads.Count; i++)
            {
                var thread = Threads[i];
                string id = thread.PlaceId;
                if (!IsMapped(id) || !OnSite(thread, id)) continue;
                bool duplicate = false;
                for (int j = 0; j < i; j++)
                    if (OnSite(Threads[j], id)) { duplicate = true; break; }
                if (duplicate || !FieldKnown(id)) continue;
                if (!fieldSounds.TryGetValue(id, out var samples))
                    fieldSounds.Add(id, samples = new List<FieldSoundSample>());
                RecordRoom(fieldRooms[id], samples, start, end);
                double cutoff = end - FieldSoundArchive.RetainedSeconds;
                int old = 0;
                while (old < samples.Count && samples[old].end <= cutoff + FieldSoundArchive.Epsilon) old++;
                if (old > 0) samples.RemoveRange(0, old);
            }
        }

        private void RecordRoom(MapRoom room, List<FieldSoundSample> samples, double start, double end)
        {
            const double epsilon = FieldSoundArchive.Epsilon;
            double morning = (Day - 1) * 86400d + 540 * 60;
            // During a large time step, skip expired cues but keep the true onset
            // of the cue straddling the left edge. Its source may since have moved.
            double cursor = Math.Max(start, end - FieldSoundArchive.RetainedSeconds);
            while (cursor < end - epsilon)
            {
                double cycle = room.Cycle;
                double origin = morning;
                if (cycle > 0 && !room.PlayOnce)
                    origin += Math.Floor((cursor - morning + epsilon) / cycle) * cycle;
                int i = 0;
                while (i < room.Sounds.Length && cursor + epsilon >= origin + room.Sounds[i].segment.seconds)
                    origin += room.Sounds[i++].segment.seconds;
                FieldSoundCue cue = i < room.Sounds.Length ? room.Sounds[i] : null;
                start = Math.Max(start, origin);
                double until = cue == null ? end : Math.Min(end, origin + cue.segment.seconds);
                FieldPlacement source = null;
                bool heard = cue != null && cue.segment.kind != RecordingPart.Silence &&
                    (string.IsNullOrEmpty(cue.startTrigger) || GetTrigger(cue.startTrigger)) &&
                    (string.IsNullOrEmpty(cue.stopTrigger) || !GetTrigger(cue.stopTrigger)) &&
                    (string.IsNullOrEmpty(cue.sourceId) || placements.TryGetValue(cue.sourceId, out source) &&
                        source.placeId == room.Id && Present(source) && FieldKnown(source.objectId));
                var last = samples.Count == 0 ? null : samples[samples.Count - 1];
                if (last != null && Math.Abs(last.end - start) < epsilon &&
                    (heard ? last.kind != RecordingPart.Silence && Math.Abs(last.clipStart - origin) < epsilon
                        : last.kind == RecordingPart.Silence))
                {
                    last.end = until;
                }
                else
                {
                    var sample = new FieldSoundSample { roomId = room.Id, start = start, end = until, kind = RecordingPart.Silence };
                    if (heard)
                    {
                        RecordingLine line = ReadRecordingLine(cue.segment, "field:" + room.Id, i, 0);
                        sample.clipStart = origin; sample.duration = cue.segment.seconds;
                        sample.pinTrigger = cue.pinTrigger;
                        sample.kind = cue.segment.kind; sample.text = line.Text; sample.feature = line.Feature;
                        sample.peaks = string.IsNullOrEmpty(line.Peaks) ? "0" : line.Peaks;
                        sample.voiceKey = line.VoiceKey;
                        sample.x = cue.x; sample.y = cue.y;
                        if (source != null)
                        {
                            (sample.x, sample.y) = PositionAt(source, (start - morning) / 60 + 540);
                            sample.person = Entity(source.objectId).Kind == DataKind.Person;
                        }
                    }
                    samples.Add(sample);
                }
                start = cursor = until;
            }
        }

        private void RestoreFieldSounds(KernelSnapshot save)
        {
            fieldSounds.Clear();
            foreach (var sample in save.fieldSounds ?? Array.Empty<FieldSoundSample>())
            {
                if (sample == null || !IsMapped(sample.roomId)) continue;
                if (!fieldSounds.TryGetValue(sample.roomId, out var samples))
                    fieldSounds.Add(sample.roomId, samples = new List<FieldSoundSample>());
                if (!Enum.IsDefined(typeof(RecordingPart), sample.kind) || !ValidPoint(sample.x, sample.y) ||
                    !(sample.start >= 0 && sample.end > sample.start && sample.end <= WorldSeconds + FieldSoundArchive.Epsilon) ||
                    samples.Count > 0 && samples[samples.Count - 1].end > sample.start + FieldSoundArchive.Epsilon ||
                    sample.kind != RecordingPart.Silence && (!(sample.duration >= 1 && sample.duration <= 86400 &&
                        sample.clipStart <= sample.start + FieldSoundArchive.Epsilon &&
                        sample.clipStart + sample.duration >= sample.end - FieldSoundArchive.Epsilon) ||
                        string.IsNullOrEmpty(sample.peaks) || sample.peaks.Any(c => c < '0' || c > '9') || sample.text == null))
                    throw new CommandException("저장된 현장음 수신 기록을 확인하세요.");
                samples.Add(sample.Copy());
            }
        }
    }
}
