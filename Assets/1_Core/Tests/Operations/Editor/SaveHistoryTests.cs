using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using Codetective.Operations;
using NUnit.Framework;

namespace Codetective.Tests.Operations
{
    public sealed class SaveHistoryTests
    {
        private string directory;
        private DateTimeOffset now;
        private SaveHistory history;
        // Exercise the real file store without requiring Unity's native JsonUtility runtime.
        private static string Encode(GameSaveRecord record)
        {
            using (var stream = new MemoryStream())
            { new DataContractJsonSerializer(typeof(GameSaveRecord)).WriteObject(stream, record); return Encoding.UTF8.GetString(stream.ToArray()); }
        }
        private static GameSaveRecord Decode(string json)
        {
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                return (GameSaveRecord)new DataContractJsonSerializer(typeof(GameSaveRecord)).ReadObject(stream);
        }
        [SetUp] public void Setup()
        {
            directory = Path.Combine(Path.GetTempPath(), "codetective-saves-" + Guid.NewGuid().ToString("N"));
            now = new DateTimeOffset(2026, 11, 18, 1, 2, 3, TimeSpan.Zero);
            history = new SaveHistory(directory, Encode, Decode, () => now);
        }
        [TearDown] public void Cleanup() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        private static string Slot(int number) => SaveHistory.SlotId(number);
        private GameSaveSlot Save(int n, GameSaveKind kind = GameSaveKind.Manual, int slot = 1) =>
            history.Save(Slot(slot), "snapshot-" + n, kind, n, 540 + n, "상담 " + n);
        private string[] Payloads() => Directory.GetFiles(directory, "save-*.json", SearchOption.AllDirectories);

        [Test]
        public void ThreeStableSlotsExistEvenBeforeAnyGameStarts()
        {
            Assert.That(history.Slots.Select(s => s.Id), Is.EqualTo(Enumerable.Range(1, 3).Select(Slot)));
            Assert.That(history.Slots.All(s => !s.Available && !s.Occupied), Is.True);
            Assert.That(history.LatestAvailable, Is.Null);
            Assert.That(() => history.Read(Slot(1)), Throws.TypeOf<CommandException>());
        }

        [Test]
        public void RepeatedManualAutoAndQuickSavesOnlyReplaceTheSelectedProgress()
        {
            Save(10, slot: 2); Save(11, slot: 3);
            for (int n = 1; n <= 17; n++) Save(n, (GameSaveKind)(n % 3));
            Assert.That(history.Slots.Select(s => s.Record.day), Is.EqualTo(new[] { 17, 10, 11 }));
            Assert.That(Payloads().Length, Is.EqualTo(3));
            Assert.That(Directory.GetFiles(directory, "*.info", SearchOption.AllDirectories).Length, Is.EqualTo(3));
            Assert.That(history.LatestAvailable.Id, Is.EqualTo(Slot(1)));
            Assert.That(history.Read(Slot(2)).snapshot, Is.EqualTo("snapshot-10"));
        }

        [Test]
        public void CopiesInAnotherSlotRemainAtTheirCheckpointWhenTheActiveSlotAdvances()
        {
            Save(1);
            history.Save(Slot(2), history.Read(Slot(1)).snapshot, GameSaveKind.Manual, 1, 541, "복사");
            Save(2, GameSaveKind.Auto); Save(3, GameSaveKind.Quick);
            var reopened = new SaveHistory(directory, Encode, Decode);
            Assert.That(reopened.Read(Slot(1)).snapshot, Is.EqualTo("snapshot-3"));
            Assert.That(reopened.Read(Slot(2)).snapshot, Is.EqualTo("snapshot-1"));
            Assert.That(reopened.Slots[1].Record.snapshot, Is.Null);
            reopened.Slots[1].Record.situation = "changed";
            Assert.That(history.Slots[1].Record.situation, Is.EqualTo("복사"));
        }

        [Test]
        public void SaveTypesGameSituationAndRealUtcTimeRoundTrip()
        {
            now = new DateTimeOffset(2026, 11, 18, 10, 2, 3, TimeSpan.FromHours(9));
            string snapshot = "{\"단서\":\"상담 내용\\n둘째 줄\"}";
            GameSaveSlot saved = history.Save(Slot(2), snapshot, GameSaveKind.Quick, 4, 987.5, "비밀 시설 조사 · 상담 중");
            GameSaveRecord loaded = history.Read(saved.Id);
            Assert.That(loaded.kind, Is.EqualTo(GameSaveKind.Quick)); Assert.That(loaded.day, Is.EqualTo(4));
            Assert.That(loaded.minute, Is.EqualTo(987.5)); Assert.That(loaded.situation, Is.EqualTo("비밀 시설 조사 · 상담 중"));
            Assert.That(loaded.snapshot, Is.EqualTo(snapshot));
            Assert.That(DateTimeOffset.ParseExact(loaded.savedAtUtc, "O", CultureInfo.InvariantCulture).UtcDateTime, Is.EqualTo(now.UtcDateTime));
        }

        [Test]
        public void ContinueUsesTheNewestAvailableSlotEvenWhenWallClockMovesBackwards()
        {
            Save(1, slot: 3); Save(2, slot: 2); now = now.AddYears(-1); Save(3, slot: 1);
            Assert.That(history.LatestAvailable.Id, Is.EqualTo(Slot(1)));
            Save(4, slot: 3); Assert.That(history.LatestAvailable.Id, Is.EqualTo(Slot(3)));
        }

        [Test]
        public void DuplicateAutoCallbacksDeduplicateOnlyWithinTheirOwnSlot()
        {
            GameSaveSlot first = Save(1);
            var again = history.Save(Slot(1), "snapshot-1", GameSaveKind.Auto, 1, 541, "자동 콜백");
            Assert.That(again.Record.id, Is.EqualTo(first.Record.id));
            Assert.That(history.Slots[0].Record.kind, Is.EqualTo(GameSaveKind.Manual));
            var copy = history.Save(Slot(2), "snapshot-1", GameSaveKind.Auto, 1, 541, "복사");
            Assert.That(copy.Record.id, Is.Not.EqualTo(first.Record.id));
            Save(1, GameSaveKind.Quick); history.Save(Slot(1), "snapshot-1", GameSaveKind.Auto, 1, 541, "자동 콜백");
            Assert.That(history.Slots[0].Record.kind, Is.EqualTo(GameSaveKind.Quick));
            Assert.That(history.Slots.Count(s => s.Available), Is.EqualTo(2));
            Assert.That(Payloads().Length, Is.EqualTo(2));
        }

        [Test]
        public void ACorruptSlotDoesNotPreventLoadingOrOverwritingOtherSlots()
        {
            GameSaveSlot earlier = Save(1, slot: 2), corrupt = Save(2);
            File.WriteAllText(Payloads().Single(p => p.Contains(corrupt.Record.id)), "broken JSON");
            Assert.That(history.Slots[0].Occupied, Is.True);
            Assert.That(history.Slots[0].Available, Is.False);
            Assert.That(history.LatestAvailable.Id, Is.EqualTo(Slot(2)));
            Assert.That(history.Read(earlier.Id).day, Is.EqualTo(1));
            Assert.That(() => history.Read(corrupt.Id), Throws.TypeOf<CommandException>());
            Save(3); Assert.That(history.Slots[0].Record.day, Is.EqualTo(3));
        }

        [Test]
        public void ListingLargeSlotsUsesOnlySmallMetadataAndReadsOnlyTheSelectedPayload()
        {
            for (int n = 1; n <= 3; n++) history.Save(Slot(n), new string('x', 256 * 1024) + n, GameSaveKind.Manual, n, 540, "상담 중");
            int payloads = 0, characters = 0;
            var reopened = new SaveHistory(directory, Encode, json =>
            { characters += json.Length; GameSaveRecord record = Decode(json); if (record.snapshot != null) payloads++; return record; });
            var slots = reopened.Slots;
            Assert.That(slots.Count, Is.EqualTo(3)); Assert.That(slots.All(s => s.Record.snapshot == null), Is.True);
            Assert.That(payloads, Is.Zero); Assert.That(characters, Is.LessThan(5000));
            Assert.That(reopened.Read(Slot(2)).day, Is.EqualTo(2)); Assert.That(payloads, Is.EqualTo(1));
        }

        [Test]
        public void MissingOrCorruptIndexesAreRepairedWithoutChangingSavePayloads()
        {
            Save(1); Save(2, slot: 2);
            string[] paths = Payloads().OrderBy(p => p).ToArray();
            string[] payloads = paths.Select(File.ReadAllText).ToArray();
            File.Delete(paths[0] + ".info"); File.WriteAllText(paths[1] + ".info", "broken");
            int reads = 0;
            var reopened = new SaveHistory(directory, Encode, json => { var record = Decode(json); if (record.snapshot != null) reads++; return record; });
            Assert.That(reopened.Slots.Count(s => s.Available), Is.EqualTo(2)); Assert.That(reads, Is.EqualTo(2));
            Assert.That(reopened.Slots.Count(s => s.Available), Is.EqualTo(2)); Assert.That(reads, Is.EqualTo(2));
            Assert.That(paths.Select(File.ReadAllText), Is.EqualTo(payloads));
        }

        [Test]
        public void SerializationFailureCannotPruneExistingSlotOrLeaveATemporaryFile()
        {
            for (int n = 1; n <= 3; n++) Save(n, slot: n);
            string[] ids = history.Slots.Select(s => s.Record.id).ToArray();
            var failing = new SaveHistory(directory, _ => throw new IOException("write failed"), Decode);
            Assert.That(() => failing.Save(Slot(1), "new", GameSaveKind.Manual, 1, 600, "상담"), Throws.TypeOf<IOException>());
            Assert.That(history.Slots.Select(s => s.Record.id), Is.EqualTo(ids));
            Assert.That(Directory.GetFiles(directory, "*.tmp", SearchOption.AllDirectories), Is.Empty);
        }

        [Test]
        public void RetentionIgnoresUnrelatedFilesAndIncompleteWrites()
        {
            string folder = Path.Combine(directory, Slot(1)); Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "save-not-owned.json"), "keep");
            File.WriteAllText(Path.Combine(folder, "save-pending.json.tmp"), "pending");
            for (int n = 1; n <= 12; n++) Save(n);
            Assert.That(history.Slots.Count(s => s.Available), Is.EqualTo(1));
            Assert.That(File.ReadAllText(Path.Combine(folder, "save-not-owned.json")), Is.EqualTo("keep"));
            Assert.That(File.Exists(Path.Combine(folder, "save-pending.json.tmp")), Is.True);
            Assert.That(() => history.Read("../save-not-owned.json"), Throws.TypeOf<CommandException>());
        }

        [Test]
        public void PreviousHistoryMigratesNewestThreeReadableSavesWithoutRemovingAnyOriginalFiles()
        {
            Directory.CreateDirectory(directory);
            for (int n = 1; n <= 10; n++)
            {
                string id = Guid.NewGuid().ToString("N");
                var record = new GameSaveRecord { id = id, order = n, day = n, minute = 540,
                    snapshot = "old-" + n, savedAtUtc = now.ToString("O", CultureInfo.InvariantCulture) };
                string path = Path.Combine(directory, "save-" + n.ToString("D20") + "-" + id + ".json");
                File.WriteAllText(path, n == 10 ? "damaged" : Encode(record));
            }
            string[] paths = Directory.GetFiles(directory, "save-*.json");
            string[] originals = paths.Select(File.ReadAllText).ToArray();
            Assert.That(history.ImportLegacy(Path.Combine(directory, "missing.json"), _ => null), Is.True);
            Assert.That(history.Slots.Select(s => s.Record.day), Is.EqualTo(new[] { 9, 8, 7 }));
            Assert.That(history.Read(Slot(1)).snapshot, Is.EqualTo("old-9"));
            Assert.That(history.ImportLegacy(Path.Combine(directory, "missing.json"), _ => null), Is.False);
            Save(1);
            Assert.That(paths.Select(File.ReadAllText), Is.EqualTo(originals));
            Assert.That(history.Slots[1].Record.day, Is.EqualTo(8));
            Assert.That(history.Delete(Slot(1)), Is.True);
            File.Delete(Path.Combine(directory, "slots-imported"));
            Assert.That(history.ImportLegacy(Path.Combine(directory, "missing.json"), _ => null), Is.False);
            Assert.That(history.Slots[0].Occupied, Is.False);
            Assert.That(paths.Select(File.ReadAllText), Is.EqualTo(originals));
        }

        [Test]
        public void LegacyAutosaveImportsOnceWithItsOriginalTimeAndLeavesTheOriginalIntact()
        {
            Directory.CreateDirectory(directory); string legacy = Path.Combine(directory, "daily-autosave.json");
            File.WriteAllText(legacy, "old snapshot"); DateTime written = now.AddDays(-5).UtcDateTime; File.SetLastWriteTimeUtc(legacy, written);
            int descriptions = 0;
            LegacySaveDescription Describe(string json)
            { descriptions++; Assert.That(json, Is.EqualTo("old snapshot")); return new LegacySaveDescription { Day = 3, Minute = 600, Situation = "이전 상담" }; }
            Assert.That(history.ImportLegacy(legacy, Describe), Is.True); Assert.That(history.ImportLegacy(legacy, Describe), Is.False);
            GameSaveRecord record = history.LatestAvailable.Record;
            Assert.That(record.kind, Is.EqualTo(GameSaveKind.Auto)); Assert.That(record.day, Is.EqualTo(3));
            Assert.That(DateTimeOffset.ParseExact(record.savedAtUtc, "O", CultureInfo.InvariantCulture).UtcDateTime, Is.EqualTo(written).Within(TimeSpan.FromSeconds(2)));
            Assert.That(File.ReadAllText(legacy), Is.EqualTo("old snapshot")); Assert.That(descriptions, Is.EqualTo(1));
            foreach (string file in Payloads()) File.Delete(file);
            Assert.That(history.ImportLegacy(legacy, Describe), Is.False);
        }

        [Test]
        public void InvalidLegacyDataCannotOverwriteOrDeleteAnything()
        {
            Directory.CreateDirectory(directory); string legacy = Path.Combine(directory, "daily-autosave.json"); File.WriteAllText(legacy, "invalid");
            Assert.That(() => history.ImportLegacy(legacy, _ => throw new CommandException("invalid")), Throws.TypeOf<CommandException>());
            Assert.That(history.Slots.All(s => !s.Occupied), Is.True); Assert.That(File.ReadAllText(legacy), Is.EqualTo("invalid"));
            Assert.That(File.Exists(Path.Combine(directory, "slots-imported")), Is.False);
        }

        [Test]
        public void DeletingASlotClearsAllOfItsGenerationsWithoutChangingAnyOtherProgress()
        {
            GameSaveSlot old = Save(1);
            string oldPath = Payloads().Single(path => path.Contains(old.Record.id));
            string oldContents = File.ReadAllText(oldPath);
            string oldIndex = File.ReadAllText(oldPath + ".info");
            Save(2, slot: 2); Save(3, slot: 3); Save(4);

            // Model an older generation left behind by interrupted pruning.
            File.WriteAllText(oldPath, oldContents); File.WriteAllText(oldPath + ".info", oldIndex);
            string unrelated = Path.Combine(directory, Slot(1), "notes.txt");
            File.WriteAllText(unrelated, "keep");
            Assert.That(history.Delete(Slot(1)), Is.True);
            var reopened = new SaveHistory(directory, Encode, Decode);
            Assert.That(reopened.Slots[0].Occupied, Is.False);
            Assert.That(() => reopened.Read(Slot(1)), Throws.TypeOf<CommandException>());
            Assert.That(Directory.GetFiles(Path.Combine(directory, Slot(1)), "*.info"), Is.Empty);
            Assert.That(File.ReadAllText(unrelated), Is.EqualTo("keep"));
            Assert.That(reopened.Read(Slot(2)).snapshot, Is.EqualTo("snapshot-2"));
            Assert.That(reopened.Read(Slot(3)).snapshot, Is.EqualTo("snapshot-3"));
            Assert.That(reopened.LatestAvailable.Id, Is.EqualTo(Slot(3)));
            Assert.That(reopened.Delete(Slot(1)), Is.False);
            Save(5);
            Assert.That(history.Read(Slot(1)).snapshot, Is.EqualTo("snapshot-5"));
        }

        [Test]
        public void DeletingAnUnreadableSlotDoesNotRequireDeserializingIt()
        {
            GameSaveSlot saved = Save(1);
            string path = Payloads().Single(file => file.Contains(saved.Record.id));
            File.WriteAllText(path, "corrupt save");
            Assert.That(history.Slots[0].Occupied, Is.True);
            Assert.That(history.Slots[0].Available, Is.False);
            var unreadable = new SaveHistory(directory, Encode, _ => throw new IOException("cannot decode"));
            Assert.That(unreadable.Delete(Slot(1)), Is.True);
            Assert.That(history.Slots[0].Occupied, Is.False);
            Assert.That(File.Exists(path + ".info"), Is.False);
        }

        [Test]
        public void DeletedSlotsAreNotReimportedFromLegacyBackupsEvenIfMigrationWasInterrupted()
        {
            Directory.CreateDirectory(directory);
            string legacy = Path.Combine(directory, "daily-autosave.json");
            File.WriteAllText(legacy, "old snapshot");
            LegacySaveDescription Describe(string _) => new LegacySaveDescription { Day = 1, Minute = 540, Situation = "이전 진행" };
            Assert.That(history.ImportLegacy(legacy, Describe), Is.True);
            Assert.That(history.Delete(Slot(1)), Is.True);
            // An interrupted migration must not refill an explicitly emptied slot.
            File.Delete(Path.Combine(directory, "slots-imported"));
            var reopened = new SaveHistory(directory, Encode, Decode);
            Assert.That(reopened.ImportLegacy(legacy, Describe), Is.False);
            Assert.That(reopened.Slots.All(slot => !slot.Occupied), Is.True);
            Assert.That(File.ReadAllText(legacy), Is.EqualTo("old snapshot"));
        }

        [Test]
        public void InvalidSlotIdentifiersCannotDeleteOtherFiles()
        {
            GameSaveSlot saved = Save(1);
            Assert.That(() => history.Delete("../" + Slot(1)), Throws.TypeOf<CommandException>());
            Assert.That(() => history.Delete("slot-4"), Throws.TypeOf<CommandException>());
            Assert.That(history.Read(saved.Id).snapshot, Is.EqualTo("snapshot-1"));
        }

        [TestCase(0, 540)] [TestCase(1, -1)] [TestCase(1, 1441)]
        public void InvalidGameTimeCannotCreateASave(int day, double minute)
        {
            Assert.That(() => history.Save(Slot(1), "data", GameSaveKind.Manual, day, minute, ""), Throws.TypeOf<CommandException>());
            Assert.That(history.Slots.All(s => !s.Occupied), Is.True);
        }
    }
}
