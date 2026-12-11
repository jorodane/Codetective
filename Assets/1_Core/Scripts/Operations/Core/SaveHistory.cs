using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Codetective.Operations
{
    public enum GameSaveKind { Auto, Manual, Quick }
    [Serializable] public sealed class GameSaveRecord
    {
        public int version = 1;
        public string id, savedAtUtc, situation, snapshot;
        public long order;
        public GameSaveKind kind;
        public int day;
        public double minute;
    }
    public sealed class GameSaveSlot
    {
        public string Id { get; internal set; }
        public GameSaveRecord Record { get; internal set; }
        public string Error { get; internal set; }
        public bool Occupied { get; internal set; }
        public bool Available => Occupied && Record != null && Error == null;
    }
    public sealed class LegacySaveDescription
    {
        public int Day;
        public double Minute;
        public string Situation;
    }

    /// <summary>Three independent, fixed slots. Publish a new generation before retiring the previous generation of that slot.</summary>
    public sealed class SaveHistory
    {
        public const int Capacity = 3;
        public static string SlotId(int number) => number >= 1 && number <= Capacity ? "slot-" + number : throw new ArgumentOutOfRangeException(nameof(number));
        public static bool IsSlotId(string id) => Enumerable.Range(1, Capacity).Any(number => SlotId(number) == id);
        private static readonly Regex FilePattern = new Regex(@"^save-([0-9]{20})-([0-9a-f]{32})\.json$", RegexOptions.CultureInvariant);
        private readonly string directory;
        private readonly Func<GameSaveRecord, string> encode;
        private readonly Func<string, GameSaveRecord> decode;
        private readonly Func<DateTimeOffset> clock;
        public SaveHistory(string path, Func<GameSaveRecord, string> serialize, Func<string, GameSaveRecord> deserialize, Func<DateTimeOffset> utcNow = null)
        {
            directory = path ?? throw new ArgumentNullException(nameof(path));
            encode = serialize ?? throw new ArgumentNullException(nameof(serialize)); decode = deserialize ?? throw new ArgumentNullException(nameof(deserialize));
            clock = utcNow ?? (() => DateTimeOffset.UtcNow);
        }
        private sealed class SaveFile { public string Path, Id; public long Order; }
        private static SaveFile[] Files(string folder)
        {
            if (!Directory.Exists(folder)) return Array.Empty<SaveFile>();
            var files = new List<SaveFile>();
            foreach (string path in Directory.GetFiles(folder, "save-*.json", SearchOption.TopDirectoryOnly))
            {
                Match match = FilePattern.Match(Path.GetFileName(path));
                if (match.Success && long.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long order) && order > 0)
                    files.Add(new SaveFile { Path = path, Id = match.Groups[2].Value, Order = order });
            }
            return files.OrderByDescending(f => f.Order).ThenByDescending(f => f.Id, StringComparer.Ordinal).ToArray();
        }
        private string SlotDirectory(string id)
        {
            if (!IsSlotId(id)) throw new CommandException("선택한 저장 슬롯이 유효하지 않습니다.");
            return Path.Combine(directory, id);
        }
        private SaveFile LatestFile(string id) => Files(SlotDirectory(id)).FirstOrDefault();

        /// <summary>Stable slot order, including empty and damaged slots. Listing uses only small metadata indexes.</summary>
        public IReadOnlyList<GameSaveSlot> Slots => Enumerable.Range(1, Capacity).Select(number =>
        {
            string id = SlotId(number);
            SaveFile file = LatestFile(id);
            if (file == null) return new GameSaveSlot { Id = id };
            GameSaveSlot slot = ReadMetadata(file); slot.Id = id; return slot;
        }).ToArray();
        public GameSaveSlot LatestAvailable => Slots.Where(slot => slot.Available).OrderByDescending(slot => slot.Record.order).FirstOrDefault();
        private static GameSaveRecord Metadata(GameSaveRecord record) => new GameSaveRecord {
            version = record.version, id = record.id, order = record.order, kind = record.kind,
            day = record.day, minute = record.minute, savedAtUtc = record.savedAtUtc, situation = record.situation
        };
        private GameSaveSlot ReadMetadata(SaveFile file)
        {
            var source = new FileInfo(file.Path);
            try
            {
                using (var reader = new StreamReader(file.Path + ".info"))
                {
                    if (reader.ReadLine() != "Codetective Save Info 1" || reader.ReadLine() != source.Length.ToString(CultureInfo.InvariantCulture) ||
                        reader.ReadLine() != source.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)) throw new IOException("Stale save index.");
                    GameSaveRecord info = decode(reader.ReadToEnd()); Validate(info, file.Id, file.Order, false);
                    info.snapshot = null; return new GameSaveSlot { Id = file.Id, Occupied = true, Record = info };
                }
            }
            catch (Exception)
            {
                GameSaveSlot slot = ReadFile(file);
                if (!slot.Available) return slot;
                WriteMetadata(file.Path, slot.Record);
                slot.Record = Metadata(slot.Record); return slot;
            }
        }
        private void WriteMetadata(string path, GameSaveRecord record)
        {
            // An index is disposable. A failed index write must not invalidate the published save.
            string temporary = path + ".info.tmp";
            try
            {
                var source = new FileInfo(path);
                string info = "Codetective Save Info 1\n" + source.Length.ToString(CultureInfo.InvariantCulture) + "\n" +
                    source.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture) + "\n" + encode(Metadata(record));
                File.WriteAllText(temporary, info);
                if (File.Exists(path + ".info")) File.Delete(path + ".info");
                File.Move(temporary, path + ".info");
            }
            catch (Exception) { if (File.Exists(temporary)) try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
        private GameSaveSlot ReadFile(SaveFile file)
        {
            try
            {
                GameSaveRecord record = decode(File.ReadAllText(file.Path)); Validate(record, file.Id, file.Order);
                return new GameSaveSlot { Id = file.Id, Occupied = true, Record = record };
            }
            catch (Exception error) { return new GameSaveSlot { Id = file.Id, Occupied = true, Error = "저장 기록을 읽을 수 없습니다: " + error.Message }; }
        }
        public GameSaveRecord Read(string id)
        {
            SaveFile file = LatestFile(id);
            if (file == null) throw new CommandException("선택한 저장 슬롯이 비어 있습니다.");
            GameSaveSlot slot = ReadFile(file);
            if (!slot.Available) throw new CommandException(slot.Error);
            return slot.Record;
        }

        /// <summary>Remove only the published generations of the selected slot.
        /// Retire older generations first so a failed delete cannot resurrect one.</summary>
        public bool Delete(string id)
        {
            string folder = SlotDirectory(id);
            SaveFile[] files = Files(folder);
            if (files.Length == 0) return false;

            // Even if a previous migration was interrupted, a deliberately
            // deleted slot must not be filled again from its legacy backup.
            File.WriteAllText(Path.Combine(folder, "slot-deleted"), "1");
            foreach (SaveFile file in files.Reverse())
            {
                File.Delete(file.Path);
                foreach (string suffix in new[] { ".info", ".info.tmp" })
                    try { File.Delete(file.Path + suffix); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            return true;
        }
        public GameSaveSlot Save(string slotId, string snapshot, GameSaveKind kind, int day, double minute, string situation, DateTimeOffset? savedAt = null)
        {
            string folder = SlotDirectory(slotId);
            SaveFile latestFile = LatestFile(slotId);
            // Duplicate callbacks in the same slot never create another checkpoint.
            if (kind == GameSaveKind.Auto && latestFile != null)
            {
                GameSaveSlot latest = ReadFile(latestFile);
                if (latest.Available && latest.Record.snapshot == snapshot) { latest.Id = slotId; return latest; }
            }
            string id = Guid.NewGuid().ToString("N");
            long order = checked(Enumerable.Range(1, Capacity).Select(n => LatestFile(SlotId(n))?.Order ?? 0).Max() + 1);
            var record = new GameSaveRecord { id = id, order = order, savedAtUtc = (savedAt ?? clock()).ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                kind = kind, day = day, minute = minute, situation = situation ?? "", snapshot = snapshot };
            Publish(folder, record);
            // Only this slot is pruned, and only after its new generation was published.
            foreach (SaveFile previous in Files(folder).Skip(1))
            {
                try { File.Delete(previous.Path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                try { File.Delete(previous.Path + ".info"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            return new GameSaveSlot { Id = slotId, Occupied = true, Record = record };
        }
        private void Publish(string folder, GameSaveRecord record)
        {
            Validate(record, record.id, record.order);
            string serialized = encode(record); Validate(decode(serialized), record.id, record.order);
            string path = Path.Combine(folder, "save-" + record.order.ToString("D20", CultureInfo.InvariantCulture) + "-" + record.id + ".json");
            string temporary = path + ".tmp";
            Directory.CreateDirectory(folder);
            try { File.WriteAllText(temporary, serialized); File.Move(temporary, path); }
            catch { if (File.Exists(temporary)) File.Delete(temporary); throw; }
            WriteMetadata(path, record);
        }
        private static void Validate(GameSaveRecord record, string id, long order, bool requireSnapshot = true)
        {
            if (record == null || record.version != 1 || record.id != id || record.order != order || order < 1 ||
                !Enum.IsDefined(typeof(GameSaveKind), record.kind) || record.day < 1 || double.IsNaN(record.minute) || double.IsInfinity(record.minute) || record.minute < 0 || record.minute > 1440 ||
                (requireSnapshot && string.IsNullOrWhiteSpace(record.snapshot)) || !DateTimeOffset.TryParseExact(record.savedAtUtc, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new CommandException("저장 파일의 정보가 유효하지 않습니다.");
        }
        /// <summary>Copy the newest three readable old history records once. Originals remain compatibility backups.</summary>
        public bool ImportLegacy(string path, Func<string, LegacySaveDescription> describe)
        {
            string marker = Path.Combine(directory, "slots-imported");
            if (File.Exists(marker)) return false;
            GameSaveRecord[] old = Files(directory).Select(ReadFile).Where(slot => slot.Available)
                .Take(Capacity).Select(slot => slot.Record).ToArray();
            bool imported = false;
            for (int i = 0; i < old.Length; i++)
            {
                string slot = SlotId(i + 1);
                if (LatestFile(slot) != null || File.Exists(Path.Combine(SlotDirectory(slot), "slot-deleted"))) continue;
                Publish(SlotDirectory(slot), old[i]); imported = true;
            }
            if (old.Length == 0 && !Slots.Any(slot => slot.Occupied) && !File.Exists(Path.Combine(directory, "legacy-imported")) &&
                !File.Exists(Path.Combine(SlotDirectory(SlotId(1)), "slot-deleted")) && File.Exists(path))
            {
                string snapshot = File.ReadAllText(path); LegacySaveDescription info = describe(snapshot);
                Save(SlotId(1), snapshot, GameSaveKind.Auto, info.Day, info.Minute, info.Situation, new DateTimeOffset(File.GetLastWriteTimeUtc(path)));
                imported = true;
            }
            Directory.CreateDirectory(directory);
            File.WriteAllText(marker, "1");
            return imported;
        }
    }
}
